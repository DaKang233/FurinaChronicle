# 架构总览

状态：Target

## 产品与架构的从属关系

FurinaChronicle 是本地优先的原神个人历史档案工具。架构遵循 [项目宪章](../project/PROJECT_CHARTER.md) 的领域自治、数据优先、开放导出、Chronicle 派生四项原则；共享基础只解决真实领域的共同需求，不建设通用数据平台。

## 分层

```mermaid
flowchart TD
    Source["External API / File / Local Collector"] --> DTO["Source DTO"]
    DTO --> Domain["Domain Model"]
    Domain --> Persistence["Persistence Model / SQLite"]
    Domain --> Query["领域查询与历史查看"]
    Domain --> Export["独立 Export / Portable Model"]
    Export --> Standard["UIGF / UIAF"]
    Export --> Furina["Furina Dataset / Archive"]
    Export --> Readable["Markdown / Text / Table"]
    Domain -. "选定事实" .-> Chronicle["Chronicle 派生视图"]
```

各领域的规范化事实同时服务独立查询、历史查看和导出；Chronicle 作为后续读取消费者选择部分事实投影。未来 Sync 是可选消费者，不是当前 Portable Model 或领域实现的前置条件。

## 项目职责

- `FurinaChronicle.Core`：身份、领域记录、值对象和纯领域规则。
- `FurinaChronicle.SourceGeneration` 仅作为编译期分析器，把声明推导为静态映射并报告定义错误，见 [ADR 0039](../decisions/0039-compile-time-source-generation.md)。
- `FurinaChronicle.Services`：用例、端口、导入计划、合并策略和事务边界。
- `FurinaChronicle.Infrastructure`：SQLite、HTTP、JSON、压缩、文件格式和外部 Provider。
- `FurinaChronicle.App`：MAUI Android 页面、平台文件选择、导航和用户交互；迁移期保留旧 MAUI Windows 业务宿主。
- `FurinaChronicle.Windows`：独立 WinUI 3 业务宿主，默认直接使用与旧 MAUI Windows 相同的生产数据库；首次接管经校验、备份与确认，显式 `FURINA_UI1_DIRECTORY` 使用隔离测试库。接管与单写者规则见 UI-6 发布文档。
- `FurinaChronicle.Presentation`：双端共用的抽卡只读状态、纯展示数据与调度端口；不依赖 MAUI、WinUI、SQLite 或 Infrastructure，不承担平台导航、图片对象或窗口生命周期。

Core 不得引用 MAUI、SQLite、平台存储、HTTP 客户端或具体外部 DTO。

## 可选只读 AI 分析

AI 是领域查询和确定性统计的消费者，不承担采集、写入或事实解释权；双平台共享白名单和授权状态，使用用户配置的服务，参见 [AI 分析](AI_ANALYSIS.md) 与 ADR 0027。

## 统一领域能力原则

需要长期保存的领域原则上逐项考虑以下能力；不适用项应在领域计划中说明，不为清单提前建立复杂通用框架。

| 能力 | 职责 |
|---|---|
| Domain Model | 保存该领域的规范化事实、身份、时间、来源和完整性 |
| Repository / Persistence | 安全保存与读取当前及历史记录 |
| Acquisition / Import | 将实际 Provider、标准文件、领域文件或手工输入转换为事实；早期纵切可用 fixture |
| Query | 独立查询，不以 ChronicleEntry 为返回事实的唯一方式 |
| 历史查看 | 查看事件、观察、修订或差异；首批可以用查询与可读导出验证，不要求完整 UI |
| 人类可读 Export | Markdown、文本、表格等，用于外部查看、归档和分析 |
| 机器可读 Portable / Standard Export | 适用时使用标准或 Furina 载荷带走领域数据，保留可重导入所需语义 |
| Chronicle Contributor | 适用时选择领域事实供综合展示，在领域独立保存、查询和导出后验证 |

Contributor 不是领域成立的必要条件。没有进入 Chronicle 的数据不得因此被视为次要、临时或不需要长期保存。背包、资源流水和高频状态观察可以主要用于领域查询、统计与导出；数据保留依据领域策略和来源证据，不依据 Profile 是否显示。

## 数据层级

```text
Source Evidence
      ↓
Normalized Record
      ↓
Derived Record
      ↓
Projection
```

- 来源证据说明数据来自哪里。
- 规范化记录统一内部结构，但不代表绝对真实。
- 派生记录由基础数据计算或推断。
- 投影面向查询、UI、统计和报告，可随时重建。

Chronicle 游戏历程是跨数据域的派生投影，不是新的事实表。抽卡、挑战、角色状态等领域通过贡献者生成统一时间线候选条目，再由主时间线和领域时间线 Profile 决定默认可见性；导入、覆盖、撤销和删除等档案操作使用独立的操作历史。具体见 [Chronicle 时间线架构](CHRONICLE_TIMELINE.md) 和 [Chronicle 产品需求](../specifications/CHRONICLE_PRODUCT_REQUIREMENTS.md)。

Identity、Time、Provenance、Completeness 等真正共同的语义可以共享。`ChronicleEntry`、`EntryId`、`ProjectionSequence`、Profile 和分页游标属于 Chronicle 子系统，不得为了综合查询方便反向塑造领域模型。Portable 导出领域事实，不依赖 Chronicle 投影或 SQLite 行。

## 实施与冻结边界

Phase 8B 先建立足以承载多个独立领域的最小共享基础，再证明不同领域能够独立保存、查询、导出和参与 Chronicle。只有涉及已存数据解释、跨端实体身份、公开格式兼容或不可逆迁移风险的问题，才进入 8B.0 最小共享门槛；具体领域 Schema、Chronicle 查询细节和未来同步下放到相应工作包。详见 [Phase 8B 实施计划](../project/PHASE_8B_PLAN.md)。

首次持久化或公开导出前仍必须冻结实际采用的字段和引用规则，并提供验证 fixture。缩小全局门槛不意味着可以静默选择不可逆语义。

## 当前实现与目标模型

当前数据库使用 `PlayerArchive → GameAccount → 领域事实`，所有事实通过 `GameAccountId` 归属档案内账号副本。Schema 3 增加了 `GameRoleIdentity` 与 `GameAccount.GameRoleIdentityId`：不同档案中的账号副本仍独立保存业务记录，但可以共享同一个稳定角色身份。无法形成合法自然身份的旧占位账号保留为空引用，并在领域模型中表现为 `Unresolved`。Schema 4 为 Gacha 增加最小来源、抓取/导入时间和采集批次承载；Schema 5 增加单调事实版本、DataChangeSet、Gacha Revision、有限 Undo、LocalOnlyTombstone、身份别名和 Gacha Portable 接收收据；Schema 6 增加角色／武器观察、手工获取、挑战观察的私有事实／修订表和独立 Portable Receipt；Schema 7 增加 Chronicle scope epoch、generation 缓存与失效触发器；Schema 8 增加可移植应用设置的权威值和 Archive Restore Receipt／映射；Schema 9 增加 Scoped Replace 模式、历史 Receipt 账号映射和设备本地恢复点元数据；Schema 10 补齐档案／账号时间偏移、Gacha 观察时间与来源引用，以及 Gacha／领域 Revision 创建时间偏移的持久化。Schema 11 保存账号未解析原因。Schema 12 保留已删除档案的历史 Archive Receipt 映射，并保存通用 Gacha 批次与 Portable 重试所需的原结果摘要。这些 Chronicle 表是可重建投影，不成为领域查询或 Portable 导出的事实源。现有发生时间及来源偏移仍只有一份真相。

当前主数据库 Schema 版本为 14，抽卡表名为 `GachaRecords`。应用启动时会在同一事务中执行已知迁移：版本 1 的历史表 `WishRecords` 迁移为 `GachaRecords`，版本 2 的账号按规范自然身份迁移到共享身份表，版本 3 的抽卡记录补充来源承载，版本 4 增加原子变更集、修订、有限 Undo、LocalOnlyTombstone、身份别名和 Gacha Portable 接收收据，版本 5 增加新领域事实／修订与 Receipt 表，版本 6 增加 Chronicle generation 缓存和事务内失效触发器，版本 7 增加 Archive Restore Receipt／映射和可移植应用设置权威值，版本 8 增加 Replace 模式 Receipt、恢复点元数据及可在目标账号删除后保留的历史映射，版本 9 补齐 Archive 无损往返所需的时间偏移、Gacha 观察时间、来源引用和 Revision 时间偏移。旧记录的来源为 `Unknown`，未知抓取/导入／观察时间、来源引用和批次为空；迁移不从账号创建时间或迁移时间伪造历史，也不为旧库虚构角色／武器、挑战观察、Chronicle 事实或历史恢复点。迁移保留原业务记录和有效引用，历史名称不得扩散到迁移边界之外。 Schema 10→11 在同一事务中增加账号 UnresolvedReason 承载；来源说明原样保存，旧库只延续旧 exporter 可证明的占位／未解析诊断，不恢复已经丢失的来源说明。

Schema 12→13 在事务中增加 `TravelersDiaryMonths`。每条月度观察归属档案内账号副本，按角色身份与年月隔离，保留官方汇总和两类收入的有序明细。升级不补造历史月份，旧版本备份的恢复边界见 [ADR 0033](../decisions/0033-travelers-diary.md)。

Schema 13→14 增加按账号副本、角色身份和成就 ID 隔离的成就记录，以及随记录级联清理的本地更正日志。空库和旧库都不预填未完成状态。交换和备份边界见 [ADR 0035](../decisions/0035-achievement-records.md) 和 [ADR 0036](../decisions/0036-achievement-archive.md)。

未知/未来数据库版本或 application ID 不匹配时停止写入、保留原库；仅明确的新空库允许初始化。已知迁移在事务中执行，失败回滚且不删表重建。当前 Schema 13 不提供数据库降级。项目尚未公开发布，只保证采用未来版本保护的客户端能够拒绝更高 Schema，不能追溯保证更早内部客户端行为；发布升级前必须制作 SQLite 一致备份。

服务端能力通过端口扩展，Core 和本地数据库不依赖服务端存在。
