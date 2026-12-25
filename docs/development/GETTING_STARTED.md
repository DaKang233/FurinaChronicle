# 开发与贡献

从仓库根目录打开 `FurinaChronicle.slnx`。应用、共享组件和测试位于 `src/`，工程脚本位于 `eng/`。构建需要 Git 和 .NET 10 SDK，Android 还需要 .NET MAUI workload、Android SDK 和 JDK。

修改代码前阅读[项目宪章](../project/PROJECT_CHARTER.md)、[数据原则](../principles/DATA_PRINCIPLES.md)和[仓库指南](../../AGENTS.md)。按职责拆分提交，通过 GitHub Pull Request 提出更改。

## 测试与构建

```powershell
dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj -c Release

pwsh -File ./eng/Publish-WinUI.ps1
./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe

dotnet build src/FurinaChronicle.App/FurinaChronicle.App.csproj -f net10.0-android -c Debug `
  -p:EmbedAssembliesIntoApk=true
```

Android SDK 位于非默认目录时，可追加 `-p:AndroidSdkDirectory="实际路径"`。Windows 验证可在进程启动前设置 `FURINA_UI1_DIRECTORY` 使用隔离数据。

详细规范见[测试要求](TESTING.md)、[持续集成](CONTINUOUS_INTEGRATION.md)、[Android 构建与签名](ANDROID_PHYSICAL_DEVICE_DEPLOYMENT.md)和[Windows 安装包构建](../project/UI6_RELEASE_PACKAGING.md)。
