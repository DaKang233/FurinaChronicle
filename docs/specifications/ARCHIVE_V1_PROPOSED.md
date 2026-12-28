# Furina 跨端逻辑 Archive v1（内部实施规范）

状态：Accepted internal implementation contract；尚未公开发布

格式标识：`furina-archive`

当前写入 1.5，可读取 1.0、1.1、1.2、1.3、1.4 和 1.5。全背包见 [ADR 0043](../decisions/0043-full-inventory-snapshots.md)，原九项范围见 [ADR 0042](../decisions/0042-confirmed-bag-capture-and-archive.md)。颂愿扩展见 [ADR 0038](../decisions/0038-genshin-odes.md)。成就扩展见 [ADR 0036](../decisions/0036-achievement-archive.md)。札记扩展见 [ADR 0034](../decisions/0034-travelers-diary-archive.md)。

## 用途

Archive v1 在 Windows 与 Android 之间迁移已支持领域的逻辑事实和历史。它不是数据库镜像，不包含凭据或源设备撤销栈，也不证明账号全部游戏历史完整。

本规范于 8C.0／8C.1 接受。随后 8C.2～8C.5 交付 RestorePlan、原子 Merge、Scoped Replace 和双端应用入口。格式仍为 internal / unpublished，验收范围见 [Phase 8C 退出评审](../project/PHASE_8C_EXIT_REVIEW.md)。

## 固定容器规则

- ZIP 路径使用 `/`，以 Ordinal 比较。
- 不允许绝对路径、反斜杠、空段、`.`、`..`、路径归一化后重复项或嵌套 Archive。
- JSON 使用 UTF-8、无 BOM；时间使用 RFC 3339 `DateTimeOffset`；GUID 使用小写 `D`。
- `checksums.sha256` 按路径 Ordinal 升序列出除自身外的每个条目，格式为小写十六进制 SHA-256、两个空格和路径，以 LF 结尾。
- 校验和只用于损坏检测，不证明作者、可信来源或文件新旧。

1.5 布局

```text
manifest.json
datasets/catalog.v1.json
datasets/gacha/<account_ref>/gacha.uigf.json
datasets/gacha/history.v1.ndjson
datasets/domain/<archive_ref>/character-weapon-history.v1.json
datasets/domain/<archive_ref>/challenge-history.v1.json
datasets/travelers-diary.v1.ndjson
datasets/achievements.v1.ndjson
datasets/bag-snapshots.v1.ndjson
settings/portable.v1.json
checksums.sha256
```

Manifest 声明实际存在的条目。1.1 起必须声明并写入札记条目，1.2 起必须声明并写入成就条目，1.4 起必须声明并写入背包快照条目。没有对应记录时条目长度为零。空档案和空账号仍由 catalog 表达。

## manifest.json

以下节选演示数据集描述符和空札记、成就，正式清单还包含设置和其他领域的描述符。各条目真实长度由 Writer 计算。

```json
{
  "format": "furina-archive",
  "format_version": "1.5",
  "generated_at": "2026-10-23T12:00:00+00:00",
  "generator": {
    "app": "FurinaChronicle",
    "app_version": "0.12.0.501",
    "phase": "8C.1",
    "commit": "0000000",
    "source_platform": "windows"
  },
  "declared_scope": {
    "kind": "all_archives",
    "archive_references": [
      "00000000-0000-0000-0000-000000000101"
    ],
    "completeness_assertion": "supported_logical_scope"
  },
  "datasets": [
    {
      "dataset_reference": "catalog",
      "kind": "archive-catalog",
      "format": "furina-archive-catalog",
      "format_version": "1.0",
      "required": true,
      "paths": ["datasets/catalog.v1.json"],
      "record_counts": {
        "archives": 1,
        "accounts": 1,
        "role_identities": 0
      },
      "uncompressed_length": 1024
    },
    {
      "dataset_reference": "gacha-history",
      "kind": "gacha-history",
      "format": "furina-archive-gacha-history",
      "format_version": "1.1",
      "required": true,
      "paths": ["datasets/gacha/history.v1.ndjson"],
      "record_counts": {
        "current_facts": 1,
        "revisions": 1
      },
      "uncompressed_length": 2048
    },
    {
      "dataset_reference": "achievements",
      "kind": "achievements",
      "format": "furina-achievements",
      "format_version": "1.0",
      "required": true,
      "paths": ["datasets/achievements.v1.ndjson"],
      "record_counts": { "records": 0 },
      "uncompressed_length": 0
    },
    {
      "dataset_reference": "bag-snapshots",
      "kind": "bag-snapshots",
      "format": "furina-bag-snapshots",
      "format_version": "1.1",
      "required": true,
      "paths": ["datasets/bag-snapshots.v1.ndjson"],
      "record_counts": { "snapshots": 0 },
      "uncompressed_length": 0
    },
    {
      "dataset_reference": "travelers-diary",
      "kind": "travelers-diary",
      "format": "furina-travelers-diary",
      "format_version": "1.0",
      "required": true,
      "paths": ["datasets/travelers-diary.v1.ndjson"],
      "record_counts": { "months": 0, "entries": 0 },
      "uncompressed_length": 0
    }
  ],
  "portable_settings_path": "settings/portable.v1.json",
  "checksums_path": "checksums.sha256"
}
```

`completeness_assertion = supported_logical_scope` 只表示通过保真矩阵的已支持对象均被表达；不表示官方历史完整。若 exporter 发现无法表达的对象，必须失败，不能降为 `none` 后静默继续。

## archive-catalog v1

Catalog 是父对象和包内引用的唯一真相：

```json
{
  "format": "furina-archive-catalog",
  "format_version": "1.0",
  "role_identities": [],
  "archives": [
    {
      "archive_ref": "00000000-0000-0000-0000-000000000101",
      "name": "空档案",
      "created_at": "2026-01-01T08:00:00+08:00",
      "updated_at": "2026-10-23T08:00:00+08:00",
      "accounts": [
        {
          "account_ref": "00000000-0000-0000-0000-000000000102",
          "role_identity_ref": null,
          "display_name": "待修复账号",
          "legacy_uid": "placeholder",
          "legacy_server": "unknown",
          "is_placeholder": true,
          "unresolved": {
            "reason": "placeholder_account"
          },
          "created_at": "2026-01-02T08:00:00+08:00",
          "updated_at": "2026-01-02T08:00:00+08:00"
        }
      ]
    }
  ]
}
```

已解析账号通过 `role_identity_ref` 指向：

```json
{
  "role_identity_ref": "00000000-0000-0000-0000-000000000103",
  "identity_id": "00000000-0000-0000-0000-000000000103",
  "natural_identity": {
    "game_biz": "hk4e_cn",
    "server": "cn_gf01",
    "uid": "100000001"
  }
}
```

显示名称和来源本地账号 GUID 不参与目标身份判定。

## Gacha

### 标准当前事实

满足 UIGF 4.2 的当前事实按账号写入独立 `gacha.uigf.json`。Manifest 的 Gacha Dataset 描述符必须列出每个标准载荷路径；Reader 按 UIGF 4.2 规则验证。

`history.v1.ndjson` 中的 `standard_extension` 与其使用 `account_ref + external_record_id` 一一关联，保存原始时间和来源；它不是第二条事实。

Archive 1.3～1.5 固定配套 Gacha history 1.1。祈愿写入 `hk4e`，同一账号有可标准化的颂愿时另写 `hk4e_ugc`。两区段分别按同一账号内的标准扩展顺序关联，各自校验 UID。颂愿在标准载荷内使用原始数字 ID、`op_gacha_type`、`schedule_id` 和可选的 `is_up`。对应历史行的 `external_record_id` 为 `ugc:` 加原始 ID，祈愿键保持原样。同号记录可以共存。

未解析账号或缺少标准必填名称等字段的颂愿走 `nonstandard_current`。此类记录以及修订的 before、after 保存 `gacha_type` 原始子池、`uigf_gacha_type` 归一池、`schedule_id` 和可空整数 `is_up`。见[历史行 Schema](schemas/archive-gacha-history-v1.1.schema.json)和[合成示例](examples/archive-gacha-history-v1.1.json)。

### 不完整当前事实

```json
{"kind":"nonstandard_current","account_ref":"00000000-0000-0000-0000-000000000102","external_record_id":"175637280","reason_codes":["missing_item_id"],"record":{"item_name":"示例物品","item_id":null,"item_type":"角色","gacha_type":"301","uigf_gacha_type":"301","rank_type":5,"count":1,"occurred_at":{"utc_ticks":638968176000000000,"offset_minutes":480},"provenance":{"origin":"unknown","fetched_at":null,"imported_at":null,"acquisition_batch_id":null}}}
```

### Revision

```json
{"kind":"revision","revision_ref":"00000000-0000-0000-0000-000000000104","account_ref":"00000000-0000-0000-0000-000000000102","external_record_id":"175637280","change_kind":"update","before_version":1,"after_version":2,"before":{"item_name":"旧名称","item_id":null},"after":{"item_name":"示例物品","item_id":null},"created_at":"2026-10-01T08:00:00+08:00"}
```

before／after 使用完整版本化 Gacha fact DTO；示例为便于阅读而省略未变化字段。真实载荷不序列化数据库私有 Snapshot JSON，也不携带源 `ChangeSetId`。

## 领域历史

角色／武器及挑战首版可复用现有 `furina-domain-history` v1 的语义模型，但容器中每个实例必须：

- 绑定一个 catalog `archive_ref`；
- 只引用 catalog 中的 `account_ref`；
- 来自同一 Archive export snapshot；
- 通过 Manifest 路径、长度、数量和 checksum 校验；
- 保持其 internal / unpublished 状态，不因被装入 Archive 而自动公开。

如复用现有 JSON 字节会产生重复父对象真相，8C.1 Codec 应在逻辑模型层归一化并验证两处内容完全一致；后续 major 可以消除冗余，但 v1 不允许冲突时任选一份。

## 成就记录

Archive 1.2 的成就数据集覆盖所选档案中的全部已保存记录。每行一条记录，使用 UTF-8 和 LF 结尾，包括最后一行。[单行 Schema](schemas/archive-achievements-v1.schema.json) 与[合成示例](examples/archive-achievements-history-v1.json)定义字段。跨应用交换仍使用 [UIAF](https://uigf.org/zh/standards/uiaf.html)。

- archive_reference、account_reference、role_identity_reference 必须共同指向目录内已解析的原神账号，按账号引用和成就 ID 唯一。编号尚未收入本机目录时仍保留。
- current 保留原始进度，status 使用 0 至 3 表达无效、未完成、已完成和已领取。completed_at 未知时为 null，已知时仅允许完成态及整秒时间。recorded_at 是该记录的实际记录时间。二者以带偏移的往返格式保存，保留七位小数。
- origin 2 表示标准导入，6 表示[手动记录](examples/archive-achievements-manual-history-v1.json)。两者的 collector_version 和 game_version 均为 null。origin 5 表示本地采集，必须同时保存两个版本号。记录时间、来源和版本均参与合并比较。
- 手动记录的状态限 1、2、3，已知的完成时间不得晚于记录时间。只导出当前值。本地更正日志、操作历史及更正前的快照不随包迁移。恢复时实际覆盖或删除的成就同时清除其本地更正日志，跳过的记录保留原日志。
- 必须核对 records 数量、长度和校验和。拒绝未知属性、重复键、非法引用和无效记录。1.0 和 1.1 均不能附带本数据集，缺省不能生成清空本地成就的计划。

## 旅行者札记

整个容器使用一个必需的 `furina-travelers-diary` 数据集。每个非空行恰好一份月报，使用 UTF-8 和 LF 结尾，包括最后一行。条目长度、校验和、月份数与明细笔数均须核对。

| Archive 版本 | 所选档案中的札记 | 数据集版本 | 单行示例 |
|---|---|---|---|
| 1.1～1.5 | 无记录或仅有官方月报 | [1.0](schemas/archive-travelers-diary-v1.schema.json) | [官方月报](examples/archive-travelers-diary-history-v1.json) |
| 1.2～1.5 | 至少一份 Starward 月报，可与官方月报混合 | [1.1](schemas/archive-travelers-diary-v1.1.schema.json) | [Starward 月报](examples/archive-travelers-diary-starward-history-v1.1.json) |

读取时拒绝不符合上表的版本组合和未知的必需版本。迁移旧包时，沿用官方月报原有的字段、观察语义及语义摘要。详见 [ADR 0037](../decisions/0037-windows-third-party-import.md)。

- 通过 `archive_reference`、`account_reference`、`role_identity_reference` 核对目录中的归属关系和已解析角色。账号和年月组合唯一。同一 UID 位于不同档案时独立保存。
- 业务范围包括所有本地保存月份。`entries[].time` 为未转换时区的当地时间，精度到秒。金额、上月比较、环比及等级逐项保留。
- 官方月报在两个数据集版本中均须包含官方统计日 `as_of`、采集时间 `fetched_at`、当日及前日金额 `today`、`yesterday`，不得含 `starward_imported_at`。采集时间保留七位小数及偏移。
- Starward 月报由必填的 `starward_imported_at` 标明来源和首次导入时间，保留七位小数和偏移。该时间随恢复和再次导出原样保留。上述四个官方观察字段必须显式为 `null`。省略、填零或混入官方观察值均会导致校验失败。
- `sources` 保留原石官方来源。两种币种的 `entries` 按原顺序和出现次数保存，明细逐币种加总及原石分类加总须分别与月报一致。摩拉分布按来源编号与描述重算。同秒同额奖励不去重。
- 1.0 包不得出现该数据集。读取旧版时保留“未覆盖札记”的信息，不能生成清空本地札记的操作。1.1 起缺失必需条目时直接拒绝。覆盖范围内的替换遵循[范围替换规范](ARCHIVE_SCOPED_REPLACE_V1.md)。

## 背包快照

Archive 1.4 和 1.5 必须声明唯一的 `bag-snapshots` 并包含 `datasets/bag-snapshots.v1.ndjson`，精确匹配数据集 1.0 和 1.1。文件为 UTF-8 NDJSON，每行以 LF 结束。空数据集使用零字节条目。`record_counts.snapshots` 只统计快照数。全部行仍受全局单行、条目、领域记录数和展开上限约束。

### 九项材料

两个版本都可保存一行一份的九项材料观察，单行最多 16 KiB。见 [1.0 Schema](schemas/archive-bag-snapshots-v1.schema.json) 和[示例](examples/archive-bag-snapshots-history-v1.json)。

| 字段 | 约束 |
|---|---|
| `archive_reference`、`account_reference`、`role_identity_reference` | 必须同时匹配目录中已解析的档案内账号与角色。导入时按目录重绑定，禁止凭显示名称、客户端路径或同 UID 合并档案。 |
| `snapshot_id` | 新观察生成非空 UUID，导入导出保持不变。包内同一账号不得重复。 |
| `category`、`declared_item_ids` | 类别 1 为材料。范围固定为 `104001–104003`、`104011–104013`、`104301–104303` 的九个官方十进制 ID 字符串，每项声明一次。 |
| `origin`、`coverage` | 来源 5 为本地采集。覆盖 2 表示九项均明确，覆盖 1 保留 1～8 项，拒绝空观察。仅对所声明的范围有效。 |
| `observed_at`、`imported_at` | 分别为 FC 收到本次结果的时间和首次入库时间，保留原始偏移，不随导入重置。 |
| `materials` | 每项由 `item_id` 和整数 `quantity` 组成。ID 属于声明范围且唯一，数量范围 0～4,294,967,295。缺项未知，只有明确记录的零可以保留。 |

### 全背包

数据集 1.1 可混排材料观察和完整的 PACK 分组，见[逐行 Schema](schemas/archive-bag-snapshots-v1.1.schema.json) 和[一组物品示例](examples/archive-bag-snapshots-history-v1.1.json)。示例的外层数组只用于展示，文件中逐个写入数组元素，每个对象一行。

- 首行字段为 `snapshot` 和 `entry_count`，最多 16 KiB。快照沿用上表的归属、ID、来源和时间，`category=2`，`declared_item_ids` 与 `materials` 均为空数组。总行项数为 1～100,000。整组包含换行在内最多 32 MiB。
- 后续紧邻的数据页包含同一 `snapshot_id`、从 0 连续累加的 `first_index` 和 1～64 个 `entries`，单页默认上限 128 KiB。读满声明数量才能进入下一份观察。禁止交叉、重叠、跳页和截断。
- 条目必填 `kind`、`item_id`、`instance_id`、`quantity`。物品 ID 为正 uint32。非空实例 ID 为无前导零的正 uint64 十进制字符串，快照内唯一。数量为非负 uint32，虚拟资源上限为 int64 最大值。缺失值写 null。0 未识别类型只允许未知数量。1 材料，4 摆设，5 千星奇域物品，6 设施，7 虚拟资源。到期信息只适用于 1 和 5，保留倒计时、延迟周数、日期和日程的原始业务值。
- 2 武器和 3 圣遗物逐实例计一件，分别携带 `weapon` 或 `artifact`。保留等级、经验、突破、锁定，武器始基力标志和精炼映射，圣遗物标记、主属性和三组有序词条。圣遗物原始等级等于显示等级加一。保留重复强化词条，映射键不能重复。8 特殊武器仅限 ADR 0043 已确认的十个 ID，要求非空实例 ID、每种最多一个、数量为一，无普通装备字段。
- 仅当返回条目的数量和装备实例都可确认时写 `coverage=2`，其余为 1。未出现的条目不能据此补零。每个观察的 ID、归属、时刻、覆盖及全部条目参与核对。数据集中不保存派生属性、显示名称或图片。

### 读取与合并

导入前校验引用、计数、类型、版本、覆盖与数量的一致性。以目标账号副本和快照 ID 判重。相同内容跳过，不同内容产生阻断冲突。相同数量的不同观察分别保留。传输内容排除差值、用户凭据、程序路径、运行期请求 ID 和第三方缓存。

## portable settings v1

```json
{
  "format": "furina-portable-settings",
  "format_version": "1.0",
  "require_unique_archive_names": true,
  "archives": [
    {
      "archive_ref": "00000000-0000-0000-0000-000000000101",
      "undo_limit": 3
    }
  ]
}
```

设备路径、SAF URI、窗口状态、权限、DeviceId、选择状态和秘密字段一律非法。

## Reader／Validator 状态机

```text
Inspect ZIP
  → normalize and reserve entry paths
  → bounded-read manifest
  → dispatch Archive major
  → verify declared entries, length and checksums
  → dispatch every Dataset format/version
  → validate catalog identities and references
  → stream-validate facts/history/settings
  → cross-dataset cardinality and one-to-one checks
  → return immutable logical package + diagnostics
```

任一步失败均不打开目标数据库写事务。Reader 不访问网络或 Chronicle。

## Export 状态机

```text
Validate requested scope
  → create app-private export session
  → create SQLite Online Backup snapshot
  → open snapshot read-only
  → write catalog and bounded/streaming Datasets
  → write manifest and checksums
  → reopen with Archive Reader/Validator
  → close snapshot and delete temporary SQLite files
  → hand validated file to platform saver
```

平台保存失败只报告“交付未完成”；不得把 app 私有文件存在误报为用户备份成功。

## 首版安全上限

默认值：

| 资源 | 上限 |
|---|---:|
| ZIP 条目 | 4096 |
| 单条路径 UTF-8 字节 | 512 |
| Manifest | 2 MiB |
| Checksums | 4 MiB |
| 单个 JSON／NDJSON 条目 | 512 MiB |
| 单份札记月报 NDJSON 行 | 64 MiB |
| 单条成就 NDJSON 行 | 16 KiB |
| 总展开字节 | 2 GiB |
| JSON 深度 | 32 |
| 档案数 | 1024 |
| 账号数 | 4096 |
| Gacha 当前事实 | 2,000,000 |
| Gacha Revision | 2,000,000 |
| 单领域事实＋Revision | 100,000 |

实现必须同时检查压缩包长度、逐项展开长度、累计展开长度、记录数、临时磁盘和取消。限制是防御性默认值，不是设备性能承诺；提高上限需要显式受信配置。

## 版本派发

- Archive Reader 仅接受精确版本 1.0、1.1、1.2、1.3、1.4 和 1.5，未知版本在载荷读取和数据库写入前拒绝。
- `ArchiveVersionDispatcher.IncludesBagSnapshots` 与 `ArchiveBagCodec.ResolveDataset` 将 1.0～1.3 迁移为未覆盖背包的视图。旧包夹带背包声明或条目以及 1.4、1.5 缺少声明或条目均拒绝。1.4 只覆盖九项材料，不允许删除本地全背包快照或其所属账号。缺省范围保护见[范围替换规范](ARCHIVE_SCOPED_REPLACE_V1.md)。
- `ArchiveVersionDispatcher.IncludesOdes` 将 1.0～1.2 的 Gacha history 1.0 迁移为只覆盖祈愿的暂存视图，旧记录的期次和 UP 字段缺省为 null。拒绝不匹配的历史版本或在旧版中夹带颂愿。旧包的替换边界见[范围替换规范](ARCHIVE_SCOPED_REPLACE_V1.md)。
- Dataset 各自派发版本；未知必需 Dataset 拒绝。
- 未知可选 Dataset 经完整路径／长度／哈希检查后报告 `UnsupportedOptionalDataset`，默认不进入恢复。
- `ArchiveVersionDispatcher.IncludesTravelersDiary` 与 `ArchiveDiaryCodec.ResolveDataset` 将 1.0 派发到无札记覆盖的暂存视图。ArchiveVersionDispatcher.IncludesAchievements 与 ArchiveAchievementCodec.ResolveDataset 将 1.0 和 1.1 派发到无成就覆盖的暂存视图。已支持的其他数据集仍按原子版本读取，旧包不作原地改写。

## 8C.0／8C.1 支持范围

| 能力 | 8C.0 | 8C.1 实际结果 |
|---|---|---|
| 保真矩阵／ADR／示例 | Accepted | 与实现同步维护 |
| Services 逻辑 DTO／端口 | 未实现 | 已实现 |
| Archive Writer／Reader／Validator | 未实现 | 已实现；正式 Reader 回读导出结果 |
| 一致快照导出 | 未实现 | 已实现；SQLite Online Backup 私有快照 |
| Preview／RestorePlan | 仅接口设计 | 8C.2 |
| 内部原子 Merge | 不实现 | 8C.3 已实现；无正式产品入口 |
| Replace | 不实现 | 8C.4 |
| 正式 UI／跨端设备恢复 | 不实现 | 未实现；8C.5～8C.6 |

## 外部标准核对

2026-10-23 核对 UIGF 官方规范：Current 仍为 v4.2。Furina 对原神声明 UIGF 支持时仍须同时具备可靠导入和导出；Archive 不改变现有 UIGF Codec 的版本支持。

规范真源：<https://uigf.org/zh/standards/UIGF.html>
