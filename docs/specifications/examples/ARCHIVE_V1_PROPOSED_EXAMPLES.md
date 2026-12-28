# Archive v1 内部契约示例

## 背包快照

[原版九项材料](archive-bag-snapshots-history-v1.json) 为一行，适用 Archive 1.4 和 1.5。[全部物品](archive-bag-snapshots-history-v1.1.json) 以 JSON 数组展示一个分组。Archive 1.5 实际写入时每个元素单独一行并以 LF 结束。第一行声明 9 个来源条目，第二行从 0 起列出这 9 个条目，包含未知、特殊武器、到期日、日程和重复的副属性。两份示例组合成三行时，描述符中 `snapshots` 必须是 2。见[背包格式](../ARCHIVE_V1_PROPOSED.md#背包快照)。

状态：Accepted review fixture；不是可导入生产库的已发布样本

这些示例固定审查语义，不固定 ZIP 字节顺序。当前版本由正式 Writer 在测试期间生成并由正式 Reader 重新读取。兼容性测试另保留由旧签名版本的 Writer 生成的 [1.0 合成备份](archive-1.0-legacy.fca)，含一条抽卡记录。合并、账号替换和整档替换均须保留目标札记。

Archive 1.4 新增[材料快照示例](archive-bag-snapshots-history-v1.json)和[单行 Schema](../schemas/archive-bag-snapshots-v1.schema.json)。`declared_item_ids` 为完整声明范围，`materials` 仅列实际观察。快照 ID 跨端保留，档案、账号和角色引用按目录重绑定。兼容载荷 1.0～1.3 均缺省该领域。

Archive 1.2 增加[成就单行示例](archive-achievements-history-v1.json)，由[成就 Schema](../schemas/archive-achievements-v1.schema.json)约束。示例保留原始进度、本地采集的两个版本、完成和记录时间各自的时区偏移。[手动成就示例](archive-achievements-manual-history-v1.json)使用来源 6，两个版本字段均为空，只含当前值。1.0 和 1.1 的恢复不能清空本地成就。

Archive 1.1 增加[札记单行示例](archive-travelers-diary-history-v1.json)，由[札记 Schema](../schemas/archive-travelers-diary-v1.schema.json)约束。示例含两笔同秒相同的原石奖励及两笔来源编号相同而描述不同的摩拉奖励。

Archive 1.2 起，在含有 Starward 月报时使用[札记数据集 1.1](../schemas/archive-travelers-diary-v1.1.schema.json)。[Starward 示例](archive-travelers-diary-starward-history-v1.1.json)沿用相同的明细和原石分布，记录带偏移的导入时间，并将未知的统计日、采集时间、当日及前日金额保留为 `null`。同包中的官方月报仍按原示例写入。

Archive 1.3 起使用 [Gacha history 1.1](../schemas/archive-gacha-history-v1.1.schema.json)。[非标准颂愿示例](archive-gacha-history-v1.1.json)中，物品名称未知，保留原始子池、期次、UP 标记和时间偏移。同账号的祈愿 `43` 和颂愿 `ugc:43` 可以同时存在。

## M01：最小完整逻辑 Archive

内容：

- 一个名为 `空档案` 的档案；
- 零账号、零领域事实；
- `RequireUniqueArchiveNames = true`；
- 该档案 `UndoLimit = 3`。

条目：

```text
manifest.json
datasets/catalog.v1.json
datasets/gacha/history.v1.ndjson
datasets/travelers-diary.v1.ndjson
settings/portable.v1.json
checksums.sha256
```

预期：

- Reader 接受；
- 语义比较必须保留空档案，不能因记录数为零而丢弃；
- 不声明游戏历史 Complete；
- 8C.2 Preview 应显示“将新建一个空档案”，但 8C.0／8C.1 不写数据库。

## C01：完整审查样本

内容：

- 两个档案，其中两个账号具有同一规范自然身份和共享身份 GUID，但业务副本独立；
- 一个空账号；
- 一个 `Unresolved` 占位账号；
- 一个 UIGF 4.2 可表达的 Gacha 当前事实；
- 一个缺 `item_id` 的 Gacha 当前事实；
- 两条 Gacha Revision，包括 A→B→A；
- 一次角色状态观察；
- 一条手工角色获取及一条来源修订；
- 两次深境螺旋观察；
- 不同原始时间偏移、Unknown／OfficialApi／StandardImport／UserEntered 来源；
- 一个完全未知发生时间；
- 每档案不同 UndoLimit。

预期：

- 同角色的两个账号共享角色身份，但所有事实仍按 `account_ref` 独立；
- 可标准化 Gacha 在 UIGF 和 supplement 中一一对应，只计一条；
- 不完整 Gacha 只存在于 Archive-native history，不伪造标准字段；
- Revision 保留，但源 Undo／ChangeSet／Receipt／Tombstone／Chronicle 均不存在于包内；
- 删除 Chronicle 表或禁用网络不影响 Writer/Reader 语义比较。

## C02 挑战子数据集 1.5

以[分类挑战 2.4 合成样例](challenge-history-v2-4-season-details.json)中的单账号、单期剧诗为例。Archive 的 `manifest.json` 中，该子数据集的描述符包含以下字段。其余字段、条目长度和校验和由 Writer 生成。

```json
{
  "kind": "challenge-history",
  "format": "furina-domain-history",
  "format_version": "1.5",
  "required": true,
  "paths": ["datasets/domain/00000000-0000-0000-0000-000000000101/challenge-history.v1.json"],
  "record_counts": { "facts": 1, "revisions": 0 }
}
```

挑战条目本身使用 `format_version = "1.5"`、`archive_reference` 和 `accounts[].account_reference`。观察位于 `accounts[].challenge_observations[]`，其中 `mode` 为 `"imaginarium_theater"`，`completeness` 为 `"complete"`。分类文件的数字枚举和 `package` 外层不能直接复制到 Archive。

## C03 挑战子数据集 1.6

[剧诗独立详情进度示例](challenge-history-v2-5-theater-progress.json)的本期总览达到普通第 10 幕、圣牌 2，逐幕记录对应普通第 8 幕、圣牌 1。沿用 C02 的条目路径与枚举规则，描述符和条目同时声明 1.6。外层 Archive 仍为 1.5。

```json
{
  "kind": "challenge-history",
  "format": "furina-domain-history",
  "format_version": "1.6",
  "required": true,
  "paths": ["datasets/domain/00000000-0000-0000-0000-000000000101/challenge-history.v1.json"],
  "record_counts": { "facts": 1, "revisions": 0 }
}
```

观察中同时保留 `theater_statistics.overview_medal_flags` 和 `theater_statistics.detail_progress`，可按 9 场实战和总览的 4 个获奖位置分别复核。[最小示例](challenge-history-v2-5-minimum.json)没有提供两份奖章列表，因此不写出这两组标记。

恢复后应同时保留赛季奖章数 1 和详情计数中的 0，首幕角色元素为 `Hydro`、祝福总等级为 2，效果引用 ID 为 11。若将描述符和条目同时降为 1.4 并重算校验和，Reader 仍须在写入前拒绝。仅含旧字段的文件继续按原最低版本导出。

三种模式的自动化往返样例见 [PlanArchiveRestoreTests.ChallengeCoverage.cs](../../../src/FurinaChronicle.Tests/Services/Archives/Portable/PlanArchiveRestoreTests.ChallengeCoverage.cs)，覆盖深渊结算与地脉异常、剧诗祝福与详情计数、危战关卡名称和阵容元素。

## N01：漏 Revision

从 C01 删除一条 Gacha Revision，同时保持 Manifest 计数和 checksum 自洽。

预期：字节级校验可以通过，但与来源一致快照的保真比较失败，exporter 不得将其报告为完整逻辑 Archive。

## N02：误合并档案副本

将两个档案中相同 UID 的事实改为引用同一个 `account_ref`。

预期：catalog 范围和跨文件引用校验失败；不能因共享 `role_identity_ref` 合并业务副本。

## N03：伪造标准字段

把不完整 Gacha 的显示名称复制到 `item_id`，以便放进 UIGF。

预期：fixture 被视为语义损坏；Writer 永远不能执行此转换。

## N04：历史绕过 Tombstone

目标已有对应事实的活动 Tombstone；来源只在 Revision before-image 中携带被删除内容。

预期：8C.2 Preview 报告抑制命中；8C.3 Apply 在没有绑定 marker/version 的显式重引入确认时不能写入该历史内容。

## N05：未知必需 Dataset

Manifest 增加：

```json
{
  "dataset_ref": "future-required",
  "kind": "future-domain",
  "format": "future-format",
  "format_version": "1.0",
  "required": true,
  "paths": ["datasets/future.json"],
  "record_counts": {},
  "uncompressed_length": 2
}
```

预期：Reader 可以完成容器结构诊断，但 Restore 支持判定为拒绝；不得跳过后报告完整成功。

## N06：未知可选 Dataset

与 N05 相同，但 `required = false`。

预期：Reader 校验路径、长度和哈希并返回 `UnsupportedOptionalDataset`。默认不恢复；只有维护者接受 ADR 0021 的部分恢复政策后，8C.2 才能提供明确确认路径。

## N07：容器攻击

分别构造：

- `../outside.json`；
- `datasets\\catalog.v1.json`；
- 大小写或分隔符归一化后的重复路径；
- checksum 缺项或多项；
- future Archive major；
- 超过累计展开字节；
- NDJSON 单行或 JSON 深度超限；
- 截断 ZIP。

预期：在任何目标数据库写入前结构化拒绝，诊断不包含业务原文或秘密。

## N08：跨领域不一致时点

导出 Gacha 后修改账号名称或手工获取事实，再导出其他领域。

预期：这种逐 exporter 拼包不满足 8C.1；正式 Writer 必须从同一个 SQLite 一致快照读取，测试应通过并发写入证明包内仍为单一时点。

## N09：设置冲突

来源要求唯一档案名，目标已经存在多个精确同名档案。

预期：Reader 接受文件；8C.2 Preview 必须在 Apply 前解决。不得恢复成功后让应用进入启动阻塞。

## N10：第三领域故障

恢复计划包含 Gacha、角色／武器和挑战；在挑战 mutation 或 Receipt 写入时注入故障。

预期：8C.3 的单一跨领域事务整体回滚。依次调用三个独立 Apply 再尝试补偿不算通过。
