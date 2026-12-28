# 安装与升级

从 [GitHub Releases](https://github.com/DaKang233/FurinaChronicle/releases/latest) 下载正式版。Windows 使用 x64 安装程序，Android 使用 arm64 APK。

## Windows

1. 在 Windows 10 1809 或更新版本运行下载的 x64 安装程序，按向导选择语言和安装位置。
2. 安装程序首次发现系统尚未信任 Dakang233 Root CA 时，会请求同意安装根证书。请核对发布来源和指纹后决定。拒绝会退出安装。已信任该根证书时会跳过此步骤。证书和校验说明见 [Windows 签名安装包](project/UI6_RELEASE_PACKAGING.md#签名安装包)。
3. 从开始菜单打开 FurinaChronicle。默认档案、备份与恢复点存储在当前用户的「文档\FurinaChronicle」。卸载会保留这些数据。

从旧版升级前，请退出旧程序，包括托盘中的实例。若工具找到旧版档案，首次启动会提供复制旧档案的选项。核对档案后确认，旧目录会保留。登录凭据、AI 会话、应用设置和缓存继续存放在本机应用数据目录。可在旧版中先导出一份 `.fca` 备份。

0.12 开发版的安装包和便携包已包含 `EmbeddedYae` 文件夹。请完整保留其中的采集程序、运行库、许可证和源码。FC 主程序以普通用户身份运行，只有主动发起采集时才请求单独授权。旧版下载的 Yae 无需拷贝。详见[背包和成就](USER_GUIDE.md#背包)。

## Android

1. 在 Android 5.0 或更新版本的 arm64 设备下载 APK。
2. 打开下载的文件，根据系统提示允许当前文件管理器或浏览器安装应用，然后完成安装。
3. 已安装旧包名的版本时，先在旧版的「备份与恢复」导出 `.fca`，再在新版中恢复。确认档案和记录完整后再卸载旧版。新旧包名由 Android 识别为不同应用，登录账号需重新授权，独立的 AI 聊天可从旧版导出 Markdown。

正式版与开发版分别安装。需要迁移档案时，在来源版本导出 `.fca` 并在目标版本恢复。正式包应从 Releases 下载；带 `CI Test` 标识的 Actions 测试 APK 使用不同包名和测试签名，不能用于正式升级。

## 校验下载

正式发布提供 `SHA256SUMS.txt`。在 Windows 可用 PowerShell 的 `Get-FileHash -Algorithm SHA256` 计算文件哈希，再与清单核对。仅核对哈希不能确认发布者身份；维护者可按[正式 Android 附件离线核对](development/CONTINUOUS_INTEGRATION.md#正式-android-附件离线核对)，用事先信任的证书指纹校验签名、包名、ABI 和版本。APK 签名不匹配时停止升级，不要用卸载重装绕过检查。
