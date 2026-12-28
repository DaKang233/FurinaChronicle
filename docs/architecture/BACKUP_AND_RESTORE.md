# 备份与恢复

状态：Target。当前已实现逻辑备份、合并和范围替换。Archive v1 仍为内部格式，尚未公开发布。

## Archive 结构

```text
manifest.json
datasets/catalog.v1.json
datasets/gacha/<account_ref>/gacha.uigf.json
datasets/gacha/history.v1.ndjson
datasets/domain/<archive_ref>/character-weapon-history.v1.json
datasets/domain/<archive_ref>/challenge-history.v1.json
datasets/travelers-diary.v1.ndjson
datasets/achievements.v1.ndjson
settings/portable.v1.json
checksums.sha256
```

上述路径用于当前 `.fca` 逻辑备份。每个已解析账号有独立的 UIGF 条目，角色与武器、挑战历史按档案写入。空档案、空账号和身份未解析的账号由目录保留。札记和成就即使为空也须包含对应数据集。导出使用同一份 SQLite 一致快照，容器不携带数据库文件、附件、源设备的撤销栈或可重建缓存。

按 [ADR 0021](../decisions/0021-logical-archive-v1-fidelity.md)，`manifest.json` 记录生成信息、导出范围及各数据集的路径、版本、必需性、数量和长度。`checksums.sha256` 是唯一的条目哈希清单，覆盖清单自身以外的全部条目。实现见 [ArchivePackageWriter](../../src/FurinaChronicle.Infrastructure/Archives/Portable/ArchivePackageWriter.cs)。

## 版本与覆盖范围

[版本分派](../../src/FurinaChronicle.Services/Archives/Portable/ArchiveVersionDispatcher.cs)接受 Archive 1.0～1.5。容器版本与内部数据集版本分开校验。旧包未覆盖的领域保留本地事实，不能按空集替换。

默认写出 Archive 1.5。按账号写入 `datasets/bag-snapshots.v1.ndjson`，保留观察 ID、角色身份、范围、数量、来源和时刻。合并时同账号同观察 ID 同内容跳过，内容不同报告冲突。1.0～1.3 未覆盖背包，1.4 只覆盖原九项材料。范围替换不得删除未覆盖的快照或连带删除其账号。1.5 使用背包数据集 1.1，分页传输装备、堆叠物品和未知类型，读取全部数据页后按观察验证。见 [ADR 0043](../decisions/0043-full-inventory-snapshots.md)。

自 Archive 1.3 起，可标准化的祈愿和颂愿分别写入同一账号 UIGF 的 `hk4e` 和 `hk4e_ugc`。Gacha history 1.1 将扩展信息关联到标准记录，同时承载无法标准化的事实和修订。恢复 1.0～1.2 时保留本地颂愿及其修订，拒绝连带删除含有这些数据的账号。见 [ADR 0038](../decisions/0038-genshin-odes.md)。

Archive 1.2 起，包含每个账号的已保存成就记录，保留进度、状态、时间、来源和版本。手动成就保留当前值和来源。更正前后快照只存于本机，恢复实际替换或删除成就时一并清除。合并时按账号及成就编号判断冲突。明确替换时预览将移除的本地记录。恢复 1.0、1.1 时保留本地成就，拒绝连带删除含成就的账号。见 [ADR 0036](../decisions/0036-achievement-archive.md)。

Archive 1.1 起，包含范围内每个账号的全部旅行者札记月报和逐笔收入，离线恢复后可按原明细重算摩拉分布。合并时同月内容不同会报告冲突。选择札记领域替换会按备份重建该账号的所有月份，预览列明将移除的本地月份。旧版 1.0 没有札记覆盖，保留已有记录，并阻止会连带删除札记的账号移除。独立 Portable 仍不含札记，Markdown 月报仅供阅读。见 [ADR 0034](../decisions/0034-travelers-diary-archive.md)。

导出范围内存在 Starward 月报时写札记子数据集 1.1，否则写 1.0。Archive 1.2～1.5 允许该子数据集采用 1.1。第三方月报保留来源和导入时刻，官方统计日、采集时间、当日和前日金额保持未知，见 [ADR 0037](../decisions/0037-windows-third-party-import.md)。

## 设置分类

- 目前可迁移的设置只有全局档案名称唯一性 `RequireUniqueArchiveNames` 和各档案的撤销次数上限 `UndoLimit`。恢复默认保留目标设置，预览中可选择采用来源值。
- Windows 游戏路径、Android SAF URI、窗口位置、通行证与角色选择、各页浏览范围、权限状态和 DeviceId 留在设备本地。
- 普通 Archive 排除登录凭据、密钥和验证码。未来如提供凭据保险库，须独立加密、单独选择并明确风险。

如果恢复的唯一名称设置与目标档案现状冲突，必须在恢复预览中解决，不能把应用直接置于无法正常启动的状态。

## 恢复模式

- `Merge`：按档案和账号映射合并，不因缺失删除目标数据。
- `Replace`：明确选择后，用备份重建所选范围。

两种模式都必须先生成恢复预览。当前 Merge 与 Replace 都复用统一 RestorePlan，并在一个跨领域 SQLite 事务中提交，不顺序调用多个领域 Apply。

Replace 只作用于用户明确选择的 Archive、Account 或 Domain。它会删除所选范围内来源
不存在的当前事实和 Revision；Archive 范围还可删除目标独有账号，但不删除共享角色身份
或其他档案副本。Replace 不进入普通 Undo，且会使命中范围的旧可撤销 ChangeSet 整体
失去 Undo 材料。

每次实际 Replace 在首次业务写入前创建设备本地一致恢复点。每库只保留一个当前点，
候选通过长度、SHA-256、application ID、Schema 和 `quick_check` 校验，下一次成功
Replace 后才淘汰旧点。恢复点不进入 Archive，也不是公开交换格式。当前仅实现创建、
查询、验证和孤儿清理；关闭连接、处理 WAL／SHM 并把恢复点切换回主库尚未实现。

## 完整性与真实性

- SHA-256 用于发现损坏，不证明由谁创建，也不防止攻击者修改后重新计算哈希。
- 当前容器未加密，须妥善保管备份文件。
- 数字签名和防回滚属于独立能力，当前离线备份不要求 PKI。

## 验收要求

- 损坏文件和不支持版本不会改变数据库。
- 重复 Merge 幂等。
- Replace 前后记录数量和引用完整。
- 恢复中断可安全重试。
- Replace 失败不覆盖上一有效恢复点；提交后的 Receipt 和恢复点可在重开数据库后查询。
- Windows 导出可由 Android 恢复，反向同样成立。
- 默认备份不包含秘密和设备专用路径。
