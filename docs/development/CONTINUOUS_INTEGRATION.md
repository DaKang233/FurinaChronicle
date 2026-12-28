# 持续集成与发布构建

状态：Accepted

## 工作流

`.github/workflows/build-and-test.yml` 在以下情况下运行：

- 向仓库推送提交；
- 创建或更新拉取请求；
- 在 GitHub Actions 页面手动运行。

工作流首先在 Linux 执行 `FurinaChronicle.Tests` 的 Release 测试。测试通过后，分别在 Windows 托管运行器上生成：

- **Windows 宿主**：独立 WinUI 3 `FurinaChronicle.Windows` 的 `win-x64`、自包含且不打包的 Release 应用，由 `eng/Publish-WinUI.ps1` 统一发布；
- `net10.0-android`、内嵌程序集的 Android Release APK。

旧 MAUI Windows 宿主保留在源码中，仅用于兼容性、基本功能查看与验证，不进入 CI 产物，也没有专门的 UI 设计优化；需要时可在本地手动构建。WinUI 正式版默认使用 Windows「文档」目录；旧档案经确认、只读校验和备份后复制到新目录，旧库保留。详见[首次启动与生产数据](../project/UI6_RELEASE_PACKAGING.md#首次启动与生产数据)。独立 Android UI-1 验收包的本地命令见 [UI-1 DSH 验收指南](UI1_DSH_ACCEPTANCE_GUIDE.md)，普通 Android CI 包仍走现有应用入口。

仓库根目录的 `global.json` 将 SDK 限定在 .NET 10，并允许使用当前 .NET 10 的最新功能带和补丁版本，避免托管运行器预装更高主版本 SDK 后错误选择其他 SDK 或 MAUI 工作负载。

Windows 作业另外安装 .NET 11.0.101，用于[随包助手](../../eng/windows/EmbeddedYae/README.md)的独立 Native AOT 构建。上游源码归档和库均校验固定摘要。Windows 发布时还会从实际 EXE 读取权限清单，检查只有随附助手要求管理员权限。主程序、共享测试和 Android 仍按根目录 `global.json` 选择 .NET 10。

所有 job 均以 `fetch-depth: 0` 检出完整 Git 历史，使 Windows 与 Android 从同一 `HEAD` commit count 得到相同 Build。发布命令设置 `FurinaRequireReliableVersion=true`；如果 checkout 意外变为 shallow、Git 不可用且发布流程没有显式提供可靠 Build，工作流必须失败。Android 不再使用 `github.run_number` 维护第二套 versionCode。完整规则见[版本策略](VERSIONING.md)。

测试结果保留 14 天，Windows 与 Android 构建产物保留 30 天。构建通过只证明自动化测试和编译发布成功，不代替 Windows、Android 真机运行验收。

Phase 8C 的本地 Windows 进程和 Android 真机证据由独立验收工具保存。Android 探针使用专用包名，按本地 [8C 验收工具说明](../../eng/phase8c/README.md) 构建和运行。CI 应用发布物不包含该探针。实际运行、指纹及当前 CI 状态见 [Phase 8C 退出评审](../project/PHASE_8C_EXIT_REVIEW.md)。

本地生成适用于物理设备的 APK 时，必须显式选择设备 ABI、清理对应 RID 的中间产物、覆盖安装并检查真实启动。完整命令、保留数据约束和已知 MAUI RID 资源陈旧故障见 [Android 真机构建与部署](ANDROID_PHYSICAL_DEVICE_DEPLOYMENT.md)。GitHub Actions 的干净工作区发布与本地长期复用工作区的定向清理是两种不同场景。

## Android 构建渠道与签名

| 渠道 | 触发条件 | Android 包名与标签 | 签名 |
|---|---|---|---|
| `test` | 未选择下面的渠道（含普通分支、PR，以及未勾选选项的手动运行） | `com.dakang233.furinachronicle.ci`，`FurinaChronicle CI Test` | 单次构建的 SDK 开发签名；不传入发布签名材料 |
| `development` | 上游仓库默认分支推送，或在该分支手动勾选 `publish_android_dev` | `com.dakang233.furinachronicle.dev`，`FurinaChronicle Dev` | 持久的独立开发版签名，仅 ARM64 |
| `production` | 上游仓库推送 `v` 开头的标签，或手动勾选 `build_android_production` | `com.dakang233.furinachronicle.app`，`FurinaChronicle` | 生产证书，须核对预先配置的指纹，仅 ARM64 |

两个手动选项不能同时使用；指定渠道但不满足上游仓库／默认分支限制时，工作流报错。生产渠道只生成 CI artifact，不上传正式 Releases 附件。`FurinaChronicle-Android-CI-Test.apk` 只作测试：不能覆盖正式或公开开发版，测试构建之间也不承诺可以覆盖。不要用测试包验收生产升级、真实账号或档案迁移。

本地可用 `./eng/android/Publish-Android.ps1 -Channel test -OutputDirectory ./artifacts/android-ci` 构建测试包，可另加 `-Arm64`。先配置 `ANDROID_SDK_ROOT` 和 `JAVA_HOME`，不要传入生产或开发版签名环境变量。Windows 若因 Android 资源中间文件路径过长而失败，将 `RUNNER_TEMP` 指向本机现有的短路径后重试。

生产渠道使用以下仓库 Actions secrets：

- `ANDROID_KEYSTORE_BASE64`：密钥库文件的 Base64 内容；
- `ANDROID_KEY_ALIAS`：密钥别名；
- `ANDROID_KEY_PASSWORD`：密钥密码；
- `ANDROID_STORE_PASSWORD`：密钥库密码。

四项必须同时配置。另在 Actions **Variables** 中配置 `ANDROID_PRODUCTION_SIGNER_SHA256`，取自维护者独立确认的生产签名证书（64 位十六进制，不是 APK 文件哈希，也不从待验附件的构建信息复制）。构建脚本通过环境变量向签名工具提供密码。任一签名输入或生产指纹缺失、生产签名不符时，构建失败，不会以测试包代替。部署此变更前需由维护者配置指纹。

公开开发版要求同时配置 `ANDROID_DEV_KEYSTORE_BASE64`、`ANDROID_DEV_KEY_ALIAS`、`ANDROID_DEV_KEY_PASSWORD` 和 `ANDROID_DEV_STORE_PASSWORD`。密钥库及密码保存在私有存储中。Base64 密钥库可通过标准输入配置仓库 secret。

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes($developmentKeyStorePath)) |
    gh secret set ANDROID_DEV_KEYSTORE_BASE64 --repo DaKang233/FurinaChronicle
```

## 发布物

每次成功运行会生成两个应用 artifact：

- `FurinaChronicle-windows-win-x64-<commit>`：Windows 宿主（独立 WinUI 3，unpackaged、自包含）；已移除 MAUI Windows x64 编译；
- `FurinaChronicle-android-<channel>-<commit>`。

Windows 宿主的本地等价发布命令见 [WinUI 发布与默认入口](../project/UI6_RELEASE_PACKAGING.md)；发布脚本会生成 `BUILD-INFO.txt` 与 `SHA256SUMS.txt`。Android artifact 包含 `BUILD-INFO.json` 和 `SHA256SUMS.txt`，构建信息从实际 APK 读取包名、标签、版本、最低系统 API、ABI 和签名指纹。发布脚本将版本与仓库统一版本配置比对，并使用新中间目录构建，拒绝复用非空输出目录。两个 artifact 均附带仓库的 `README.md`、`LICENSE.txt` 与 `THIRD-PARTY-NOTICES.txt`。

### 正式 Android 附件离线核对

在获准的签名发布流程中，先检查将要上传的最终 APK 和清单；上传后再对从公开发布页重新下载的附件独立核对。使用 Android SDK Build Tools 36.0.0 和 Java；无需安装 APK、提供签名私钥或启动应用。预期版本来自发布提交，预期签名指纹来自独立可信记录（不要从同一下载包的 `BUILD-INFO.json` 推回信任）。示例中的版本和路径须按实际发布替换，指纹变量由操作者提前设置：

```powershell
./eng/android/Test-AndroidReleaseApk.ps1 `
    -ApkPath './release/FurinaChronicle-android.apk' `
    -ChecksumPath './release/SHA256SUMS.txt' `
    -ExpectedVersionName '0.11.2' -ExpectedVersionCode 490 `
    -ExpectedSignerSha256 $trustedProductionSignerSha256
```

记录实际签名证书 SHA-256、包名、应用／启动器标签、ABI、版本名／代码和 APK SHA-256。清单必须对当前 APK 文件名给出唯一匹配条目；可包含 Windows 附件等其它条目。拒绝时停止发布或安装。字节完整性和 APK 身份验证不能证明覆盖安装、保留档案或真机启动。

## Android 公开开发版

默认分支推送时，CI 构建包名为 `com.dakang233.furinachronicle.dev` 的 ARM64 Release APK。也可在默认分支手动运行同一工作流并勾选 `publish_android_dev`。开发版可以与包名为 `com.dakang233.furinachronicle.app` 的正式版并存。跨包转移档案使用备份与恢复。相同包名与签名的后续开发版可覆盖安装。

单元测试、Windows 构建和 Android 构建均通过后，发布任务将 APK、`SHA256SUMS.txt` 和 `BUILD-INFO.json` 上传到固定的 GitHub 预发行页。构建信息记录源码提交、包名、版本名、版本代码、ABI、最低系统 API 和签名指纹。更新前会核对默认分支提交、包名、签名和版本，保留固定下载地址。上传和发行说明更新成功后，工作流移动自己管理的 `android-dev` 标签。实际构建提交以发行说明和 `BUILD-INFO.json` 为准。

其他分支和拉取请求继续提供测试 artifact。下载入口见 [Android 开发版发布页](https://github.com/DaKang233/FurinaChronicle/releases/tag/android-dev)。
