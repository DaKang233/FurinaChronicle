# Archive v1 数据保真矩阵

状态：Accepted 8C.0 fidelity baseline；依赖 Accepted ADR 0021

本矩阵从 8C.0 冻结时的 Schema 7 持久化对象出发，说明逻辑 Archive 应保留的语义、目标端处理方式和排除原因。表名只用于审查当前覆盖面，不进入公开格式；Archive DTO 不得镜像 SQLite Row。8C.3／8C.4 已将主库推进到 Schema 9，8C.6 推进到 Schema 10；新增对象和列的处理见后文增量表。

## 结论

Archive v1 的“完整”限定为：

> 对导出范围内、当前应用已支持的领域，保留当前事实、必要来源、历史观察、仍保留的事实 Revision、空父对象和声明的可移植设置。

它不表示游戏全部历史、源安装位镜像或源本机 Undo。任何被选范围中无法按本矩阵无损表达的对象，都必须在导出前产生结构化阻塞诊断，不能静默跳过。

## Schema 7：22 张表

| # | 当前持久化对象 | 语义角色 | Archive v1 处理 | 目标端解释 |
|---|---|---|---|---|
| 1 | `PlayerArchives` | 用户档案父对象 | 保留 | 保存名称、源引用和时间；包括空档案。目标 ID 重新生成或映射 |
| 2 | `GameRoleIdentities` | 跨档案共享角色身份 | 按被导出账号引用保留 | 保留稳定 GUID 和规范自然身份；同 GUID 不同自然身份冲突 |
| 3 | `GameAccounts` | 档案内独立账号副本 | 保留 | 包括空账号、显示信息、占位状态及 Unresolved 诊断；目标本地 ID 重映射 |
| 4 | `GachaRecords` | 当前 Gacha 事实 | 全部保留 | 标准字段完整者由 UIGF 4.2＋一一关联补充项表达；其余由 Gacha history 表达 |
| 5 | `DataChangeSets` | 源设备操作提交边界 | 排除 | 目标恢复产生自己的跨领域 ChangeSet；源 ID 不成为目标操作身份 |
| 6 | `DataChangeSetArchives` | 源操作影响档案索引 | 排除 | 可由源操作历史理解，但不属于事实 Revision 本身 |
| 7 | `EntityChanges` | 源操作实体摘要 | 排除 | 目标按实际 Apply 重新生成；不能复制本地版本令牌 |
| 8 | `GachaRevisions` | 已保留 Gacha 事实演变 | 保留逻辑内容 | 保留稳定 Revision 引用、事实引用、before/after 和发生顺序；脱离源 ChangeSet/Undo |
| 9 | `OperationHistory` | 源设备撤销资格 | 排除 | 源撤销资格不跨设备；保留 Revision 不等于恢复 Undo |
| 10 | `UndoMaterials` | 源设备反向操作材料 | 排除 | 目标只为本次恢复按自身规则捕获材料 |
| 11 | `ArchiveUndoSettings` | 每档案撤销上限 | 白名单设置保留 | 以档案引用保存 0～1000；默认保留目标，Preview 可选择来源 |
| 12 | `OperationCommitResults` | 源 OperationId 重试结果 | 排除 | 目标恢复使用新的操作身份和 Receipt |
| 13 | `LocalOnlyTombstones` | 本地不可逆删除抑制 | 不传播 | 源 Tombstone 不迁移；目标活动 Tombstone 仍约束 current 与历史内容 |
| 14 | `RoleIdentityAliases` | 源数据库身份别名 | 排除 | 目标依据来源稳定身份与目标身份产生自己的别名 |
| 15 | `PortableImportReceipts` | Gacha Portable 本机接收证据 | 排除 | 不是来源事实；目标为 Archive 恢复生成新 Receipt |
| 16 | `PortableImportReceiptAccounts` | Receipt 本地账号映射 | 排除 | 来源本地账号 ID 不应进入目标映射 |
| 17 | `ArchiveDomainFacts` | 角色／武器／挑战当前事实或不可变观察 | 全部保留 | 解析为所属领域 DTO；不直接序列化 `SnapshotJson` Row |
| 18 | `ArchiveDomainRevisions` | 手工获取等领域 Revision | 保留逻辑内容 | 保留稳定 Revision 和 before/after；脱离源 ChangeSet/Undo |
| 19 | `DomainPortableReceipts` | 领域 Portable 本机接收证据 | 排除 | 目标 Archive 恢复生成统一 Receipt |
| 20 | `ChronicleScopeStates` | 可重建投影 epoch | 排除 | 恢复后由目标事实写入推进或重建 |
| 21 | `ChronicleGenerations` | 可重建读取快照 | 排除 | 不迁移 generation、过期时间或游标 |
| 22 | `ChronicleEntries` | 可重建 Chronicle 条目 | 排除 | 由目标领域事实和本地规则重新生成 |

## Schema 8 增量：4 张表

| # | 当前持久化对象 | 语义角色 | Archive v1 处理 | 目标端解释 |
|---|---|---|---|---|
| 23 | `PortableApplicationSettings` | 可移植应用设置的目标权威值 | 只通过 manifest 白名单设置表达 | 当前只承载 `RequireUniqueArchiveNames`；不得把 SQLite Row 直接写入包 |
| 24 | `ArchiveRestoreReceipts` | 目标本地恢复提交与幂等证据 | 排除 | 每次目标 Apply 生成自己的 Receipt；来源 Receipt 不迁移 |
| 25 | `ArchiveRestoreReceiptArchives` | Receipt 的来源→目标档案映射 | 排除 | 属于目标本地操作结果，不是来源档案事实 |
| 26 | `ArchiveRestoreReceiptAccounts` | Receipt 的来源→目标账号映射 | 排除 | 属于目标本地操作结果，不是来源账号事实 |

## Schema 9 增量：1 张表及 Receipt 演进

| # | 当前持久化对象 | 语义角色 | Archive v1 处理 | 目标端解释 |
|---|---|---|---|---|
| 27 | `ArchiveReplaceRecoveryPoints` | 当前设备 Replace 前的一致恢复点元数据 | 排除 | 设备本地安全状态；文件与元数据都不进入 Archive |

Schema 9 还为 `ArchiveRestoreReceipts` 增加恢复模式和 RecoveryPointId，并使
`ArchiveRestoreReceiptAccounts` 在目标独有账号被 Replace 删除后仍能保留历史映射。
这些都是目标设备的提交／审计状态，不迁移到另一个设备。

## Schema 10 增量：Archive 保真列

Schema 10 不新增业务表。它补齐从 Archive 恢复后再次导出时必须保留的 SQLite
承载：

- `PlayerArchives` 与 `GameAccounts` 的创建／更新时间原始偏移；
- `GachaRecords` 的 `ObservedAt` 和来源 provider／record／snapshot 引用；
- `GachaRevisions` 与 `ArchiveDomainRevisions` 的创建时间原始偏移。

旧库缺少这些列时迁移为空或使用旧值可证明的既有偏移，不以迁移时间、当前时间或其他
时间字段伪造历史。Schema 10 没有扩大 Archive v1 的逻辑范围，只保证 Accepted 语义
不会在 `导入 → 落库 → 再导出` 后静默丢失。

## Schema 11：未解析原因持久化

2026-10-29 的设备报告暴露出首次导入会丢失来源 `unresolved_reason`。Schema 11 为
`GameAccounts` 增加可空 `UnresolvedReason`，既有 Archive v1 字段原样落库再导出。
显式 null 不被补成占位原因；未知来源字符串也不被本地诊断替换。身份补全时该说明
清除；当前身份诊断仍由原有诊断服务计算，不把来源说明当作可执行身份。

v1～v10 迁移只延续旧 exporter 可证明的占位／未解析诊断；已经丢失的来源说明不推断。
本修复不改变 Archive v1 字段或版本，也不扩大比较器可忽略的内容。

## 非表状态

| 对象 | 当前事实 | Archive v1 处理 |
|---|---|---|
| `RequireUniqueArchiveNames` | Accepted 默认启用；Schema 9 已有 `PortableApplicationSettings` 权威 Store | v1 字段保留；导出读取权威值，恢复仅按确认后的白名单设置写入 |
| 当前页面选择 | WinUI 与 MAUI 分别在本机保存档案、账号和通行证选择 | 排除，选择偏好不改变业务事实 |
| Passport 账号和凭据 | SecureStorage／平台账户服务 | 排除；普通 Archive 不携带 Cookie、SToken、验证码、密钥 |
| 元数据和图标 | 内置卡池基线与可清理图标缓存 | 排除缓存；版本化公共元数据由应用提供，不作为私人 Archive 事实 |
| Android URI／Windows 路径 | 平台文件和窗口状态 | 排除 |
| 临时导入 staging | 应用私有会话文件 | 排除并在会话结束清理 |
| SQLite 主库／WAL／SHM | 当前存储实现 | 不作为公开载荷；仅允许内部一致快照读取 |
| 原始来源响应／附件 | 主库没有通用 RawSnapshot 或附件表 | Archive 不包含原始来源响应或本地 AI 聊天附件 |

## 领域路径

### Gacha

| 内容 | Gacha Portable 2.0 | Archive 1.3 和 1.4 |
|---|---|---|
| 已解析账号、标准字段完整的当前事实 | 支持 | 保留，继续使用 UIGF 4.2 标准通道 |
| 跨系统相同原始 ID | 按账号、系统区段和原始 ID 关联 | UIGF 保留分区，历史使用稳定键，见下文 Schema 15 |
| Unresolved 账号 | 拒绝整个选择范围 | 由 catalog 保留账号；事实由 Archive-native history 保存 |
| 缺 `item_id`／卡池类型等标准字段 | 拒绝整个选择范围 | 保存原字段和结构化不可标准化原因，不伪造 |
| 原时间偏移和来源 | supplement 保存 | 保留 |
| Gacha Revision | 不支持 | 保存逻辑 before/after 及稳定 Revision 引用 |
| Undo／ChangeSet／Receipt | 不支持 | 仍不迁移源状态；目标恢复另行生成 |

### 角色／武器

| 内容 | 角色与武器分类包 | Archive v1 |
|---|---|---|
| 全部不可变状态观察 | 支持 | 复用领域语义 |
| 角色详情、强化信息 | 分别至少 2.0、2.1 | 角色与武器子数据集分别至少 1.5、1.6 |
| 手工获取当前事实 | 支持 | 复用领域语义 |
| 手工获取 Revision | 支持 | 复用领域语义 |
| 空账号／空档案 | 领域文件本身不能完整表达 | catalog 保留 |
| 本地 Undo／Tombstone／Receipt | 不迁移 | 不迁移源状态 |

### 挑战

| 内容 | 挑战分类包 | Archive v1 |
|---|---|---|
| 三类挑战的全部不可变观察 | 支持，按字段最高 2.4 | 复用领域语义，挑战子数据集最高 1.5 |
| 当前最佳证据 | 派生 | 不保存；目标重建 |
| 未支持挑战模式 | 受控拒绝 | 不伪装支持；遇到已持久化未知领域对象则阻塞完整导出 |
| 空账号／空档案 | 领域文件本身不能完整表达 | catalog 保留 |

## 保真反例

以下任一情况都不能标记为完整逻辑 Archive：

1. 当前数据库存在 Gacha Revision，但包只有当前 UIGF。
2. 选择范围存在 Unresolved 账号或不完整 Gacha，exporter 静默跳过。
3. 删除空档案或没有事实的账号，因为记录数为零。
4. 将两个档案中同一 UID 的账号事实合并。
5. 将源 `ChangeSetId`、目标本地版本或 Chronicle generation 当作跨端稳定身份。
6. 把 LocalOnlyTombstone 当作远端删除传播，或由历史载荷绕过目标 Tombstone。
7. 用当前时间、导出时间或导入时间填充未知业务发生时间。
8. 丢失原始时区偏移、Completeness 声明范围或来源端 provenance。
9. 忽略未知必需 Dataset 仍报告“完整恢复”。
10. 多个领域在不同读取时点导出，却宣称来自同一备份快照。

## 当前支持边界

- 当前写出 [Archive 1.5](ARCHIVE_V1_PROPOSED.md) 和 [Gacha Portable 2.0](GACHA_PORTABLE_V2.md)，抽卡标准载荷使用 UIGF 4.2。旧版分类包 1.x 仅覆盖祈愿。
- [Phase 8C 退出评审](../project/PHASE_8C_EXIT_REVIEW.md)记录了当期双端文件往返与中断恢复结果。该验收不涵盖其后扩展的札记、成就、颂愿和新版角色、挑战详情。
- 当前容器和领域格式仍为内部契约。各版本覆盖见[格式索引](README.md)。

## Schema 12 维护修复

目标端历史 Archive Receipt 在目标档案删除后保留原映射 ID。Gacha Portable 的原提交摘要属于接收端本机操作记录。这两类信息均排除于 Archive v1.0。Schema 12 保留 Archive 格式和范围。

## Schema 13 旅行者札记

| 内容 | Archive 1.1～1.5 往返要求 |
|---|---|
| 归属 | 通过目录映射到目标档案内账号和角色。保存已过官方查询期的月份，同 UID 不同档案各自独立。 |
| 官方月报 | 统计年月和日期、采集时间及偏移、当月和前月、当日和前日的两种金额、原石等级字段和官方环比逐项相同。 |
| Starward 月报 | Archive 1.2～1.5 的札记数据集 1.1 保留来源、导入时间及偏移、统计年月、当月和前月金额、等级和环比。官方统计日、采集时间、当日和前日金额保持未知，见 [ADR 0037](../decisions/0037-windows-third-party-import.md)。 |
| 明细 | 按原顺序保留币种、来源编号、描述、金额和当地时间，同秒完全相同的奖励保留全部出现次数。 |
| 来源分布 | 原石保留官方分类的顺序、编号、名称、金额和百分比。摩拉按编号和描述在本地重算，校验各组金额和占比。 |

Archive 1.0 的领域清单保持不变。目标账号已有的札记在合并、映射和覆盖旧版支持的领域时保留。旧包的整档替换若将连带删除含札记的账号，预览和事务均拒绝。导出的札记 Markdown 仅供阅读。参见 [ADR 0034](../decisions/0034-travelers-diary-archive.md)。

## Schema 14 成就记录

| 内容 | Archive 1.2～1.5 往返要求 |
|---|---|
| 归属 | 按目录映射到档案内账号副本，角色身份保持一致，同 UID 其他副本独立 |
| 事实 | 成就整数 ID、状态 0 至 3、原始进度、未知或整秒完成时间 |
| 来源 | 记录时间及两种时间的原偏移、标准导入、本地采集或手动记录。仅本地采集携带采集器和游戏版本 |
| 更正 | 手动记录只保留当前值和来源。本地更正前后快照不入包，恢复覆盖或删除记录时同步清除 |
| 旧包 | 1.0、1.1 不覆盖成就，保留本地记录，拦截连带删除已保存成就的账号 |

见 [ADR 0036](../decisions/0036-achievement-archive.md)。目录展示数据不随包迁移。

## Schema 15 颂愿

| 内容 | Archive 1.3 和 1.4 往返要求 |
|---|---|
| 归属 | 与祈愿共享原神账号副本，两个系统相同的原始 ID 各自独立。 |
| 当前事实 | 标准区段保留数字 ID、原始子池、期次和可选 UP 标记。历史扩展保留稳定键、原时间精度、偏移和来源。 |
| 非标准事实及修订 | Gacha history 1.1 独立承载完整的原始字段。每个修订前后快照保留各自的期次和 UP 标记。 |
| 旧包 | 1.0～1.2 只覆盖祈愿，保留本地颂愿记录及其修订，拦截连带删除含有这些数据的账号。 |

## Schema 17 背包快照

| 内容 | Archive 1.4～1.5 往返要求 |
|---|---|
| 归属 | 按目录映射档案内的账号及角色身份。同一 UID 的不同副本互不覆盖。 |
| 观察 | 保持快照 ID、材料类别、九项声明 ID、实际读到的每一项及数量、覆盖、来源、观察和入库时间及原始偏移。 |
| 历史 | 不同观察即使数量相同仍分别保留。重复导入同一观察无变化，同键异值必须阻断。缺项与明确的零可区分。 |
| 全部物品 | 1.5 保留来源类型、实例 ID、数量及显式未知、到期信息、武器与圣遗物属性、标记及原始有序词条。分组头和所有数据页作为一个观察校验。 |
| 缺省与空集 | 1.0～1.3 未覆盖背包。1.4 只覆盖九项材料，保留全部物品快照和所属账号。1.5 覆盖两种快照。空集只在明确确认替换时清空目标范围。 |
| 本地或派生信息 | 排除客户端路径、采集通信参数、原始输出、临时数据库、图标、筛选状态和计算出的差值。 |
