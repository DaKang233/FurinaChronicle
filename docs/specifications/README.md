# 格式规范

此目录保存 Furina Archive、Portable Dataset、JSON Schema 和示例。

## 当前版本与选用

| 应用场景 | 当前输出 | 读取与兼容 |
|---|---|---|
| 跨应用交换抽卡 | UIGF 4.2 | 原神祈愿使用 `hk4e`，颂愿使用 `hk4e_ugc`，见 [ADR 0038](../decisions/0038-genshin-odes.md) |
| 跨应用交换成就 | UIAF 1.1 | 支持 1.0、1.1，来源与手动更正规则见 [ADR 0035](../decisions/0035-achievement-records.md) |
| [抽卡分类迁移](GACHA_PORTABLE_SUPPORT.md) | [Gacha Portable 2.0](GACHA_PORTABLE_V2.md) | [1.x](GACHA_PORTABLE_V1.md) 按祈愿读取。应用保存为 `.zip`，仓库的 [1.0](examples/gacha-portable-1.0.fcgp) 和 [2.0](examples/gacha-portable-2.0.fcgp) 合成示例使用 `.fcgp` 后缀 |
| [角色与武器、挑战分类迁移](ARCHIVE_DOMAIN_HISTORY_SUPPORT.md) | Portable JSON 按字段分别最高 2.1 和 2.4 | 旧观察可保留原字段。分类包和完整备份子数据集的编号各自独立 |
| [完整逻辑备份与恢复](ARCHIVE_V1_PROPOSED.md) | Archive 1.5（`.fca`） | 读取 1.0～1.5。1.1 起覆盖[札记](../decisions/0034-travelers-diary-archive.md)，1.2 起覆盖[成就](../decisions/0036-achievement-archive.md)，1.3 起覆盖颂愿，1.4 起覆盖[九项材料](../decisions/0042-confirmed-bag-capture-and-archive.md)，1.5 起覆盖[全部背包物品](../decisions/0043-full-inventory-snapshots.md)。旧包缺省领域保留目标数据 |

Furina 专用格式目前供应用内部使用。双端早期文件往返验收只覆盖当时的版本。公开发布前仍须按[兼容策略](../principles/COMPATIBILITY_POLICY.md)验证新版文件。近期进展见[开发进度](../project/DEVELOPMENT_STATUS.md)。

## 产品规范与子系统草案

- [Chronicle 产品需求](CHRONICLE_PRODUCT_REQUIREMENTS.md)：已接受的主时间线、角色/武器/挑战时间线、显示模式、手工获取和验收行为。
- [Chronicle Timeline v1](CHRONICLE_TIMELINE_V1.md)：Chronicle 子系统的投影身份、排序和贡献者草案；共享基础以各自规范为准，字段在 8B.6 实施前冻结，更早进入持久化/公开格式的部分提前冻结。
- [角色／武器历史与 Portable](CHARACTER_WEAPON_HISTORY_V1.md)涵盖不可变状态观察、角色详情、手工事实及修订链。
- [挑战观察历史与 Portable](CHALLENGE_HISTORY_V1.md)涵盖深境螺旋、幻想真境剧诗、幽境危战及整期展示判据。
- [Archive v1 保真矩阵](ARCHIVE_V1_FIDELITY_MATRIX.md)从 Schema 7 基线记录至 Schema 17，区分逻辑事实、本机运行状态和可重建缓存。
- [Archive v1 内部实施规范](ARCHIVE_V1_PROPOSED.md)：8C.0／8C.1 的容器、版本、资源限制和状态机契约；当前未发布。
- [Archive RestorePlan v1](ARCHIVE_RESTORE_PLAN_V1.md)：8C.2 的映射、冲突、确认、资源和新鲜度契约。
- [Archive Atomic Merge v1](ARCHIVE_ATOMIC_MERGE_V1.md)：8C.3 的单事务、Receipt、Undo、Tombstone、取消与 Chronicle 失效契约。
- [Archive Scoped Replace v1](ARCHIVE_SCOPED_REPLACE_V1.md)：8C.4 Accepted internal 分层范围、删除、旧 Undo 失效和本机恢复点契约。
- [Archive 产品流程](ARCHIVE_PRODUCT_WORKFLOW_V1.md)与[逻辑备份示例](examples/ARCHIVE_V1_PROPOSED_EXAMPLES.md)。

领域独立的标准、Furina 机器可读载荷和人类可读出口见 [Portable/Export](../architecture/PORTABLE_DATASET.md)。规范化事实不依赖 Chronicle 草案字段，也不以 Contributor 为成立条件。
