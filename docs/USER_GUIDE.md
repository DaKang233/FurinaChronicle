# 使用指南

## 日常记录

- 抽卡分析可切换原神祈愿和颂愿，查看总览、明细、历史、日历及物品。稀有物品间隔和保底规则见[抽卡统计规则](decisions/0038-genshin-odes.md)。
- 角色页保存角色及已装备武器。挑战页回看深境螺旋、幻想真境剧诗与幽境危战。挑战记录按完整单期保存。
- 旅行者札记提供原石、摩拉的收入日历、逐笔明细、来源分布和整月 Markdown 导出。
- Windows 默认使用「登录账号」中选择的通行证和角色采集。需要逐次选择时，可在设置中开启「采集前始终询问通行证和角色」。详见[数据采集](architecture/DATA_ACQUISITION.md)。
- 备份与恢复使用 `.fca` 迁移档案。抽卡可使用 UIGF，成就可使用 UIAF。详见[格式和兼容说明](specifications/README.md)。

## Windows 第三方导入

在侧栏、开始菜单或发布目录打开「第三方导入」。支持按来源选择以下数据库文件。

| 来源 | 数据库 | 可导入的记录 |
| --- | --- | --- |
| 胡桃 / SnapHutaoRemastered | `Userdata.db` | 祈愿、颂愿、独立成就档案和三类挑战 |
| Starward | `StarwardDatabase.db` | 祈愿、颂愿、三类挑战与旅行者札记 |
| FufuLauncher | `metadata.db`、`achievements.db`、`archives` 下的档案或 `cycle_challenge.db` | 祈愿、成就或三类挑战 |

1. 选择来源数据库并读取。若提示数据库正在变化，请先退出来源程序。
2. 选择目标档案。已有 UID 的记录按同 UID 分配，无 UID 的成就档案需要手动分配账号。
3. 勾选类别，预览重复与冲突，核对后确认导入。冲突处理和保留规则见 [ADR 0037](decisions/0037-windows-third-party-import.md)。

## 成就

在 Windows 侧栏或 Android 数据页进入成就记录。可按系列、状态与关键词筛选，也可手动更正完成状态及进度。完成时间按 UTC+8 填写，留空表示未知。

每条已记录的成就可打开本机更正历史：按时间列出每次手动更正，或明确采用导入值替换手动记录前后的状态、进度、完成时间与来源。更正历史只保存在当前设备，不进入 UIAF、Markdown 或逻辑备份；当前成就记录被备份恢复替换或删除时一并清除。

支持从剪贴板或文件导入 UIAF，导出 UIAF 或 Markdown。Windows 可选用 [YaeAchievement](https://github.com/HolographicHat/Yae/releases) 从游戏内采集，请在导入预览中确认记录归属。详见[成就记录规范](decisions/0035-achievement-records.md)。

## Windows 托盘与游戏路径

在设置中可分别开启登录时自启动、启动时收起到托盘和关闭时收起到托盘。升级后可检查登录启动项是否指向新版本。

在「设置 → 原神程序」可保存多个 `YuanShen.exe` 或 `GenshinImpact.exe` 路径，以供成就采集等操作使用。
