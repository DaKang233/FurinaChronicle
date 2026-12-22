# Phase 10 退出评审

状态：Closed
日期：2026-11-12
版本：`0.10.0 / 10.0`

本页记录当期结论。后续的 [WinUI 正式入口](UI6_RELEASE_PACKAGING.md)、[挑战整期验收](../development/CHALLENGE_SEASON_ACCEPTANCE.md)和[当前开发进度](DEVELOPMENT_STATUS.md)分别记录宿主、证据要求及版本变化。

## 范围

本阶段把 Phase 9 采到的角色／武器与三类挑战数据产品化：

| 工作包 | 交付 | 结论 |
|---|---|---|
| 10.1 角色／武器长期观察 | 官方 `character/list` 采集、不可变观察、历史页、最新两次比较、隔离验证、业务刷新 | 通过 |
| 10.2a 挑战模式采集 | `spiralAbyss`／`role_combat`／`hard_challenge` 传输、模式切换、隔离验证 | 通过 |
| 10.2b 挑战模式详情 | 阶段阵容／增益／敌人、难度／奖章、默认最新观察＋历史切换、按通行证自动匹配账号 | 通过 |
| 10.3 版本化元数据 | Snap.Metadata 版本清单＋按需缓存＋离线回退；期次名称／周期；角色／武器名称回退计算器元数据 | 通过 |
| 10.4 Portable 与导出 | 挑战 Portable `1.1` 三模式＋阶段详情；Markdown 同步；Chronicle 完成节点仅螺旋 | 通过 |
| 10.5 收尾 | 全量回归、双端与 VS 构建、文档、版本 | 通过 |

## 验收证据

### 在线采集（健康账号 UID 291245883）

- 角色／武器：`重开读回 2 条`，`角色 63 条 / 武器 36 条`。
- 深境螺旋：`隔离采集已写入 · 后续刷新无变化 · 重开读回 1 条 / 第 124 期 · 34 星`。
- 幻想真境剧诗：`第 31 期 · 8 条`；详情实测显示 8 幕的奖章、完成时间、逐幕阵容等级、增益与敌人。
- 幽境危战：`第 5269013 期 · 3 条`。
- 元数据：角色页在线解析出「琴、丽莎、旅行者、芭芭拉…」等名称，Snap.Metadata 主源与本地缓存生效。

### 自动化

- 全量测试 **752/752** 通过（Release）。
- 新增覆盖：详情载荷往返、Portable 三模式导出／导入、Markdown 阶段内容、Chronicle 非螺旋不产生完成节点、元数据解析／缓存／离线回退／计算器回退。
- `git diff --check` 通过；版权头检查通过。

### 构建

- Windows MAUI Debug（`net10.0-windows10.0.19041.0`）通过。
- Android Release（`net10.0-android`）通过。
- VS 2026 全解决方案 Debug 构建通过。

## 格式与规范

- 新增 [ADR 0024](../decisions/0024-challenge-portable-v1-1.md)：挑战 Portable `1.1`，三模式与阶段详情；旧 `1.0` 可读、无 Migrator。
- [CHALLENGE_HISTORY_V1.md](../specifications/CHALLENGE_HISTORY_V1.md) 与 JSON Schema 同步为 1.1。
- Chronicle 行为不变：完成节点只由螺旋 12-3 规则产生；剧诗／危战仅作为挑战时间线的详细观察。

## 遗留与风险

1. **YSHelper 回退端点未确认**：本机参考中 YSHelper 只有抽卡历史／排行／复刻列表，没有物品元数据接口；当前回退到既有养成计算器元数据。若提供 YSHelper 元数据契约，可作为第二回退接入。
2. **图标 CDN 规则待确认**：接口自带图片地址直接保存；Snap.Metadata 只提供 `UI_*` 图标名，当前临时拼 Enka 镜像。确定官方 URL 构造规则后替换，并移除镜像依赖。
3. **Portable 公开发布边界**：挑战 `1.1` 属内部格式。2026-11-14 使用合成数据完成
   Windows 验证工具 → Android 14 真机隔离验收入口 → Windows 新库的导入与重导出。
   7 条观察覆盖三种挑战模式，包含阶段阵容、增益、敌人、难度与奖章，两次语义比对一致。
   随后在 WinUI 的“备份与恢复”使用 Windows 文件选择器导入 Android 导出文件并重新导出，
   7 条观察语义一致，重复导入全部跳过。
4. **UI 重构并行线**：WinUI3 原生页面由独立 worktree 的会话推进；本阶段已把展示模型下沉到 `src/FurinaChronicle.Presentation/History`，后续复用同一服务层。

## 退出结论

Phase 10 的功能、回归、构建、检查与文档门槛均满足，标记 Closed。上述遗留项不阻塞本阶段关闭，分别进入后续元数据契约确认、发布验证和 UI 重构工作。
