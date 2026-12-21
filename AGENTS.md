# FurinaChronicle Agent 指南

本文件是 Agent 和新开发者的入口索引，不替代正式规范。

## 必读顺序

1. `docs/project/PROJECT_CHARTER.md`
2. `docs/principles/DATA_PRINCIPLES.md`
3. `docs/architecture/OVERVIEW.md`
4. 与任务有关的 `docs/architecture/`、`docs/specifications/` 文档
5. `docs/decisions/DECISION_REGISTER.md` 和已接受的 ADR
6. `docs/development/TESTING.md`

## 规范优先级

发生冲突时，按以下顺序处理：

1. 已接受的 ADR 和已发布格式规范
2. 数据原则与兼容策略
3. 架构文档
4. 路线图
5. 当前代码行为
6. 历史聊天、旧交接记录和注释

不要因为当前代码已经存在某种行为，就自动认定代码高于已接受的规范。发现冲突时应停止扩大影响，记录冲突并交由维护者判断是修复实现还是更新文档。

## 不可违反的约束

- Core 不依赖 MAUI、SQLite 行模型、平台文件对象或具体 HTTP DTO。
- 显示名称、头像和本地化文本不能作为数据身份。
- 业务记录归属于档案内游戏账号副本；登录账号和凭据只负责取得数据。
- 同一游戏角色可以存在于多个档案，各副本数据完全独立。
- 不得把 SQLite 行直接序列化为公开备份或交换格式。
- 不得在日志、测试、文档、提交或异常消息中保存 Cookie、SToken、AuthKey、验证码或其他秘密。
- 标准格式优先；不要为 UIGF、UIAF 已覆盖的数据发明竞争格式。
- 官方证据、外部导入、本地观察、用户输入和派生结果必须可区分。
- 以官方 API 为同范围游戏事实的基准。成功要求 Response 全字段解析、校验、安全承载并读齐预定业务范围，官方成功记录在该范围内为 Complete。高难挑战须一次取齐该期实际战绩才可展示。覆盖判定须影响具体行为，停用通用置信评级。见 [ADR 0032](docs/decisions/0032-official-api-record-completeness.md)。
- 导入必须幂等，或明确报告无法自动解决的冲突。
- 普通导入不得静默删除现有数据。
- 恢复失败不得改变原数据库；业务提交成功后的 UI 失败不得回滚已提交数据。
- 修改可移植格式必须同时更新格式版本、迁移器、Schema、示例和兼容测试。
- 默认遥测仅允许符合 [ADR 0025](docs/decisions/0025-anonymous-telemetry-and-user-upload.md) 的匿名化载荷。涉及用户本身的数据须由用户主动发起并授权本次上传；秘密字段不得进入遥测、报告、备份或统计投稿。

## 修改流程

- 小型内部实现调整可直接修改并测试。
- 改变身份、时间、来源、导入覆盖、删除、撤销、公开格式或网络上传语义时，先新增或更新 ADR。
- 不清楚的产品决定记录到 `docs/project/OPEN_QUESTIONS.md`，不要在代码中静默选择不可逆方案。
- 保持提交按阶段和职责拆分；不要把文档契约、数据库迁移和大规模 UI 重构混在一个提交中。
- 新建或修改 C#、XAML、XML 或其他 XML 派生配置文件时，必须保留标准短版权头；具体范围、格式和自动补齐方式见 `docs/development/COPYRIGHT_HEADERS.md`。
- 抽卡领域的内部命名统一使用 `Gacha`，不得新增 `Wish` 类型、命名空间、文件名、数据库对象或测试名称；`WishRecords` 仅允许作为数据库 Schema v1 的迁移来源，外部协议确有原始字段时必须限制在 Codec 边界。
