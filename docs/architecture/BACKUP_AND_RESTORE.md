# 备份与恢复

状态：Target

## Archive 结构

```text
manifest.json
datasets/
settings/portable.json
attachments/
checksums.sha256
```

Manifest 至少记录格式版本、应用版本、导出时间、来源平台、数据集版本、路径、记录数量、哈希和可选加密信息。

Accepted [ADR 0021](../decisions/0021-logical-archive-v1-fidelity.md) 为避免两份哈希真相，规定由 `checksums.sha256` 统一保存条目哈希，而 Manifest 保存路径、版本、数量和长度。Archive v1 仍为 internal / unpublished。

全量备份使用逻辑数据，不把 SQLite 文件作为跨平台公开契约。可重建缓存和设备设置默认不进入备份。

默认导出 Archive 1.3。同一原神账号内的祈愿和颂愿分别写入 UIGF 的 `hk4e` 和 `hk4e_ugc`，由 Gacha history 1.1 关联当前事实及修订。恢复 1.0～1.2 时保留本地颂愿及其修订，拒绝连带删除含有这些数据的账号。见 [ADR 0038](../decisions/0038-genshin-odes.md)。

Archive 1.2 起，包含每个账号的已保存成就记录，保留进度、状态、时间、来源和版本。手动成就保留当前值和来源。更正前后快照只存于本机，恢复实际替换或删除成就时一并清除。合并时按账号及成就编号判断冲突。明确替换时预览将移除的本地记录。恢复 1.0、1.1 时保留本地成就，拒绝连带删除含成就的账号。见 [ADR 0036](../decisions/0036-achievement-archive.md)。

Archive 1.1 起，包含范围内每个账号的全部旅行者札记月报和逐笔收入，离线恢复后可按原明细重算摩拉分布。合并时同月内容不同会报告冲突。选择札记领域替换会按备份重建该账号的所有月份，预览列明将移除的本地月份。旧版 1.0 没有札记覆盖，保留已有记录，并阻止会连带删除札记的账号移除。独立 Portable 仍不含札记，Markdown 月报仅供阅读。见 [ADR 0034](../decisions/0034-travelers-diary-archive.md)。

## 设置分类

- Portable：语言、统计偏好、数据保留策略、`RequireUniqueArchiveNames`、撤销次数设置和可跨端布局。
- Device-local：Windows 游戏路径、Android SAF URI、窗口位置、权限状态和 DeviceId。
- Secret：Cookie、SToken、密钥和验证码。

普通 Archive 只包含 Portable 设置。Secret 默认排除；未来如提供凭据保险库，必须独立加密、独立选择并明确风险。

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
- AES-GCM 在持有正确密钥时提供密文完整性，不证明创建者身份或备份新旧顺序。
- 数字签名和防回滚属于独立能力，当前离线备份不要求 PKI。

## 验收要求

- 损坏文件和不支持版本不会改变数据库。
- 重复 Merge 幂等。
- Replace 前后记录数量和引用完整。
- 恢复中断可安全重试。
- Replace 失败不覆盖上一有效恢复点；提交后的 Receipt 和恢复点可在重开数据库后查询。
- Windows 导出可由 Android 恢复，反向同样成立。
- 默认备份不包含秘密和设备专用路径。
