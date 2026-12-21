# 8B.5 领域历史支持矩阵

状态：Implemented；device round-trip verified；Portable internal / unpublished

下表记录 8B.5／8B.7 阶段的验收基线。后续三模式与半场字段见 [挑战历史规范](CHALLENGE_HISTORY_V1.md)。含深渊半场详情或官方统计的 Archive 使用必需的挑战子数据集 `1.1`；含剧诗统计、角色来源或塔罗详情时使用必需的 `1.2`，含危战／命座详情时为必需的 `1.3`，含剧诗结构化卡牌／祝福时为必需的 `1.4`，含免打、结算、元素、剧诗详情计数、辉彩祝福扩展或独立关卡名时为必需的 `1.5`。不支持对应必需版本的旧客户端在应用前拒绝该包。

| 能力 | 角色／武器 | 挑战 |
|---|---|---|
| 生产领域 | 角色状态、武器状态、手工获取 | 深境螺旋观察 |
| 输入 | 有界内部 collector fixture；手工事实用例 | 有界内部 collector fixture |
| 在线 Provider | Not implemented | Not implemented |
| SQLite | 当前主库 Schema 12；领域事实仍为 `ArchiveDomainFacts` / `ArchiveDomainRevisions` | 同左 |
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

未实施：角色／武器和挑战的完整产品 UI、米游社／HoYoLAB 在线采集、幻想真境剧诗、幽境危战、真实成就目录、Sync / ChangeJournal。Chronicle Contributor 与服务级查询已实现，但没有完整产品页面，也不是领域保存／导出前置条件。内部 collector fixture 用于证明 Source→Domain 边界，不是对外交换格式；用户交换应使用 Portable。8B.7 的入口是显式构建开关控制的隔离验收页，不是正式产品 UI；实际互通通过也不自动改变 Portable 的 `internal / unpublished` 状态。

### 本地删除后的导入

分类 Portable Apply 会拒绝与目标活动 Tombstone 冲突的事实。分类格式没有确认重引入入口。需要恢复时，可选择包含这些事实的完整逻辑 Archive，通过正式预览逐项确认 Tombstone key 和 version。分类包本身无法解除本地删除抑制。
