# Gacha Portable 支持矩阵

当前写出 [2.0](GACHA_PORTABLE_V2.md)，兼容读取 [1.x](GACHA_PORTABLE_V1.md)。格式未公开发布。版本语义见 [ADR 0038](../decisions/0038-genshin-odes.md)，覆盖规则见 [ADR 0015](../decisions/0015-unified-full-gacha-import-mode.md)。

| 能力 | 版本/平台 | 当前状态 |
|---|---|---|
| Furina Gacha Portable 读取 | `1.x`、`2.x` | v1 自动迁移为祈愿，v2 支持祈愿与颂愿，未知枚举受控拒绝 |
| Furina Gacha Portable 写出 | [`2.0`](GACHA_PORTABLE_V2.md) | 只接受已解析原神账号及满足 UIGF 必需字段的记录 |
| Future major | `3.x+` | 写数据库前拒绝，错误码 `UnsupportedVersion` |
| 标准载荷 | UIGF `v4.2` | 每账号独立，可单独读取。v2 按账号、系统与原始记录 ID 关联补充项 |
| 数据库导出 | SQLite Schema 15 | 单只读事务、游标分页、临时文件验证后替换 |
| 导入 Inspect/Validate/Migrate | Windows/Android 共用代码 | 已实现纯格式读取和校验 |
| 导入 Plan/Preview | Windows/Android 共用代码 | 只读规划，默认仅补充（`AddOnly`），全量模式允许覆盖同记录（`ReplaceExisting`）。预览列出新增、覆盖、保留和冲突 |
| 生产 Apply | SQLite Schema 15 | 档案、身份、账号、别名、事实、修订、收据和 ChangeSet 同事务。目标或相关事实变化时拒绝过期预览，不删除来源缺失记录 |
| 产品文件导出 | Windows | ZIP 包可选当前账号范围或档案全部账号 |
| 产品文件导出 | Android | ZIP 包覆盖当前档案全部账号 |
| v2 双系统往返 | 自动化 | 已验证内存与索引读取、数据库导入、旧包兼容、重开与再次导出，跨设备文件传输待验收 |
| v1 文件选择器实机往返 | Windows ↔ Android | 维护者确认导入导出、进度反馈、操作锁定及快路径。重复导入幂等，多次进程中断后数据正常 |

两端均按导出账号范围包含祈愿与颂愿，抽卡页当前系统和筛选不限制包内容。[CSV 和 XLSX](../architecture/WINUI_GACHA_EXPORT.md)是独立的可读导出选项。需要修订历史和其他领域数据时使用[档案备份](../architecture/BACKUP_AND_RESTORE.md)。

## 产品路径和验证范围

导入时先以有限缓冲区复制到私有暂存文件并计算容器 SHA-256。随后用会话专用 SQLite 索引关联 UIGF 和补充项，分页生成计划与冲突清单，再经两遍分页读取，在主数据库的单一事务中提交。产品界面使用索引读取器，旧 `IGachaPortablePackageReader` 用于兼容读取和小型测试样本。SQLite 导出和 ZIP 交付复验也采用分页或流式读取。

[v2 数据库往返测试](../../src/FurinaChronicle.Tests/Infrastructure/Gacha/Portable/GachaPortableDatabaseExportTests.cs)先读入含同号祈愿与颂愿的 [2.0 示例包](examples/gacha-portable-2.0.fcgp)，再以覆盖模式读入[仅含祈愿的 1.0 包](examples/gacha-portable-1.0.fcgp)。重开后重新导出的三条记录仍保留原始时间、来源、期次和已有的 UP 标记。双端构建成功或导入标准 UIGF 的模拟器验证均不能代替 v2 ZIP 的跨设备往返。

## v1 历史验收

2026-10-18 的 Windows x64 和 Android Release 构建均通过，0 警告、0 错误。Windows x64 宿主完成了 10 万条读取和规划的自动化验证。双端真实样本为 9 个账号、14,484 条记录，空目标新账号在无 Tombstone 且无历史引用时使用受限快路径。Windows x64 临时数据库两份样本端到端分别为 2,854 ms 和 2,781 ms，Apply 为 930 ms 和 936 ms。维护者确认该样本双端导入均可在数秒内完成。快路径之外仍保留完整版本和 Tombstone 检查。10 万条真实数据的设备级耗时、峰值内存、中断与低空间组合验证仍待补充。2,000,000 条是防御性安全上限。

## 结构化错误

`GachaPortableErrorCode` 当前覆盖：包无效、不支持版本/枚举/账号、必需字段缺失、重复或无效引用、无效路径、意外/缺失条目、长度/哈希/记录数/记录内容不一致、资源超限和输入不可寻址。

错误包含可用时的载荷路径和记录 ID；不得包含 Cookie、SToken、AuthKey 或其他秘密。

版本字段接受 ASCII `1`、`2` 或相应主版本加点和非空十进制次版本。同一主版本的可选字段按兼容规则读取，其他主版本和不合语法的字符串在写库前拒绝。Schema 12 起保存新 Portable 操作的原计数及账号结果，包括 NoOp。旧收据以及随永久删除清理的摘要通过 `HasOriginalCounts = false` 表示计数不可恢复。
