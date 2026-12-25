# 待确认事项

当前为 [Phase 11](DEVELOPMENT_STATUS.md)。本页区分需要另行决定的规则、已有决定和验收留项。

## 当前待定规则

- **WinUI 文件往返的签名载体** 按当前计划使用签名安装包。待维护者确认：是否允许独立标识的签名便携 WinUI 构建仅用于新版 `.fca` 正式文件流程验收；安装、卸载、升级与旧库接管仍须另用签名安装包验证。确认前不以便携或未签名构建计入退出验收，也不复用生产安装路径和注册表条目安装验证版。
- **主库恢复点回切** 限定范围替换前已建立本机恢复点。真正切回主库时如何确认、处理回切之后的数据和保障失败安全，仍需单独决策，见 [ADR 0023](../decisions/0023-scoped-archive-replace-and-recovery-point.md)。
- **背包首批范围与交换规则** 依据[来源与范围核对矩阵](../development/INVENTORY_SOURCE_MATRIX.md)和 [ADR 0041（Accepted）](../decisions/0041-inventory-bag-snapshots-and-diff.md)，先评估按官方 Item ID 计数的堆叠材料（`Material`）。已接受 Yae 作为优先背包采集路线，经独立验收后作为相应范围的权威库存事实来源；待确认合法可用版本、账号归属、实际材料持有数、独立输出、观察时间及已读齐子范围。官方养成计算器仅作为补充来源，仍需独立确认实际持有量与需求满足量的区别、归属、时间及范围，需求投影不覆盖 Yae 已核实库存。其他第三方背包来源及交换格式暂缓；去重依据与未知身份处理在首期实现前闭合，第三方键版本映射留待相应交换评审。公开页面或交换字段不证明全量覆盖；不据此写入 `Complete`。Schema 16 / `.fca` 1.4 为依 ADR 0041 预计的版本，未实施；具体迁移与格式契约须单独确认。2026-12-26 本地复核（见矩阵）：Furina 当前 Yae 5.9.3 只产出 UIAF 成就，本地 Yae 源码的 `STORE_DATA` 分支默认未编译且无库存导出目标；胡桃内嵌 Yae 无账号、观察时间、`StoreType`/读齐证据；FufuLauncher 现行只是需求投影，历史注入 Backpack 已移除。故 Yae 的合法版本/输出契约与授权实测仍待确定。
- **已列出物品的双点比较** [ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md)区分范围变化与单项观测值。待维护者确认：在 `Partial` / `Unknown` 或范围不等时，是否允许单列「两次已观测数量之差」（同档案内账号、同物品身份和计数口径，两侧均给出数值，时序可信）并明确它不代表范围净变化，还是只并排显示两侧原值。只有证实两侧相同范围已读齐才可报告范围内的可靠增减；缺席始终不当作零。当前只实现了未持久化的纯规则 `BagSnapshotComparer`：不满足条件时并排保留两侧已见值并给出阻断原因，不计算范围净变化，也未给出单项观测差；待规则确认后再扩展展示或持久化。

新版祈愿正式包采集、未覆盖的真实响应分支和新格式跨设备往返属于[待验证工作](PHASE_12_PLAN.md#011x-收尾)。既有身份、覆盖范围与旧包保护规则继续有效。

## 当前确认项与实施边界

维护者已确认核心产品定位及四项原则：领域自治、数据优先、开放导出、Chronicle 派生，见 [ADR 0011](../decisions/0011-domain-first-product-scope.md)。无需重开 Q01～Q06，也不把整个 Chronicle 或未来领域 Schema 作为共享基础的前置条件。

8B.0 只处理影响已存数据无损解释、跨端实体身份、公开格式兼容或不可逆数据安全的最小共享契约。已接受语义下、不落库且不发布格式的 Core 类型和纯规则可以推进；文档更新不代表数据库迁移、Schema 或全部契约已经验证完成。

[身份模型](../architecture/IDENTITY_MODEL.md) 已由维护者接受。档案内副本、共享身份、自然身份组成和导入重映射规则不再开放。规范 `GameBiz`/Server 编码、固定命名空间 UUID v5、旧占位账号 `Unresolved` 迁移以及共享枚举与时间精度已于 2026-10-05 确认。覆盖范围和置信度的使用以 2026-12-17 修订的 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 为准。

当前主库为 [Schema 15](../architecture/OVERVIEW.md#当前实现与目标模型)，不提供数据库降级。只有实施未来版本保护之后的客户端才有遇到更高 Schema 拒绝写入的保证。不得为了回开旧版而删除新表或重建数据库。发布升级前必须制作 SQLite 一致备份，不能在 WAL 活动时只复制主文件。

8B.4 的刷新抑制、UIGF 补空／冲突、新父实体导入 Undo 边界、人工纠正来源、
父实体删除范围、Unresolved purge 以及重引入 Undo 已由维护者确认，并记录在
[ADR 0014](../decisions/0014-phase-8b4-gacha-production-semantics.md)。这些项目不再是
本阶段开放问题；实现不得静默扩大为全局封禁、通用覆盖导入或父实体通用 Undo。

## 8B.0 保留的最小共享门槛

- GameRoleIdentity 与档案内副本关系、自然身份和导入重映射，副本互不联动；
- 可修改事实的稳定身份原则：内容修改不变成新实体，内容判重不代替身份；
- 基础时间、来源、覆盖范围与推断依据，未知信息不伪造。
- AddOnly/Upsert/Revision、撤销和删除的基本语义及事务安全；
- Portable 版本、兼容和引用原则，标准优先，不依赖 SQLite 或 Chronicle；
- 未知/未来数据库版本或 application ID 不匹配时保留原库、停止写入；仅新空库初始化。

具体退出条件和门槛由 [Phase 8B 实施计划](PHASE_8B_PLAN.md) 定义。未知版本保护是新增 Schema 前的硬要求，不能由阶段末验收替代。

## 已有契约与后续适用范围

| 项目 | 首次实施阶段 | 已有决定或后续扩展 |
|---|---|---|
| 首个领域 Dataset | 8B.2 / 发布门槛 | ADR 0012、Codec、Schema、示例、兼容测试、真实数据库 A→B→再导出 fixture、Windows/Android Release 编译及维护者双端真实文件流程均已完成；格式仍未公开发布 |
| Revision/OperationHistory | 8B.3，持久化前 | 已由 ADR 0013 与 Phase 8B.3 实施契约闭合；后续只在引入外部附件或 Revision 清理策略时新增决策 |
| 手工角色/武器获取 | 8B.5，保存/Portable 前 | ADR 0016 已接受：稳定 AcquisitionId、相似仅提示、Week 使用周一 UTC+8 `[start,end)`、迁移来源修订而不迁移本机 Undo |
| 挑战观察 | 8B.5，首批模式保存/导出前 | ADR 0017 已接受：稳定观察引用、相邻内容判重、可信顺序保留 A→B→A、迟到不倒退当前视图 |
| 挑战完成 | 8B.6 | ADR 0019 已接受：首版生产仅深境螺旋，版本化目标末关为正面证据，完成与满星分离，缺证据保持 Unknown |
| 获取序号和五星间隔 | 8B.6 | ADR 0018 已接受：必须标明 Known／Unknown／Ambiguous 与适用范围；无覆盖证明不宣称真实首次、满命或 ExactPity |
| Chronicle 子系统 | 8B.6 | ADR 0018 已接受：本地稳定 EntryId、Undated、有界 generation、严格游标绑定，以及纠正／Undo／删除后的显式失效 |
| 完整 Archive | 8C | ADR 0021／0022／0023 已接受。双端文件和中断恢复功能验收已关闭，Archive v1 保持 internal / unpublished。资源测量留项见 [8C.7 退出评审](PHASE_8C_EXIT_REVIEW.md)。主库恢复点回切需独立决策 |
| 成就与札记 | Phase 11 及提前实施的经济数据 | [ADR 0033～0036](../decisions/README.md) 已明确收入、成就和逻辑备份。[ADR 0040](../decisions/0040-chronicle-game-milestones.md) 已明确按版本化清单展示魔神任务完成成就，缺失时间归入未注明时间 |
| 祈愿与颂愿 | Phase 11 | [ADR 0038](../decisions/0038-genshin-odes.md) 确定系统隔离、首段计数、分类包 2.0 和全备份 1.3 的兼容策略 |

三类周期挑战均已接入。整期展示与双期提交按 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 和[挑战历史规范](../specifications/CHALLENGE_HISTORY_V1.md)执行。挑战观察进入领域时间线与生成主时间线完成节点各有独立条件。

## Phase 8C.0 已确认决定

维护者于 2026-10-23 接受 ADR 0021 的以下决定。身份、名称、Revision 基本语义、LocalOnlyTombstone 本地范围和 Chronicle 派生属性继续沿用既有 Accepted 决定，不重新开放。

1. 逻辑 Archive 只迁移事实、来源、历史观察、已保留事实 Revision、空父对象和白名单设置，排除源 Undo／ChangeSet／Receipt／Tombstone／Chronicle。
2. Gacha 继续由 UIGF 4.2 承载可标准化当前事实，并以 Archive-native history 无损承载 Unresolved 归属、不完整事实和 Revision。
3. 目标活动 Tombstone 同时阻止当前事实和会泄露已 purge 内容的 Revision/history，直到用户进行绑定 marker/version 的显式重引入。
4. Archive Merge 采用整体保守撤销资格：任一父实体创建、来源历史导入、设置变更或不可撤销子项都会使整个操作不承诺可撤销。
5. 可移植设置首版只包含 `RequireUniqueArchiveNames` 和每档案 `UndoLimit`，默认保留目标值，并允许用户在 Preview 中选择来源值。
6. Replace 只作用于用户明确选择的范围，不进入普通 Undo，并要求提交前建立受生命周期约束的内部一致恢复点。
7. `checksums.sha256` 是条目哈希唯一真相；未知可选 Dataset 只能在明确接受部分恢复后跳过，且不得报告为完整成功。

正反例见 [ADR 0021](../decisions/0021-logical-archive-v1-fidelity.md) 和 [Archive v1 示例](../specifications/examples/ARCHIVE_V1_PROPOSED_EXAMPLES.md)。8C.1 可以按已接受契约固化导出格式的内部首版实现；格式仍未公开发布。

## 已确认事项

Q01～Q06 已由维护者确认：

- Q01：GameRoleIdentityId 尽量保持全局稳定。
- Q02：撤销次数按档案计数。
- Q03：档案名称使用包含首尾空白在内的精确匹配；模糊匹配只用于导入前提示。
- Q04：不提供“隐私删除”概念；提供只影响本地可管理数据的不可逆删除。
- Q05：取消无限撤销，单档案上限 1000 次，并允许完全关闭撤销功能。
- Q06：接受 ADR 0009 的 Chronicle 派生投影方案，并采用先共享基础、再提前角色/武器和挑战窄纵切的方向。

这些决定继续有效。本轮只按 ADR 0011 调整工作包作用域及先后：领域先独立成立，Chronicle 后消费，不改变 ADR 0009、0010 的产品行为。

## 后期事项

以下内容不阻塞 Phase 8B，在对应可选功能开始前另行决定：

- 完整 Sync/ChangeJournal、设备游标、分布式冲突和云同步威胁模型、密钥恢复；
- 社区统计具体上传粒度和撤回规则；
- 公共元数据更新清单是否必须签名，以及不同来源的逐字段合并规则；
- 不可逆删除 Tombstone 的长期压缩策略；
- Android 游玩时长采集是否值得请求额外系统权限。
