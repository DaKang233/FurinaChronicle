# WinUI 抽卡文件导出

已支持祈愿和颂愿。系统与记录身份见 [ADR 0038](../decisions/0038-genshin-odes.md)。文末保留 2026-11-19 的文件保存验收。

## 范围与选项

抽卡页「导出」冻结当前档案和账号列表，默认勾选当前账号或档案多选范围。用户可逐个勾选、恢复当前选择、全选或清空，没有选择时不能继续。三种格式均导出勾选账号的全部本地祈愿和颂愿，当前系统、视图、筛选和分页不截断导出。玩家的全部历史是否齐全仍由玩家判断。

三种格式均可选简体中文、繁体中文、英文。UIGF 4.2 提供兼容预设、最小预设和七个高级选项。恢复默认将语言还原为简体中文、字段还原为兼容预设。

- `info.lang` 和账号 `lang` 控制语言标记。`hk4e` 中祈愿记录可选 `count`、`name`、`item_type` 和 `rank_type`。
- 「空 hk4e_ugc 兼容节点」仅控制没有颂愿时是否写出空数组。只要有颂愿，即使选择最小预设也会写出 `hk4e_ugc`，使用原始记录 ID、原始池号、期次、已保存的物品字段、星级和时间，已知时写出 `is_up`。两系统允许同号。
- CSV 和 XLSX 固定为 30 列。「所选范围保底内计数」按账号和共享池分别累加，角色活动祈愿 301／400 共用计数，活动颂愿各子池共用计数。常驻颂愿遇到四星时重置，活动颂愿遇到五星时重置。表格没有独立的颂愿期次和 UP 标记列。需要保留这些字段时使用 UIGF 或[抽卡数据集](../specifications/GACHA_PORTABLE_SUPPORT.md)。

## 离线与安全

生产 WinUI 注入 `CachedGachaItemMetadataProvider`，按物品目录和 ID 查询本地多语言缓存，颂愿 ID 未命中时还可查询内置目录。导出不触发联网更新。缺少目标语言时沿用已有名称。无法取得 UIGF 必需字段时明确失败。

快照中的账号 GUID 在显示选项后冻结，再交给 LoadGachaExportData 验证归属。复用现有 UIGF／表格服务、暂存文件、系统文件保存器、目标目录同级临时文件和最终替换；没有新的事实写入、导入／覆盖或业务事务路径。取消选项不生成文件，取消系统保存不保存目标文件。

## 代码入口

- [导出选项](../../src/FurinaChronicle.Windows/Pages/Gacha/GachaPage.ExportOptions.cs)和[后台生成与保存](../../src/FurinaChronicle.Windows/Pages/Gacha/GachaPage.Export.cs)。
- [UIGF 写出器](../../src/FurinaChronicle.Infrastructure/Gacha/Uigf/V4_2/UigfV42GachaWriter.cs)、[表格写出器](../../src/FurinaChronicle.Infrastructure/Gacha/Exporting/GachaTableExportWriter.cs)和[离线元数据提供者](../../src/FurinaChronicle.Infrastructure/Gacha/Metadata/CachedGachaItemMetadataProvider.cs)。
- [双系统 UIGF 往返](../../src/FurinaChronicle.Tests/Infrastructure/Gacha/OdeGachaRoundTripTests.cs)、[表格共享计数](../../src/FurinaChronicle.Tests/Infrastructure/Gacha/Exporting/GachaPoolExportTests.cs)和[语言回退](../../src/FurinaChronicle.Tests/Infrastructure/Gacha/Metadata/SqliteGachaItemMetadataProviderTests.Export.cs)测试。

## 2026-11-19 文件保存验收（祈愿）

- 全量 Release 1204/1204，0 失败／跳过。新增五例验证缓存与实际语言输出；原导出编码、预设及公式转义回归通过。
- WinUI x64 Debug、Release 均 0 警告／错误。
- 最终 Debug 产物、隔离合成 SQLite、真实 Windows 系统“另存为”：账号多选、空选择禁止、两种预设和七个开关、恢复默认、语言／格式切换、取消均通过。
- 最小 UIGF 实际保存两个指定账号；可选字段全部省略，必要字段仍在。CSV／XLSX 实际各保存 629 条记录、30 列。
- 系统保存器由代理进程提供，UIA 显示为应用内子窗口且编辑／保存控件不提供操作 Pattern；选项使用 UIA，原生文件编辑使用限时 WM_SETTEXT 和异步 BM_CLICK。没有以虚假文件写入替代系统保存器。
- 原有档案、账号、共享身份、抽卡和修订表行内容哈希与输入合成副本一致；quick_check=ok、foreign_key_check 无结果。
- 证据：E:/Workspace/FurinaWorkspace/.validation/winui-export-20261119；最终脚本 Check-Export-Verified.ps1，结果 uia-verified-results.txt、database-results.txt，产物 selected-minimal-verified.json、all-accounts-verified.csv／xlsx。
- 测试按职责拆分后元数据定向复验 14/14。Android Debug 含程序集、显式 E:\AndroidSDK 编译通过，0 警告／错误，3 分 10.26 秒；Signed APK 92,334,464 字节。没有安装／真机交互。此证据不代表真实账号或外部服务验收。
