# WinUI 发布与默认入口

状态：Accepted（2026-11-13，维护者决策 D1/D5/D6/D12）。

## 默认入口

Windows 的默认产品入口是独立 WinUI 3 宿主 `FurinaChronicle.Windows`：

- 发布形态：`win-x64`、self-contained、**unpackaged**，支持独立解压和按用户安装。两种方式使用同一个 WinUI 宿主。
- 数据目录：默认为 Windows「文档」下的 `FurinaChronicle`。旧档案经确认、只读校验和备份后复制到新目录。显式 `FURINA_UI1_DIRECTORY` 时进入隔离测试模式。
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

脚本先在内存证书库测试指纹匹配、授权前无写入、重复检测和代码签名用途。签名主程序、项目 DLL 和 `EmbeddedYae/FurinaChronicle.Yae.exe` 后，将已签名主程序复制到导入入口，再签名卸载与安装程序。仅采集助手要求提升权限。签名版 ZIP 和安装包使用同一份程序文件，生成内外两层 `SHA256SUMS.txt`。该签名步骤独立于默认 CI。

发布与安装包脚本使用 Windows SDK 的 `mt.exe` 提取成品清单。[权限检查脚本](../../eng/windows/Test-WindowsExecutionLevels.ps1)要求主程序、导入工具和安装程序均为 `asInvoker`，只有背包与成就采集助手为 `requireAdministrator`，并检查所有程序均未启用 `uiAccess`。可对解压后的签名目录再次运行 `./eng/windows/Test-WindowsExecutionLevels.ps1 -Directory $payload -Installer $installer`。

检查 `EmbeddedYae` 四项内容齐全，包含助手、`YaeAchievementLib.dll`、`LICENSE` 和 `Yae-source.zip`。运行时不下载采集程序。卸载前先检查主程序、导入工具及采集助手是否仍在使用，卸载后确认文档目录内档案保留。

## 安装与升级

安装版按版本并存。同一版本重新安装前先卸载该版本，选择新的空目录。档案数据和备份独立于程序目录，卸载会保留这些文件。

解压版使用以下流程。

1. 退出两个入口，将 ZIP 解压到独立版本目录，升级前保留数据库一致备份。
2. 运行 `FurinaChronicle.Windows.exe`。数据目录独立于程序目录，已知的主库升级由初始化流程执行。
3. 保留旧版本目录。只有支持当前数据库版本的宿主才能继续打开该库。替换程序文件不会降级数据库。

## 首次启动与生产数据

- 档案数据库位于 Windows「文档」下的 `FurinaChronicle\Data\furinachronicle.db3`。恢复点位于 `Data\archive-recovery`，备份位于 `Backups`。Windows 重定向了「文档」时，数据使用重定向后的路径。
- 从旧版升级时，先退出旧程序，在数据设置页选择「复制并使用旧档案」。应用先校验旧库并通过 SQLite 创建一致性备份，再验证副本、复制恢复点和备份，最后安装数据库。旧数据库保留。目标库已存在时，应用以目标库为准。
- 已有 WinUI 登录、设置、AI 会话与缓存留在当前用户的 LocalAppData 配置目录。旧 MAUI 登录需要在 WinUI 重新授权。
- 运行期间持有数据目录的会话锁。默认配置还会持有旧库的初始化锁。兼容宿主和较旧的安装版本仍使用其旧路径，不会看到复制后写入新库的记录。
- 显式设置 `FURINA_UI6_PRODUCTION_DIRECTORY` 时使用该目录。显式设置 `FURINA_UI1_DIRECTORY` 时只使用隔离测试目录。两种显式路径均不自动复制默认旧库。

## 验收清单（发布前）

- [ ] `dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj -c Release -m:1` 全通过；
- [ ] `eng/Publish-WinUI.ps1` 发布成功、0 警告 0 错误；
- [ ] 解压到干净目录可启动，窗口标题含版本，隔离数据目录可正常创建；
- [ ] 首次启动接管：无生产库初始化/现有库校验+备份+标记成功/校验失败不改库/幂等/回退/旧宿主占用；
- [ ] 单实例与 `session.lock`：第二实例不双写、陈旧锁可恢复；
- [ ] 迁移前后计数/哈希/`quick_check` 一致，回退演练通过；
- [ ] 日志与诊断不含用户绝对路径、凭据、完整 URL；
- [ ] Android 最终回归仍通过（Emulator）。

### Phase 12：档案保护补测

只在获准的可丢弃 Windows 环境中用签名安装包执行。旧库、备份、恢复点和本机设置均用合成数据；
保留一份不参与试验的原始副本。不要使用真实用户配置、UI1 预种数据或显式目录覆盖，因为后两者不走默认旧库接管。

1. **旧库占用与取消。** 先让兼容旧宿主持有合成库的初始化锁，启动 WinUI，确认不能接管或初始化空库，目标主库和接管标记未生成。退出旧宿主（包括托盘）后重新检查。先取消一次接管确认，核对源库哈希不变，目标仍未初始化。
2. **复制故障与重试。** 在目标 `Data\archive-recovery` 放入一个与源恢复点同名、内容不同的合成文件。确认接管后应报告失败，不覆盖冲突文件或源库，也不安装主库、不写成功标记。目标可能已保留一致性备份或较早复制的文件；这不代表已接管。只移除测试冲突后重开重试，核对复制的恢复点、旧备份、新的一致性备份及接管标记。冷开核对原档案和本机选择仍在；用副本重新打开备份和恢复点，不回切主库。
3. **覆盖升级与卸载重装。** 分别记录安装包的签名、版本和哈希。在另一隔离环境从仍受支持的 WinUI 签名旧版覆盖升级，核对既有「文档」库仍优先于保留的旧 AppData 库。正常退出后记录主库、备份和恢复点的哈希，卸载后核对文件保留，再用同版重装冷开，验证读取原档案而非初始化或重复接管。
4. **永久删除。** 在两个档案放入同 UID 的独立副本，先取消确认，冷开应保留两边；再确认仅删除目标，观察进度和操作锁（其他变更入口在删除中不可用）、最终状态和旁支副本。受控故障后另行冷开核对原事实；无法触发或观察的故障记为未验证。确认前取消不等同于终止已开始的不可逆删除事务，宿主操作锁等待时的取消也不代表客户端提供进行中取消按钮。

每项分别记录宿主、签名安装和实际界面证据。合成 SQLite 上的锁、故障及重开测试不替代目标环境验收。

## WinUI 日常使用

- “备份与恢复”支持完整逻辑档案与角色／武器、挑战历史的分类数据交换。分类导入先预览，
  由用户确认后原子提交。分类导出支持 Portable JSON 与 Markdown。
- “登录账号”支持米游社扫码、Cookie、短信验证码及 HoYoLAB 账号密码登录。
  凭据保存在当前 Windows 用户的加密存储中，首次使用 WinUI 时重新登录。
- 在线采集默认使用「登录账号」中选择的通行证与角色，在当前档案定位账号副本。可在设置开启每次临时选择。见[采集规则](../architecture/DATA_ACQUISITION.md#windows-通行证与采集目标)。
- Scoped Replace 恢复点仍只提供摘要。国服真实采集及待补证的分支见[官方接口核查](../development/OFFICIAL_API_FIELD_COVERAGE.md)。
