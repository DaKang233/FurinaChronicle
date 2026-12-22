# WinUI 发布与默认入口

状态：Accepted（2026-11-13，维护者决策 D1/D5/D6/D12）。

## 默认入口

Windows 的默认产品入口是独立 WinUI 3 宿主 `FurinaChronicle.Windows`：

- 发布形态：`win-x64`、self-contained、**unpackaged**，支持独立解压和按用户安装。两种方式使用同一个 WinUI 宿主。
- 数据目录：默认直接使用与旧 MAUI Windows 宿主相同的生产数据库（就地读写）；首次启动只读校验、强制备份并确认接管；显式 `FURINA_UI1_DIRECTORY` 时进入隔离/测试模式；
- 旧 MAUI Windows 宿主（`FurinaChronicle.App` 的 Windows 目标）**长期保留**，仅用于兼容性、基本功能查看与验证，不进入 CI 产物、没有专门 UI 优化；
- 不改变应用标识 / `PublisherDisplayName` / `ApplicationId` / 打包身份，避免数据路径漂移。

Windows 界面的默认字体是 [Noto Sans SC](https://github.com/google/fonts/tree/a85815a42757630ce188fdad368c2dfc444d4773/ofl/notosanssc)。仓库在 `assets/fonts/NotoSansSC/` 保留 Google Fonts 的可变字重字体和 SIL OFL 1.1 许可证，仅将文件名改为 `NotoSansSC-Variable.ttf`。WinUI 从 `Assets/Fonts/` 加载字体，许可证位于 `Licenses/NotoSansSC-OFL.txt`。安装版与便携版均不注册系统字体。发布脚本校验两个文件与源文件一致。兼容宿主只在 Windows 目标打包该字体，Android 沿用 Open Sans。

同库接管与兼容宿主的决定见 [UI-6 生产切换评审](UI6_PRODUCTION_SWITCH_REVIEW.md)末尾修订。调试时需要隔离档案，请在启动前显式设置 `FURINA_UI1_DIRECTORY`。

## 窗口和系统托盘

主窗口就绪后，单击托盘图标或在图标上按 Enter 可恢复原窗口。右键菜单可以显示或隐藏窗口，也可直接打开抽卡记录、周期挑战、旅行者札记、成就记录和设置。若看不到图标，请先展开任务栏的隐藏图标。

默认关闭窗口会退出程序。「设置」中的「关闭窗口时收起到系统托盘」仅保存在本机，不随档案迁移。收起后会话和当前页面保留，最小化仍使用任务栏。再次启动同一数据目录的程序也会唤醒已有窗口。更新、卸载或切换至旧宿主前，从托盘菜单选择「退出」并等待进程结束。抽卡刷新期间保持关闭保护。

托盘由 WinUI 主进程管理，不增加后台采集任务。「开机自启动」仅在用户主动开启时将当前可执行文件注册到当前用户的 Run 项，卸载只移除指向本版本的条目。隔离验证使用独立模拟设置。「启动时收起到系统托盘」也适用于手动启动，启动异常、警告或需要接管数据时仍显示主窗口。资源管理器重建任务栏后，程序重新注册图标，失败时恢复主窗口。

## 本地发布

```powershell
# 默认输出 artifacts/windows-winui/win-x64 并生成 zip
pwsh -File .\eng\Publish-WinUI.ps1

# 指定输出目录（CI 用法：不生成 zip）
pwsh -File .\eng\Publish-WinUI.ps1 -OutputDirectory .\artifacts\windows-winui\win-x64 -NoArchive
```

脚本会：self-contained 发布 WinUI 宿主 → 复制 `README.md`/`LICENSE.txt`/`THIRD-PARTY-NOTICES.txt`
→ 生成 `BUILD-INFO.txt`（版本/提交/运行时/隔离说明）与 `SHA256SUMS.txt` → 可选压缩为 zip。
版本号来自 `Version.props`，发布构建必须使用可靠版本（`FurinaRequireReliableVersion=true`）。

Windows CI 的 `FurinaChronicle-windows-win-x64-<commit>` 同时包含主程序 `FurinaChronicle.Windows.exe` 和第三方导入入口 `FurinaChronicle.Importer.exe`。两个入口使用同一份 WinUI 宿主。旧 MAUI 宿主仅保留源码供本地兼容性构建。

## 签名安装包

从可信的发布渠道取得安装程序。首次使用前，通过独立渠道核对安装程序的 SHA-256 和根证书指纹。未信任此私有根的 Windows 可能在启动安装程序前显示未知发布者。安装包内附的证书本身不能证明下载来源。

| 项目 | 行为 |
|---|---|
| 证书链 | `Dakang233 Root CA` → `Dakang233 Code Signing Issuing CA 01` → `Dakang233`（FurinaChronicle Windows） |
| 根证书 SHA-256 | `94135C0CF2716E9F7371C9CAFCF9DE242E1267B293E25F58AB6C28F8787A900D` |
| 已有根证书 | 识别当前用户信任库及继承的计算机根证书，跳过授权提示，保留原有信任设置。 |
| 缺少根证书 | 在安装程序文件前显示指纹和影响范围。用户同意后才写入当前用户的受信任根证书库。新记录的本地用途限定为代码签名，其他由该根签发的代码签名也会受到信任。 |
| 取消或失败 | 拒绝、缺少根证书时使用静默安装、系统拒绝导入、证书指纹或 Windows 签名验证失败时均退出安装。 |
| 安装与卸载 | 默认装到 `%LOCALAPPDATA%\Programs\FurinaChronicle\<四段版本号>`，添加开始菜单快捷方式和当前用户的卸载入口。卸载保留档案、备份、额外文件和共享证书信任。 |

发布者在受信任的 Windows 构建机上使用 PowerShell 7.3+ 和 NSIS 3.13。先用 `Publish-WinUI.ps1 -NoArchive` 发布，再执行以下命令。输出目录须为新目录。

```powershell
./eng/New-WinUIInstaller.ps1 -PublishDirectory ./artifacts/windows-winui/win-x64 `
    -ReleaseDirectory ./artifacts/windows-signed `
    -PublicCertificates $publicDirectory -Signer $signCommand -MakeNsis $makeNsis
```

`$publicDirectory` 需要包含 `Dakang233-Root-CA.cer`、`Dakang233-Code-Signing-Issuing-CA-01.cer` 和 `Dakang233-FurinaChronicle-Windows.cer`。外部签名命令接受一个 PE 文件路径（包括 NSIS 生成的临时卸载程序），用 Windows 终端证书原地签名，嵌入中间证书，验证成功后返回 0。私钥由本机签名服务或命令管理，不能放进发布目录或仓库。

脚本先在内存证书库测试指纹匹配、授权前无写入、重复检测和代码签名用途。签名主程序和五个项目 DLL 后，将已签名主程序复制到导入入口，再签名卸载与安装程序。签名版 ZIP 和安装包使用同一份程序文件，生成内外两层 `SHA256SUMS.txt`。该签名步骤独立于默认 CI。

## 安装与升级

安装版按版本并存。同一版本重新安装前先卸载该版本，选择新的空目录。Windows 的应用标识和数据目录保持不变。

解压版使用以下流程。

1. 退出两个入口，将 ZIP 解压到独立版本目录，升级前保留数据库一致备份。
2. 运行 `FurinaChronicle.Windows.exe`。数据目录独立于程序目录，已知的主库升级由初始化流程执行。
3. 保留旧版本目录。只有支持当前数据库版本的宿主才能继续打开该库。替换程序文件不会降级数据库。

## 首次启动与生产数据（同一数据库）

WinUI 宿主直接使用与旧 MAUI Windows 宿主**相同的生产数据库文件**（就地读写，不复制到其他目录）：

1. 只读探测生产数据路径与库元数据（不读内容）；显式设置 `FURINA_UI1_DIRECTORY` 时进入隔离/测试模式，不探测生产；
2. 首次使用现有生产库：只读校验（application_id / Schema / `quick_check`）→ **强制备份**到生产数据目录 → 写脱敏接管标记 → 以同一数据库启动；失败不写标记、不修改原库；
3. 无现有生产库时按 MAUI 语义初始化新库（不播种合成数据）；
4. 凭据不迁移：用户在新宿主“登录账号”重新授权；
5. 切换到兼容宿主前，关闭 WinUI 并确认该宿主支持当前 Schema。备份与接管标记保留。
6. **单库单写者**：两套 Windows 宿主在启动时独占同一数据库的 `.initialize.lock`。
   WinUI 保留旧版 MAUI 进程检测。遇到占用时关闭当前宿主，再启动另一宿主。

旧 MAUI Windows 宿主长期保留，用于兼容性、基本功能查看与验证，不提供专门 UI 优化；CI 不再构建 MAUI Windows x64，需要时本地手动构建。

单实例、共享数据库锁和旧进程检测共同保护接管。真实凭据和网络成功路径仍需授权环境实测。

## 验收清单（发布前）

- [ ] `dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj -c Release -m:1` 全通过；
- [ ] `eng/Publish-WinUI.ps1` 发布成功、0 警告 0 错误；
- [ ] 解压到干净目录可启动，窗口标题含版本，隔离数据目录可正常创建；
- [ ] 首次启动接管：无生产库初始化/现有库校验+备份+标记成功/校验失败不改库/幂等/回退/旧宿主占用；
- [ ] 单实例与 `session.lock`：第二实例不双写、陈旧锁可恢复；
- [ ] 迁移前后计数/哈希/`quick_check` 一致，回退演练通过；
- [ ] 日志与诊断不含用户绝对路径、凭据、完整 URL；
- [ ] Android 最终回归仍通过（Emulator）。

## WinUI 日常使用

- “备份与恢复”支持完整逻辑档案与角色／武器、挑战历史的分类数据交换。分类导入先预览，
  由用户确认后原子提交。分类导出支持 Portable JSON 与 Markdown。
- “登录账号”支持米游社扫码、Cookie、短信验证码及 HoYoLAB 账号密码登录。
  凭据保存在当前 Windows 用户的加密存储中，首次使用 WinUI 时重新登录。
- 在线采集默认使用「登录账号」中选择的通行证与角色，在当前档案定位账号副本。可在设置开启每次临时选择。见[采集规则](../architecture/DATA_ACQUISITION.md#windows-通行证与采集目标)。
- Scoped Replace 恢复点仍只提供摘要。国服真实采集及待补证的分支见[官方接口核查](../development/OFFICIAL_API_FIELD_COVERAGE.md)。
