# FurinaChronicle

FurinaChronicle 是适用于 Windows 和 Android 的原神个人历史档案应用。它在本机保存游戏记录，便于回看、分析和迁移。

## 功能

- 记录祈愿和颂愿，查看抽卡明细、保底间隔、统计和日历。
- 回看角色与装备、深境螺旋、幻想真境剧诗和幽境危战，并在游戏历程中查看关键节点。
- 管理成就和旅行者札记，查看原石、摩拉收入明细与日历。
- 从 0.12 开发版起，Windows 内置 Yae 采集成就和背包。两端可按分类查看物品及装备详情，多选快照比较数量、等级和词条，并导出 Markdown。
- 支持 UIGF、UIAF 和 `.fca` 档案备份与恢复。Windows 支持从胡桃、Starward 和 FufuLauncher 导入记录。
- 提供简体中文和英语界面，以及可选的本地会话管理和 AI 档案分析。

## 安装

从 [GitHub Releases](https://github.com/DaKang233/FurinaChronicle/releases/latest) 下载对应平台的安装包。

- **Windows x64** 运行以 `-Setup.exe` 结尾的安装包。默认档案存储在「文档\FurinaChronicle」，卸载应用会保留档案。
- **Android arm64** 打开 `.apk` 安装。使用过旧包名的版本时，先在旧版中导出 `.fca`，再在新版中恢复。

详见[安装与升级](docs/INSTALLATION.md)和[使用指南](docs/USER_GUIDE.md)。

## 协议与贡献者

FC 主程序采用 [MIT 协议](LICENSE.txt)。随 Windows 版提供的独立提权采集组件遵循 GPL-3.0，详见[第三方声明](THIRD-PARTY-NOTICES.txt)。

[贡献者名单](https://github.com/DaKang233/FurinaChronicle/graphs/contributors) · [开发与贡献](docs/development/GETTING_STARTED.md)
