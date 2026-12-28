# 角色、武器和挑战的领域历史支持矩阵

当前为内部格式，尚未公开发布。版本按包内全部观察所需字段确定，旧包不补造详情。

| 当前能力 | 角色与武器 | 周期挑战 |
|---|---|---|
| 输入与查询 | 米游社详情、HoYoLAB 概况、装备汇总、手工获取及历史比较 | 三种模式均有正式采集和历史页，Windows 另支持[第三方导入](../decisions/0037-windows-third-party-import.md) |
| 持久化 | 主库 Schema 17，事实与修订使用 `ArchiveDomainFacts` 和 `ArchiveDomainRevisions` | 同左。保留历史观察，只用合格快照展示和分析 |
| 分类导出 | [基础观察 1.0、详情 2.0、强化信息 2.1](CHARACTER_WEAPON_HISTORY_V1.md) | [基础观察 1.1、扩展详情 2.0～2.5](CHALLENGE_HISTORY_V1.md)，旧 1.0 可读 |
| Archive 子数据集 | 1.0、1.5、1.6 | 1.0～1.6 |
| 证据范围 | [角色详情验收](../development/CHARACTER_DETAILS_ACCEPTANCE.md) | [挑战整期验收](../development/CHALLENGE_SEASON_ACCEPTANCE.md) |

挑战子数据集从 1.1 起承载深渊半场详情或官方统计，1.2 增加剧诗统计、角色来源和塔罗详情，1.3 增加危战和命座详情，1.4 增加剧诗结构化卡牌与祝福，1.5 增加免打、结算、元素、剧诗详情计数、辉彩祝福扩展和独立关卡名，1.6 增加剧诗独立详情进度。不支持对应必需版本的旧客户端在应用前拒绝该包。

## 8B.5／8B.7 历史验收基线

下表保留 2026-10-23 的隔离构建与文件流程结果。新字段和新版本需要单独验收。

| 能力 | 角色／武器 | 挑战 |
|---|---|---|
| 生产领域 | 角色状态、武器状态、手工获取 | 深境螺旋观察 |
| 输入 | 有界内部 collector fixture；手工事实用例 | 有界内部 collector fixture |
| 在线 Provider | Not implemented | Not implemented |
| SQLite | 8B.7 当期主库 Schema 7，使用 `ArchiveDomainFacts` 和 `ArchiveDomainRevisions` | 同左 |
| 查询 | 账号＋种类＋UTC 半开时间范围，最多 500/页 | 账号＋模式／期次＋UTC 半开时间范围，最多 500/页 |
| 历史 | 全部不可变观察；手工事实稳定 ID＋修订链 | 全部观察＋当前最佳证据派生查询 |
| 人类可读 | Markdown，含范围、来源、缺值、字段及派生变化 | Markdown，含周期、来源、层／间、星数和实际／未知时间 |
| Portable | `dataset_kind = 1`，v1.0 | `dataset_kind = 2`，v1.0 |
| Plan / Apply | 只读预览；目标重验；原子父实体／事实／修订／Receipt | 同左，并与 ADR 0017 判重一致 |
| 资源上限 | 10 MiB；100,000 个事实／修订 | 10 MiB；100,000 个观察 |
| 旧格式 | 不适用；没有 v0 | 不适用；没有 v0 |
| future major | 拒绝 | 拒绝 |
| Windows / Android 编译 | 8B.7 隔离验收构建通过；Android 物理设备与 Windows 文件流程已验收 | 同左 |
| Windows↔Android 实际文件往返 | Pass（2026-10-23，maintainer reported）；真实 picker／Preview／Apply／export、重开、NoOp 及拒绝路径已走查 | 同左 |
| Chronicle | Character／Weapon Profile；观察和状态变化默认显式开启才显示 | Challenge Profile；深境螺旋每期最多一个 Main 完成节点 |

当时使用显式构建开关与内部样本验证领域边界。在线采集和产品页面的后续交付分别见 [Phase 9](../project/PHASE_9_EXIT_REVIEW.md) 和 [Phase 10](../project/PHASE_10_EXIT_REVIEW.md)。

## 本地删除后的导入

分类 Portable Apply 会拒绝与目标活动 Tombstone 冲突的事实。分类格式没有确认重引入入口。需要恢复时，可选择包含这些事实的完整逻辑 Archive，通过正式预览逐项确认 Tombstone key 和 version。分类包本身无法解除本地删除抑制。
