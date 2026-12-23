# FurinaChronicle

FurinaChronicle 是一个以本地数据为核心的原神个人历史档案应用。它用于持续保存、交换和分析官方服务不会长期保留的个人游戏数据，而不是替代游戏启动器、安装器或修复工具。

当前处于 **Phase 11 · 0.11.0**。Windows 使用 WinUI 3，Android 使用 .NET MAUI。本地档案、查询和文件交换可离线使用，在线采集需要相应的官方服务。详见[开发进度与验收范围](docs/project/DEVELOPMENT_STATUS.md)和[路线图](docs/project/ROADMAP.md)。

[下载开发版](https://docs.dakang233.com/furinachronicle/download/) · [Android APK 发布记录](https://github.com/DaKang233/FurinaChronicle/releases/tag/android-dev)

## 记录与迁移

- **抽卡分析** 支持在「原神·祈愿」和「原神·颂愿」之间切换，再查看总览、明细、历史、日历和物品。首个稀有物品从第一条可见记录起含首尾计数，间隔统计排除首段。见[计数与保底规则](docs/decisions/0038-genshin-odes.md)。
- **角色与周期挑战** 可回看角色、已装备武器和三类高难挑战。挑战只展示同一次采集取齐该期实战详情的快照。没有可展示记录的期次无法据此判断玩家是否参加。
- **旅行者札记** 分原石和摩拉两种收入日历。可查看逐笔明细、来源分布和月度对比，导出整月 Markdown。原石保留官方分类，摩拉按明细统计。
- **跨应用交换** 抽卡使用 UIGF 4.2，成就使用 UIAF。迁移抽卡来源可使用抽卡分类包 2.0（`.zip`），迁移多个领域可使用完整逻辑备份 1.3（`.fca`）。旧版备份的恢复范围见[格式与兼容说明](docs/specifications/README.md)。

Windows 在「登录账号」中选择通行证及关联角色，采集默认沿用该选择。需要逐次选择时，在设置中打开「采集前始终询问通行证和角色」。临时改选不影响默认值。Android 各入口的账号要求见[数据采集](docs/architecture/DATA_ACQUISITION.md)。

开始开发或使用 Agent 修改本仓库前，请先阅读：

1. [项目文档索引](docs/README.md)
2. [项目宪章](docs/project/PROJECT_CHARTER.md)
3. [数据原则](docs/principles/DATA_PRINCIPLES.md)
4. [Agent 与开发约束](AGENTS.md)

文档中标记为“目标模型”的内容不表示数据库迁移已经实现。

## 构建与运行

需要 .NET 10 SDK、Git；Windows 额外需要 Windows App SDK 运行环境（发布物已自包含）与 .NET MAUI workload（仅构建旧宿主或 Android 时）。

应用、共享库和测试项目位于 `src/`。从仓库根目录打开 `FurinaChronicle.slnx`，工程工具位于 `eng/`。

```powershell
# 自动化回归
dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj -c Release -m:1 --nologo

# Windows 默认宿主：独立 WinUI 3（unpackaged、自包含）
pwsh -File .\eng\Publish-WinUI.ps1
.\artifacts\windows-winui\win-x64\FurinaChronicle.Windows.exe

# 旧 MAUI Windows 宿主（长期保留，供兼容性验证）
dotnet publish src/FurinaChronicle.App/FurinaChronicle.App.csproj `
  -f net10.0-windows10.0.19041.0 -c Release -p:RuntimeIdentifierOverride=win-x64 `
  -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:SelfContained=true

# Android 普通应用（使用已配置的 Android SDK，包含应用程序集）
dotnet build src/FurinaChronicle.App/FurinaChronicle.App.csproj -f net10.0-android -c Debug `
  -p:EmbedAssembliesIntoApk=true
```

Android SDK 位于非默认目录时，可追加 `-p:AndroidSdkDirectory="E:\AndroidSDK"` 并按实际路径调整。真机发布与覆盖安装见 [Android 部署说明](docs/development/ANDROID_PHYSICAL_DEVICE_DEPLOYMENT.md)。

Windows 默认入口、安装程序及升级说明见 [WinUI 发布与默认入口](docs/project/UI6_RELEASE_PACKAGING.md)。默认直接使用与旧 MAUI Windows 宿主相同的生产数据库。首次接管已有库须完成校验、强制备份与确认。显式设置 `FURINA_UI1_DIRECTORY` 时使用隔离测试目录。

Windows 的「设置」提供三个独立开关，分别控制当前用户登录时自启动、启动时收起到托盘和关闭时收起到托盘，默认均关闭。单击托盘图标或再次启动同一数据目录的程序可以恢复窗口。右键可隐藏窗口、打开常用页面或退出。使用版本化安装目录升级后，请在新版本中重新检查登录启动项。

在 Windows「设置 → 原神程序」中选择国服 `YuanShen.exe` 或国际服 `GenshinImpact.exe`。可保存多个安装位置，包括同服的多个客户端。添加后设为当前目标，可以随时切换。Yae 采集前可以重新选择符合区服的程序，或仅为本次浏览其他位置。移除路径不会删除游戏，路径不进入备份。

Windows 和 Android 的角色详情默认显示全部有等级的天赋，包括 Lv. 1 和固有天赋。启用「开发者模式」后也会显示未提供等级的天赋。

## Windows 第三方导入

在侧栏选择「第三方导入」，或从开始菜单、发布目录中的 `FurinaChronicle.Importer.exe` 打开专用窗口。主程序已运行时会沿用当前数据目录和会话。

|来源|选择的数据库|可以迁移的原神记录|
|---|---|---|
|胡桃 / SnapHutaoRemastered|`Userdata.db`|祈愿、颂愿、独立成就档案、三类挑战|
|Starward|`StarwardDatabase.db`|祈愿、颂愿、三类挑战、旅行者札记月报和逐笔收入|
|FufuLauncher|`metadata.db`、`achievements.db` 或 `archives` 下的档案、`cycle_challenge.db`|依次对应祈愿、成就、三类挑战，每次选一个文件|

1. 选择来源程序，在候选列表选文件或点「浏览」，再点「读取记录」。如果提示数据库正在变化，请先退出来源程序。读取使用临时副本，原库保持不变。
2. 选择目标档案。已有 UID 的记录只能写到该档案内相同 UID 的账号。无 UID 的成就档案需要手动分配，未分配会跳过。新建档案和添加账号分别确认并立即保存。
3. 按账号勾选类别，点「预览导入」核对数量、重复和冲突，再点「确认导入」。各批次单独提交，失败后可重新预览。建议先备份目标档案。

三类挑战包括深境螺旋、幻想真境剧诗、幽境危战。仅接收证据完整的单期，缺失明细的期次不会与其他来源拼接。已保存的同一期、同月札记遇到冲突时保留本地值。Starward 未保存的统计日和当日对比显示为未知。没有玩家进度的成就目录会跳过。此次不迁移背包、登录账号或凭据。

导入旧版胡桃颂愿时，预览会列出可能误标为 UTC 的记录，默认按目标服区当地时间解释。确认原时间确为 UTC 时可按账号改选。该设置只影响本次导入，不改写已有记录。

同时迁移多个来源时，建议先读取胡桃或 FufuLauncher，再读取 Starward。前两者可能保留额外的剧诗祝福说明链接。已有完整引用时，导入缺少引用的同一战绩可自动跳过。反向导入会提示有额外说明，保留已有记录。预览还会提示助演次数、排行榜、敌人明细或用时等差异，便于核对。详见 [ADR 0037](docs/decisions/0037-windows-third-party-import.md)。

## 成就记录

Windows 从侧栏或托盘进入「成就记录」，Android 从数据页进入。先选择档案和原神账号，可按系列、状态、隐藏标记、每日委托或关键词查找。内置 7.3 中文目录及 75 个系列图标。目录里没有保存进度的条目标为「未记录」。缺项不能用来判断玩家是否完成。

- 选择「编辑」可以手动补录或更正状态和进度。完成时间按 UTC+8 填写，留空表示未知。改回未完成会清除完成时间。后续导入遇到不同的手动记录时默认保留，采用导入值需另外确认。
- 从剪贴板或文件导入 [UIAF](https://uigf.org/zh/standards/uiaf.html) v1.0 或 v1.1 时，请核对预览中的档案、账号和变更数量。导出 UIAF v1.1 或 Markdown 会包含所选账号全部已记录项，忽略当前筛选。完整逻辑备份自 1.2 起保留成就状态和来源。
- Windows 的「通过 Yae 采集」使用可选的 [YaeAchievement 5.9.3](https://github.com/HolographicHat/Yae/releases/tag/5.9.3) 独立进程。应用在用户确认后按需下载并校验该程序。关闭游戏后选择原神 7.3.0 客户端，按提示进入世界，拒绝复用旧缓存。Yae 会联网检查更新，可能保留本地缓存并在结束后关闭游戏。应用设置本机共用的 Yae 遥测禁用标记。取消仅停止等待。输出通常不含 UID，必须自行确认归属。
