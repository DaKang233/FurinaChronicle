# FurinaChronicle

FurinaChronicle 是一个以本地数据为核心的原神个人历史档案应用。它用于持续保存、交换和分析官方服务不会长期保留的个人游戏数据，而不是替代游戏启动器、安装器或修复工具。

当前优先支持 Windows 与 Android。没有 FurinaChronicle 服务端时，核心采集、归档、查询、导入、导出和备份能力仍应正常工作。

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

# 旧 MAUI Windows 宿主（保留一个发布周期，用于回退）
dotnet publish src/FurinaChronicle.App/FurinaChronicle.App.csproj `
  -f net10.0-windows10.0.19041.0 -c Release -p:RuntimeIdentifierOverride=win-x64 `
  -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:SelfContained=true

# Android Emulator（x64 验证包）
dotnet build src/FurinaChronicle.App/FurinaChronicle.App.csproj -f net10.0-android -c Release `
  -r android-x64 -p:AndroidSdkDirectory=<Android SDK 路径> -p:Phase8CValidationMode=true `
  -p:EmbeddedAssembliesIntoApk=true
```

Windows 默认入口、生产库迁移、回退与已知功能差距见 [WinUI 发布与默认入口](docs/project/UI6_RELEASE_PACKAGING.md)。默认直接使用与旧 MAUI Windows 宿主相同的生产数据库；首次接管已有库须完成校验、强制备份与确认。显式设置 `FURINA_UI1_DIRECTORY` 时使用隔离测试目录。

Windows 的「设置」提供三个独立开关，分别控制当前用户登录时自启动、启动时收起到托盘和关闭时收起到托盘，默认均关闭。单击托盘图标或再次启动同一数据目录的程序可以恢复窗口。右键可隐藏窗口、打开常用页面或退出。使用版本化安装目录升级后，请在新版本中重新检查登录启动项。

## Windows 第三方导入

在侧栏选择「第三方导入」，或从开始菜单、发布目录中的 `FurinaChronicle.Importer.exe` 打开专用窗口。主程序已运行时会沿用当前数据目录和会话。

|来源|选择的数据库|可以迁移的原神记录|
|---|---|---|
|胡桃 / SnapHutaoRemastered|`Userdata.db`|抽卡、独立成就档案、三类挑战|
|Starward|`StarwardDatabase.db`|抽卡、三类挑战、旅行者札记月报和逐笔收入|
|FufuLauncher|`metadata.db`、`achievements.db` 或 `archives` 下的档案、`cycle_challenge.db`|依次对应抽卡、成就、三类挑战，每次选一个文件|

1. 选择来源程序，在候选列表选文件或点「浏览」，再点「读取记录」。如果提示数据库正在变化，请先退出来源程序。读取使用临时副本，原库保持不变。
2. 选择目标档案。已有 UID 的记录只能写到该档案内相同 UID 的账号。无 UID 的成就档案需要手动分配，未分配会跳过。新建档案和添加账号分别确认并立即保存。
3. 按账号勾选类别，点「预览导入」核对数量、重复和冲突，再点「确认导入」。各批次单独提交，失败后可重新预览。建议先备份目标档案。

三类挑战包括深境螺旋、幻想真境剧诗、幽境危战。仅接收证据完整的单期，缺失明细的期次不会与其他来源拼接。已保存的同一期、同月札记遇到冲突时保留本地值。Starward 未保存的统计日和当日对比显示为未知。没有玩家进度的成就目录会跳过。此次不迁移背包、登录账号或凭据。

## 成就记录

Windows 从侧栏或托盘进入「成就记录」，Android 从数据页进入。先选择档案和原神账号，可按系列、状态、隐藏标记、每日委托或关键词查找。内置 7.3 中文目录及 75 个系列图标。目录里没有保存进度的条目标为「未记录」。缺项不能用来判断玩家是否完成。

- 选择「编辑」可以手动补录或更正状态和进度。完成时间按 UTC+8 填写，留空表示未知。改回未完成会清除完成时间。后续导入遇到不同的手动记录时默认保留，采用导入值需另外确认。
- 从剪贴板或文件导入 [UIAF](https://uigf.org/zh/standards/uiaf.html) v1.0 或 v1.1 时，请核对预览中的档案、账号和变更数量。导出 UIAF v1.1 或 Markdown 会包含所选账号全部已记录项，忽略当前筛选。跨设备保留来源请使用 .fca 1.2。
- Windows 的「通过 Yae 采集」使用可选的 [YaeAchievement 5.9.3](https://github.com/HolographicHat/Yae/releases/tag/5.9.3) 独立进程。应用在用户确认后按需下载并校验该程序。关闭游戏后选择原神 7.3.0 客户端，按提示进入世界，拒绝复用旧缓存。Yae 会联网检查更新，可能保留本地缓存并在结束后关闭游戏。应用设置本机共用的 Yae 遥测禁用标记。取消仅停止等待。输出通常不含 UID，必须自行确认归属。
