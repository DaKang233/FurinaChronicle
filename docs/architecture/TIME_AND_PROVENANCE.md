# 时间与来源

状态：Accepted

## 时间字段

- `OccurredAt`：事实实际发生时间，可为空。
- `ObservedAt`：Furina 或其他来源观察到状态的时间。
- `FetchedAt`：网络请求或本地采集完成时间。
- `ImportedAt`：外部文件进入本地数据库的时间。
- `ModifiedAt`：本地记录或修订最后改变时间。

内部使用 UTC `DateTimeOffset` 或等价明确时区的表示。格式特有规则在 Codec 边界转换。例如 UIAF 的 UTC+8 规则不能污染内部通用时间模型。

共享时间精度使用：

```text
Second
Minute
Hour
Day
Week
```

精度描述来源实际能够证明到什么程度，不能通过显示格式或排序需要提升精度。周精度必须由具体领域保存明确区间；周起始日和时区由首次使用该语义的领域冻结。

8B.1 已实现共享 `OccurrenceTime`，区分 `Unknown / Instant / Interval / UncertainInterval`；`RecordTimestamps` 分别保存观察、抓取和导入时间；`DataSourceReference` 与实体身份分离；`AcquisitionBatchId` 只标识一次采集或导入操作，不是未来同步操作 ID。Core 不依赖 SQLite、MAUI、外部 DTO 或 Chronicle。

## DataOrigin

至少区分：

```text
OfficialApi
StandardImport
FurinaImport
LocalObservation
LocalCollector
UserEntered
Derived
Unknown
```

`Unknown` 用于无法可靠回溯来源的旧记录或外部数据。它不是可以被默认提升为 `OfficialApi` 的临时别名。

记录还可以包含：

- `SourceRecordId`
- `SourceSnapshotId`
- `ImportBatchId`
- `RefreshBatchId`
- `Provider`
- `CollectorVersion`
- `Confidence`（仅兼容旧值）
- `Completeness`
- `RawPayloadHash`

不得仅凭来源类型建立全局“谁永远覆盖谁”的优先级。不同数据域通过自己的 Merge Policy 决定。

## 覆盖范围和推断依据

已定义的兼容枚举

```text
Confidence: Confirmed | High | Medium | Low | Unknown
Completeness: Complete | Partial | Unknown
```

按 [ADR 0032](../decisions/0032-official-api-record-completeness.md)，既有 `Confidence` 可读，停用通用评级与最低等级筛选。保留事实来源、可证明的时间精度和推断依据。例如同秒顺序无法分辨时省略序号，不给顺序打低分。

领域须先定义 `Completeness` 判断的对象和范围、读齐的证据、已知缺口、边界无法确定时的处理及各自影响的操作。官方成功记录须按预定范围读齐并通过全字段校验与安全承载。集合与子项分别判断，枚举值不参与来源排序。

可以从已有字段确定的限制直接计算。会影响离线结论、又无法从事实重建的证据，应由领域定义最小承载及其版本、失效和往返规则。一次采集批次 ID 只能关联请求，不能证明请求都成功、所有分页连续或跨接口快照一致。

抽卡记录不附加全历史完整度。精确间隔需要同一账号副本和共享保底池内的区间证据。各接口池的终止原因、游标进展及与本地记录的衔接须能解释该区间，增量遇到旧 ID 只证明遇到了该记录。导入遗漏、纠正、删除和撤销影响该区间时重新判定。

## 原始证据保留

保留等级：

```text
Permanent
Versioned
Deduplicated
Downsampled
Ephemeral
NeverPersist
```

关键抽卡、成就、挑战和完整状态快照可长期保存或内容去重保存；实时便签等高频数据保存结构化观察，原始响应可短期保留。登录、验证码和凭据响应默认 `NeverPersist`。
