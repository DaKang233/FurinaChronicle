# 三类高难挑战 P0 验收

2026-12-17，Windows，基于 `master` 的 `6d7bd94` 和本地修改。判据见[挑战历史规范](../specifications/CHALLENGE_HISTORY_V1.md)，字段去向见[官方接口核查](OFFICIAL_API_FIELD_COVERAGE.md)。

## 国服只读验证

在本次授权的登录账号中核对游戏角色绑定。使用正式来源和采集服务，目标为新建临时档案。每个模式在一轮内取得本期和上期，独立原子提交。以下只记录分支和验证结果，未保留原始响应、账号标识或个人战绩文件。

| 模式 | 本次实际覆盖 | 复核重点 |
|---|---|---|
| 深境螺旋 | 纯免打与有半场记录的期次 | 免打星数只计一次，未实战不虚构角色或通关时间，实际出战明细重开仍可用 |
| 幻想真境剧诗 | 一期无战绩，另一期含普通幕和与普通幕同号的两场圣牌挑战 | 分开识别圣牌，概览与详情四个不同计数均保留，奖章按普通幕核对 |
| 幽境危战 | 一期无战绩，另一期有单人最佳和明确无记录的联机分支 | 三关秒数之和与分支汇总一致，强敌、队伍及机制可离线回看 |

共检查 6 个期次，保存 4 份合格观察。明确无战绩的 2 期不产生空快照。原业务库不参与本次验证。

## 重开与交换

1. 关闭采集库并重开。核对原始记录数、符合展示条件的记录数、每个模式和期次的当前证据 ID。关闭联网元数据查询，使用共享展示模型构造每份详情。
2. 从该库导出挑战分类 Portable 2.4，读入、规划并应用至另一空库。重开后按观察 ID 对齐，比较 `ArchiveRestoreSemanticDigest.ForChallenge`、标题、观察说明和详情分节文字。
3. 从导入库生成完整 Archive，验证挑战子数据集为必需的 1.5。执行暂存、预览、确认和恢复到第三份空库。关闭重开后重复上述核对。

三个阶段均读到相同的 4 份合格观察，各份业务摘要与离线展示内容均一致。临时库和暂存目录已清理。不同档案的本地账号副本 ID 可以变化，不以数据库文件字节相同为目标。

## 自动回归入口

- `PlanArchiveRestoreTests.CollectedSeasonsRemainCompleteAfterReopenPortableAndArchiveRestore` 用合成 HTTP 响应逐模式采集两期，核对每次重开及往返后的业务字段和语义摘要。
- `ChallengeHistoryStateTests.ArchiveKeepsUnsupportedObservationsButEveryVisiblePageUsesTheLastQualifiedSnapshot` 混合旧摘要、声明部分和合格战绩，检验筛选先于期次、分页、计数及当前证据选择。
- `RecentChallengeResponseTests`、两种 `HoYoGameRecord*SourceTests` 与两种采集服务测试覆盖窗口不齐、未知字段、跨期、同批回滚、取消、判重和撤销。
- 分类包和 Archive 的兼容用例覆盖旧版原样读取、未知未来版本及带有效校验和的降版伪装。旧版只有摘要仍可在机器格式往返，不进入战绩和完成节点。

## 界面和构建

- Release 测试共 1,568 项通过，失败和跳过均为 0。版权头和 Git 差异空白检查通过。
- WinUI x64 Release 构建通过。通过独立目录启动测试实例，用合成库验证仅免打、有战斗详情和仅旧摘要的三个深渊期次。实际列表只出现前两期。切换期次能看到楼层与间，再切换模式能看到剧诗幕次和危战关卡。切换后旧模式详情已清空。
- Android Release 构建通过。在只读 Pixel 7 API 36 模拟器上安装独立包名的 Debug x64 包，使用相同的合成库。首次下载角色和武器公共元数据失败曾阻塞启动，现仅在公共目录不可用时继续使用本地记录。资料缺失时显示已有名称或 ID，依赖元数据的业务操作仍须通过自身校验。
- Android 详情以当前快照的概览作为首项，随后列出可滚动的战绩分节。实测可见免打和实战两期、层间上下半阵容、剧诗难度与奖章及逐幕战绩、危战单人总秒数和三关，滚动到底部可见联机无记录。切换期次或模式后仍可见对应的观察时间。

## 验证边界

国服实测覆盖本次账号返回的分支。HoYoLAB、危战联机有成绩等其他分支使用合成响应验证。真实战绩的往返在 Windows 临时库使用正式编解码器与恢复流程完成。未对生产库执行升级或恢复，未验证 Android 真机登录、实机刷新和新版文件的跨设备往返。

## 剧诗进度复核（2026-12-29）

本节补充[独立详情进度](../specifications/CHALLENGE_HISTORY_V1.md#剧诗独立详情进度内部-25)的验证。国服授权只读检查在同一轮取到两期，覆盖总览与演出进度不同、两者相同以及月谕模式尚未通关仍保留未挑战位置的情况。只在内存中运行来源映射、整期复核与共享展示模型，未保存原始响应或写入正式档案。

- `TheaterDetailsTests` 以合成响应覆盖五档难度的进行中战绩、零奖章、分别领先的进度、仅奖章位置不同、不同难度、隐藏统计和明细不完整。参照 `ThirdPartyChallengeReaderTests` 核对胡桃、Starward 和 FufuLauncher 导入。
- `ChallengeModeCollectionTests.TheaterTracksOverviewOnlyChangesAndNeverCombinesPerformancesAcrossRefreshes` 通过正式采集入口验证总览变化、单个圣牌奖章变化、重复采集、返回旧进度、上期截断以及后续刷新。重开后保留独立历史，拒绝的批次不改变当前观察。
- `PlanArchiveRestoreTests.CollectedSeasonsRemainCompleteAfterReopenPortableAndArchiveRestore` 同时覆盖共用进度和独立进度，验证最低版本、重开、重复导入、可读报告、备份恢复和冒称旧版时拒绝。
- 使用合成库从 Windows 导出分类挑战 2.5 与带必需挑战子数据集 1.6 的 Archive。独立 Android x64 验证程序在 API 36 模拟器上分别导入和恢复、关闭重开、构造详情并重新导出。回到 Windows 再次导入和恢复，业务摘要一致。WinUI 成品在隔离目录中首次打开和刷新后均显示两组进度及实际幕次。未验证海外服在线返回或 ARM64 真机。

## 深境螺旋和幽境危战进度复核（2026-12-29）

按[各模式适配范围](../specifications/CHALLENGE_HISTORY_V1.md#各模式适配范围)复核。对照胡桃 `dc270e975` 的 `SpiralAbyssView`、`HardChallengeService` 和 `DataEntryView`，以及 Starward `7970990a2` 的 `HyperionGenshinClient`、`GameRecordGenshinService` 和 `StygianOnslaughtPage`。胡桃过滤无角色的排行空位。两者按危战返回的实际关卡读取，单人及联机可独立有成绩。本项目再用各自总秒数核实明细已读齐。

授权只读检查使用默认国服角色。修复前后两期深渊和两期危战均能通过，覆盖免打后实战、单人三关与联机明确无记录。只在内存中处理接口响应，未写入正式档案。以下边界使用合成样例。

- `SpiralAbyssProgressTests` 遍历无免打及免打至第 9、10 层后的 51 种实战进度，每种覆盖最后一间零至三星和缺少最后一队。另测仅免打、重打、占位、零星时间和六类排行。核对免打星数只计一次。
- `StygianDetailsTests` 覆盖单人和联机各零至三关的 16 种组合。分别检查明确无成绩、未评级但有正数成绩、只有零汇总、缺少强敌或阵容、漏关、跨分支抵消等情况。`ChallengeModeCollectionTests` 验证重复、进度变化及上期截断时的原子性。`ThirdPartyChallengeReaderTests` 使用合成胡桃和 Starward 数据库复核同一边界。
- `PlanArchiveRestoreTests.CollectedSeasonsRemainCompleteAfterReopenPortableAndArchiveRestore` 验证双期采集、重开、分类导入、判重、备份恢复、详情与 Markdown 报告。既有字段可以承载本次进度，无需升级交换格式。
- Windows 导出五份合成观察，覆盖深渊第一层单场零星、仅免打、免打后双半场零星、危战单人一关联机两关、仅联机一关。Android x64 独立验证程序在只读 API 36 模拟器上分别导入分类挑战 2.4 和恢复必需挑战子数据集 1.5，重开后构造详情并导出。回到 Windows 再次导入和恢复后，五份语义摘要逐一相同。
- 在隔离目录运行 WinUI x64 Release，切换深渊的三个期次，确认单场没有额外下半，纯免打仅显示汇总，没有把空楼层列为零星。切换危战并刷新，确认单人和联机的关数、难度、总秒数分别对应当前选择。仅有联机成绩时默认显示联机，切回单人只提示一次无记录。未验证海外服在线返回、Android 客户端登录或 ARM64 真机。
