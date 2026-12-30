# 测试要求

状态：Accepted

这些是对应能力实现时的验收要求，不表示当前已有实现或 fixture。实施范围按 [Phase 8B 计划](../project/PHASE_8B_PLAN.md) 分包；Chronicle、完整 Archive 和未来 Sync 的测试不得被提升为所有领域或整个 8B.0 的前置条件。

## 领域自治与开放导出

- 禁用 Chronicle 或删除投影索引后，领域仍能保存、查询、查看历史和导出全部适用数据。
- 首批角色/武器和挑战纵切分别验证输入、持久化、独立 Query/History、至少一种人类可读 Export，以及 Portable 重导入。
- 没有 Contributor 的领域不因此缺少成立资格；Profile 不决定底层数据保留。
- 可修改事实内容变化不改变稳定身份；内容判重不代替身份或静默合并疑似重复。
- 人类可读输出可脱离 UI 查看，保留账号范围、来源、时间精度、不完整与派生说明，不要求可重新导入。
- 每个覆盖判定都须有明确的范围和可观察后果。用仅改变一项证据的对照输入，验证提交、展示、比较或派生结果。覆盖 `Complete / Partial / Unknown` 的适用边界，证明低层级完整不自动提升到集合。

## 身份与档案

- 同一自然角色可以在两个档案创建不同 `GameAccount.Id`，共享稳定 `GameRoleIdentityId`，记录互不影响。
- 同一档案不能创建第二个相同自然身份副本。
- 导入时源本地 ID 被重映射；稳定身份 GUID 在无冲突时保留。
- 同 GUID 指向不同自然身份时导入失败并报告身份错误。
- 目标已有账号时仍执行完整类别合并和报告。

## 档案名称

- 精确匹配保留首尾空白和大小写差异。
- 模糊名称只产生提示，不自动映射。
- 唯一名称选项默认开启，手工创建和重命名拒绝精确同名。
- 来源内多个同名档案自动编号，编号结果稳定且在预览中可见。
- 已有同名档案时不能开启唯一选项。
- 选项开启后若数据库出现重复，启动被阻塞；修复并重启后恢复。
- 唯一选项关闭且存在多个同名候选时，必须手工映射或新建。

## 导入与修订

- `AddOnly` 不覆盖相同记录；`Upsert` 生成修订并允许撤销。
- 不同类别可以选择不同策略，重复导入幂等。
- 导入中断不留下无法识别的部分状态。
- 普通导入不会因源数据缺失删除目标记录。

## 操作历史

- 撤销按档案计数，默认 3 次。
- 0 表示停止记录新撤销项，1～1000 均有效，1001 被拒绝。
- 跨档案原子 ChangeSet 在各相关档案中各占一次，但只提交和撤销一次。
- 附件和大型 Raw Snapshot 可以支持撤销。
- 空间不足时，不经确认不得清理旧历史；拒绝清理则新操作不提交。
- 清理旧历史不改变当前记录，也不影响尚未确认的 ChangeJournal。

## 不可逆删除

- 删除后具体本地数据和可恢复 Revision 不再存在。
- 保留的 LocalOnlyTombstone 不含具体记录内容。
- 删除不生成远端 Tombstone，不修改导出文件、模拟云备份或其他设备 fixture。
- 自动刷新不静默恢复被抑制数据；显式导入需要警告和确认。

## Portable Dataset 与 Archive

- Schema 验证覆盖必需字段、未知字段和未知枚举。
- 旧版本通过 Migrator 得到当前模型；未知未来 major 被拒绝且数据库不变。
- 哈希错误和截断文件不会改变数据库。
- 大型 NDJSON 流式处理，不要求一次加载全部记录。
- Windows 导出、Android 导入并重新导出后语义一致；反向同样成立。
- 普通 Archive 不包含凭据、DeviceId、平台 URI 或游戏路径。
- Archive Merge 在一个跨领域 SQLite 事务中提交父对象、事实、来源 Revision、目标
  ChangeSet／Undo、Receipt、Tombstone 重引入和白名单设置；不得按领域依次 Apply。
- Plan 后目标或 staging 内容变化、提交前取消、实时空间不足及任一领域／Revision／Receipt
  故障均不得留下部分父对象、事实、历史或 Receipt。
- 同 Operation 重启重试返回原 Receipt；同包重新规划的 NoOp 不新增空 ChangeSet。
- 跨档案 Merge 只提交和撤销一次，但在每个相关档案的历史容量中计数。
- 恢复当前事实后，受影响账号／档案的旧 Chronicle generation 和严格游标必须失效；
  来源 generation、epoch 和游标不得导入。

## Chronicle 时间线

本节在领域独立能力之后、8B.6 Chronicle 验证时执行。AsOfSequence 等字段是当前草案方案的标识，具体子系统契约须评审冻结；稳定分页行为要求继续有效，不把字段名当作已发布共享格式。

- 同一规范化记录重复投影产生相同 `ChronicleEntry.EntryId` 和排序键。
- 瞬时、区间和不确定区间不会丢失时间精度或原始偏移。
- `OccurredAt`、`ObservedAt`、`FetchedAt` 和 `ImportedAt` 不得互相替代。
- 同一时刻的多条记录使用复合游标稳定分页，不重复、不遗漏。
- 分页期间插入发生时间较旧的新投影时，既有游标仍受同一 `AsOfSequence` 约束，不漂移到新记录。
- 档案查询保留每条记录的 `GameAccountId`，不同档案的账号副本不隐式合并。
- 官方、标准导入、本地观察、手工和派生来源在投影中保持可区分。
- 投影或索引删除后能从规范化记录重建。
- 修订、撤销和不可逆删除后，默认游戏历程只反映当前有效事实。
- 抽卡、角色/武器状态和挑战 fixture 分别覆盖精确事件、不确定变化和周期记录。
- 主时间线默认显示每次五星物品、四星角色第 1/7 次获取、每个模式每期一条战绩和清单内的魔神任务完成成就。验证缺少完成时间、成就改回未完成、同 UID 跨档案隔离和备份恢复。
- 验证过期翻页提示、首页自动重建、等量账号切换、可丢弃缓存损坏、数据库重开以及物品元数据版本变化。对照 [ADR 0040](../decisions/0040-chronicle-game-milestones.md) 检查两端标题、图标、周期、头像、出战次数和各项排行。
- 五星间隔只在同账号副本、同共享保底池、目标区间连续且顺序可靠时给精确抽数。测试更早历史缺失仍可算已证实区间，区间内缺页、跨池误用边界或同秒顺序无证据时不得报精确数。仅有抽卡证据时不能宣称全途径首次获取。
- 角色时间线默认/详细模式分别覆盖里程碑和每次获取；武器时间线默认只显示首次，详细模式展开四星/五星每次获取。
- 抽卡派生的角色/武器获取明确提示不覆盖其他获取途径。
- 手工获取覆盖秒、日和周精度、角色原因、可空活动名称、其他原因文本、修订和里程碑重算。
- 合格挑战快照的相邻相同响应不产生新观察，规范化内容变化产生新观察。仅在满足模式完成规则后生成节点，一期最多一个。
- 深境螺旋/剧诗使用最后完成子关卡时间；幽境危战及缺少官方完成时间的记录使用采集时间排序并保持 `OccurredAt` 未知。

## 事务与安全

- 只有确认的新空库允许初始化；未知/未来数据库版本或 application ID 不匹配时停止写入并保留原库，不删表重建。
- 已知旧版通过显式事务迁移；迁移失败不破坏原数据，新 Schema 前完成相关 fixture。
- 业务记录和对应 DataChangeSet 在同一提交边界完成。
- 未来业务记录和 ChangeJournal 必须同事务写入。
- 业务提交后的投影或 UI 刷新失败不删除已经保存的数据。
- 测试使用虚构 UID 和不可用占位凭据；日志断言确保秘密不出现。
- 验证默认遥测只发送离开设备前已匿名化的数据，关闭后停止发送；用户数据、诊断报告与全服统计投稿须经用户主动操作后才上传。

## Android 手机界面

使用隔离档案验证手机端的页面入口、筛选范围、软键盘、系统返回、恢复预览和 AI 授权提示。具体操作见 [Android 手机界面回归检查](ANDROID_MOBILE_UI.md)。

## AI 只读分析

AI 定向测试与人工/服务验收见 [AI 接入验收](AI_ANALYSIS_ACCEPTANCE.md)。必须覆盖单账号去 UID、档案 UID 的逐次授权及匿名回退、范围切换隔离、白名单与秘密排除、统计一致性、来源时间/字段完整度、无效引用、流式中断和设备密钥隔离。真实服务只使用获准范围；构建不能替代 Windows/Android 实际交互证据。

本地聊天、附件、生成前保存、崩溃中断、编辑副本、上下文省略与永久删除副本保护见 [本地 AI 聊天验收](AI_LOCAL_CHAT_ACCEPTANCE.md)。须验证存储失败在付费请求之前阻止发送，以及永久删除被阻止时事实和版本未改变。

多个 AI 供应商还须验证相同地址下的密钥隔离、旧配置/密钥原子迁移与失败恢复、模型独立额度/图片能力、选择持久化、失效配置拒绝发送、接收方变化后旧审查失效；见 [供应商验收](AI_PROVIDERS_ACCEPTANCE.md)。

三种原生 AI 协议与只读工具还须覆盖独立认证/图片编码、正式终止与截断、工具授权及总次数、未知工具/跨范围参数拒绝、提示词去标识、本地称呼不外发、临时思考续接不持久化、配置 v2→v3 保真；见 [协议与工具验收](AI_PROTOCOLS_AND_TOOLS_ACCEPTANCE.md)。

## 整期挑战的采集与展示

以 [ADR 0017](../decisions/0017-challenge-observation-history.md) 和[整期战绩判据](../specifications/CHALLENGE_HISTORY_V1.md#整期战绩判据) 为准。下列用例须从响应经正式采集入口验证到重开后的读取结果。

| 场景 | 应有结果 |
|---|---|
| 深渊只打到中途且实际战绩齐全，另一个响应删去应有半场 | 前者可回看，后者拒绝。免打不能误判为漏采，零星占位不能证明完成 |
| 深渊前四层零星单场、第五层起零星双半场、仅免打、免打后重打、零角色排行 | 核对适用场次、有效时间、免打终点和总星数。缺时间的零星间拒绝。空排行不生成角色，免打星数只计一次 |
| 剧诗总览相同，分别提供完整逐幕数据、明示无详情、缺幕、重复幕、仅隐藏表现统计 | 实际战绩齐全的两例可展示。其余拒绝，普通幕和塔罗同号按组合键验证 |
| 剧诗的总览与逐幕进度不同，两边分别领先、相同场数但圣牌数或获奖位置不同、仅演出中途和零奖章 | 按各自范围复核，逐幕记录只显示实际出场关卡。删去详情边界、必要幕次或阵容时拒绝。保留同一观察的两组范围，跨端恢复后仍可区分 |
| 危战单人明确无成绩且联机齐全、两边均无成绩但有增辉、单人有成绩缺关卡且联机齐全 | 依次为展示联机、无战绩、整批失败。不能把缺失分支当作明确无成绩 |
| 危战单人和联机独立覆盖无成绩及一、二、三关的组合 | 实战各关资料齐全且分支总秒数相符时可回看。未改汇总就删一关、跨分支抵消时间、无队伍、无强敌或只有零汇总时整批拒绝，保留上次合格观察 |
| 本期有效，上期分别为明确无记录、缺必要明细、意外缺期、跨期错配、取消或提交故障 | 仅第一种提交本期。其余保留原库与上次合格时间，无新增观察、部分修订或成功回执。不能用前一轮数据拼接 |
| 仅旧摘要标为 Complete、旧 Partial 含 12-3、两份残片互补、导入后重开 | 不生成战绩卡、完成节点或统计样本。Portable／Archive 原样往返，原声明和指纹可核验 |
| 同一期先后有合格与不合格快照，跨页、切期、离线重开、重建投影 | 双端、可读报告、Chronicle 和 AI 对合格集合及计数一致。回看时标明旧采集时间，无残留详情或旧缓存绕过 |
| 有效重采、重复、迟到、A→B→A、同刻矛盾 | 沿用相邻判重与冲突规则。更早合格证据可更新同一完成候选，不合格证据不能提前完成时间 |

回归入口包括 `ChallengeModeCollectionTests`、`ChallengeCollectionCompletenessTests`、`RecentChallengeResponseTests`、`DomainChronicleContributorTests` 和 `ChallengeHistoryStateTests`。三模式全链路见 `PlanArchiveRestoreTests.CollectedSeasonsRemainCompleteAfterReopenPortableAndArchiveRestore`，真实验证边界见[挑战 P0 验收](CHALLENGE_SEASON_ACCEPTANCE.md)。

## 旅行者札记收入日历

- 为同一账号准备跨年、闰日、未采集月、采集时未结束的月份和整月零收入样本。逐项核对原石和摩拉的覆盖范围、合计、收入天数、笔数和单日最高金额。确认两图各自分级，未覆盖和零收入可区分。
- 在官方当地时间午夜前后分别放入明细，同一秒放入多笔相同奖励。切换设备时区后仍按原日期分组。按日查看超过一页的记录，核对翻页、切换币种、来源筛选和清除日期。整月 Markdown 应保留筛选之外的明细。
- 依次切换年份、月份和同 UID 的其他档案，检查图表及日期条件。重采后检查月报替换，数据库重开及 Archive 1.4 往返后逐日比较两种货币的金额、笔数和覆盖状态。另测 1.1、1.2 旧包读取和 1.0 未覆盖札记时的保留规则。
- Windows 验证悬停提示、点击、窄窗口和深浅主题。Android 验证横向滑动、点按和按日期选择，确认两端图标和币种对应。

回归入口包括 `DiaryCalendarTests`、`TravelersDiaryHistoryTests` 和 `ArchiveSemanticComparerTests.SelectedArchivePreservesEachRewardAndDistributionAcrossTwoReopenedDatabases`。

## 其他领域的证据边界

- 给相同记录安排长时间空档或同秒十条两组样例。仅凭时间不得标为漏抽或已证实十连，连续性要有独立证据。明确缺少某期本地战绩时，不推断账号未参战。历史是否齐全由玩家判断。
- 抽卡将有效空页与缺失、null、错误类型的列表分开。校验分页重复、不前进、账号不符和增量衔接。终止条件不得单独作为完整区间的证据。
- 同一把武器从装备列表消失不能生成仓库丢失。已知等级变化可以比较，未知到已知、来源或字段覆盖变化不生成升级。角色详情缺一批必须失败，独立计算器失败只限制其补充信息。
- 使用相同事实分别构造顺序可证、缺少覆盖、顺序冲突，验证序号、依据及说明随之改变。UI、报告和 AI 不重复默认置信度、裸完整度等级或凭来源推定的分数。

## 官方 API 全字段成功门槛

[ADR 0032](../decisions/0032-official-api-record-completeness.md) 是所有领域的新验收要求，不代表现有 Reader 已完成：

- 每个正式接口维护包含所有嵌套字段、数组及可选分支的来源字段清单；覆盖传输／业务状态、分页与域事实的不同去向。
- 测试未知顶层与嵌套字段、类型变化、缺失与 null、空数组、合法零值、未知枚举、截断、重复身份及非法必要值；不能因默认忽略未知字段仍标成功。
- 成功记录 Complete；未能完成全字段解析／校验则不提交完整成功，也不留下原子批次的部分新事实。没有数据与失败分开。
- 验证 Response → 领域 → Repository 重开后的支持字段保真，以及适用 Portable／Archive 往返、版本门槛与缺失字段不补默认值。安全／控制字段明确分类，秘密不进入普通事实或输出。
- 证明单条／单页／装备范围的 Complete 不提升为全仓库、所有分页或历年历史完整；保留旧不可变观察的完整度／指纹。真实来源样例须去敏，不用合成最小样例代替全部字段覆盖证据。

当前核查结果与未完成项见[字段覆盖实施差距](OFFICIAL_API_FIELD_COVERAGE.md)。

## Windows 托盘与单实例

在有资源管理器和交互桌面的 Windows 环境，用 PowerShell 7.4 或以上版本运行发布产物。

```powershell
./eng/windows/Test-WindowsTray.ps1 -Executable ./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe
```

脚本为子进程设置独立的 `FURINA_UI1_DIRECTORY`，使用合成档案。验证抽卡页加载、连续关闭、设置重开、隐藏时会话锁保持、最小化恢复、同目录二次启动、原生菜单快捷导航和退出后图标与锁清理。验证任务栏重建时只移除测试进程的图标并向该窗口模拟 `TaskbarCreated`。鼠标和键盘激活使用托盘回调消息，不能替代物理点击或重启资源管理器的实测。

另用虚构 UIGF 文件打开导入确认框，确认托盘操作不会绕过用户选择或隐藏对话框。取消导入后应可正常退出。

## Windows 第三方导入

在有交互桌面的 Windows 环境中使用 PowerShell 7.4 及带 sqlite3 模块的 Python 3。两个程序及其同名 PRI 资源索引需在同一发布目录。

```powershell
dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj -c Release --filter "FullyQualifiedName~ThirdParty"
./eng/windows/Test-WindowsThirdParty.ps1 -Executable ./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe
```

界面脚本使用独立测试目录和合成胡桃库，在读取前核对所选文件。覆盖侧栏、文件选择器、取消零写入、确认写入、同 UID 多副本隔离、默认跳过无 UID 成就、重复导入、独立入口唤起现有实例及冷启动手动分配。核对来源文件哈希和目标库重开结果。

真实库测试需授权，仅向隔离目标导入。复核来源库和 WAL、SHM 未被修改，重新读取后不应有新增。跨来源按同一账号重放时单独核对重复、冲突和未分配档案。对 Starward 札记同时检查来源分布、同秒重复流水、未知字段、官方刷新和 .fca 恢复。

第三方挑战先验证单期完整性，再验证跨来源判重。旧剧诗缺省值仅对符合时段的普通幕放行，祝福说明只允许本地已包含来源的全部引用。反向导入或角色、助演次数、效果正文、时段不同时仍须保留冲突。跳过和冲突不改变原始指纹。

## Phase 12 背包来源

[材料核对工具](../../eng/phase12/README.md)只用于离线对照。FC 直接使用随 Windows 包交付的 [Embedded Yae](../../eng/windows/EmbeddedYae/README.md)。组件依赖、授权和实测范围见[验收记录](PHASE_12_INVENTORY_ACCEPTANCE.md)。

```powershell
dotnet test src/FurinaChronicle.Tests -c Release --filter "FullyQualifiedName~Bag|FullyQualifiedName~Inventory|FullyQualifiedName~EmbeddedYae|FullyQualifiedName~BackpackInspection|FullyQualifiedName~ArchiveSemanticComparerTests|FullyQualifiedName~PlanArchiveRestoreTests|FullyQualifiedName~ArchivePackageCodecTests"
```

- 使用合成输入覆盖同 UID 跨档案、未确认、取消、过期目标、请求不匹配、截断、重复、缺项与非法数量。同一观察重放无新增，内容不一致须冲突。比较完整、部分及不可排序的观察，分别检查 Markdown 和两端页面。
- 真实采集须经授权。隔离档案内先选择账号，核对确认窗口。检查默认普通权限下仅助手请求 UAC。另测管理员直接启动、启用和关闭下次启动提权、用户取消后普通启动。按[来源矩阵](INVENTORY_SOURCE_MATRIX.md#yae-验证清单)检查数量与观察时刻，分开记录历史库复核、游戏内对照和实际采集。不要在仓库或日志中留存个人快照。
- 验证 Schema 15、16 → 17、迁移中断回滚、冷开、`.fca` 1.5 导出、预览、恢复、重放和跨端往返。1.4 只替换旧九项快照，1.0～1.3 不覆盖背包，均验证未覆盖记录和所属账号得到保留。
- 准备同名不同实例、重复强化、未知词条、到期信息及单边条目。验证多选起止、相邻区间、相同时刻不推断顺序，损坏或错序的数据页须在恢复前拒绝。

## Windows 游戏程序路径

使用与第三方导入相同的隔离环境验证保存、切换、重开和移除路径。脚本仅使用占位文件，在 Yae 对话框中核对客户端后取消，不启动游戏或采集程序。

```powershell
./eng/windows/Test-WindowsGamePaths.ps1 -Executable ./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe
```

## 成就记录

使用独立档案运行 Windows 界面回归。脚本只对测试进程的文件选择器操作，不接触系统剪贴板或实际游戏。

~~~powershell
./eng/windows/Test-WindowsAchievements.ps1 -Executable ./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe
~~~

重点检查 UIAF 的同 ID 冲突、手动更正、同 UID 多副本隔离、提交后重开、过滤后的全量导出及 .fca 1.0 至 1.4 的兼容性。脚本在编辑后打开本机更正历史，核对前后状态、进度与来源并关闭对话框。Android 另用隔离模拟器验证成就列表、编辑和本机更正历史。真实采集需要用户授权，禁止把真实导出、账号或采集日志用于回归样本。

## 双系统抽卡与 Windows 采集选择

在独立 WinUI 发布目录使用合成档案。验证默认选择、临时切换、取消不改变默认值、重开恢复，以及祈愿和颂愿的五个视图与首段计数。

~~~powershell
$exe = './artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe'
./eng/windows/Test-WindowsPassportSelection.ps1 -Executable $exe
./eng/windows/Test-WindowsGachaSystems.ps1 -Executable $exe -Theme Light
./eng/windows/Test-WindowsGachaSystems.ps1 -Executable $exe -Theme Dark
~~~

另用合成数据核对 UIGF 4.2、抽卡分类 ZIP 2.0 和全备份 1.4 在两系统同号时的导入、重开、重复导入和再次导出。确认首段展示含第一抽，间隔统计逐账号逐池排除首段。实机文件交换与单机测试分开记录，见[当前证据](../project/DEVELOPMENT_STATUS.md#验证记录)。

## 应用语言

~~~powershell
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~AppLanguageTests"
./eng/windows/Test-WindowsAppLanguage.ps1 -Executable ./artifacts/windows-winui/win-x64/FurinaChronicle.Windows.exe
~~~

检查英语词条均有简体中文，格式参数保持一致。测试单独加载英语资源缺失的程序集组合，确认简体中文兜底。Windows 脚本使用隔离档案检查首次启动、语言设置重开和未知语言回退。安装向导还要分别验证跟随系统、显式选择、取消以及升级时的初始选择。

### 游戏元数据

~~~powershell
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~GameTextTests|FullyQualifiedName~CharacterLabelsTests|FullyQualifiedName~GachaDisplayNamesTests|FullyQualifiedName~SnapMetadataClientTests|FullyQualifiedName~Achievement|FullyQualifiedName~Chronicle"
$exe = './src/FurinaChronicle.Windows/bin/Release/net10.0-windows10.0.19041.0/win-x64/FurinaChronicle.Windows.exe'
./eng/windows/Test-WindowsCharacterLayout.ps1 -Executable $exe -Language en
./eng/windows/Test-WindowsCharacterLayout.ps1 -Executable $exe -Language zh-Hans
~~~

两个脚本运行使用独立的合成观察，核对角色、武器、圣遗物、套装、部位和属性名称，检查等级、数值对齐和无匹配天赋的原文。公开图片可以加载，离线名称查找无需账号或联网。自动化测试还覆盖来源同语言、英文缺项、同一缓存目录切换语言后离线重开、同 ID 的不同名称、技能倍率冲突、成就多语搜索、挑战敌人和祝福原文，以及原始记录和角色剪贴板输出不变。

## 源码生成

按 [ADR 0039](../decisions/0039-compile-time-source-generation.md) 验证编译诊断、增量修复和生成结果。检查生成的实现时可以使用以下命令。

~~~powershell
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~SourceGeneration|FullyQualifiedName~GachaPoolGroupResolver"
dotnet build src/FurinaChronicle.Core -t:Rebuild -p:EmitCompilerGeneratedFiles=true
~~~

在 Core 的 `obj` 目录下查看 `GachaPoolGroupResolver.g.cs` 和 `GenshinServer.g.cs`。修改池号声明时还需验证真实消费方的查询、导出、筛选和共享计数。发布包不得包含自定义生成器或其编译器依赖。

服区变更需要覆盖六个旧库整数值、手动选择、未知值、错误的 GameBiz、协议限制和时差回退。离线清单必须逐项可读，错误大小写、后缀和未知版本均不得命中。两端展示规则还应覆盖七元素、无图标属性、成就筛选和不同来源的文案。

~~~powershell
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~GenshinServer|FullyQualifiedName~GameRoleNaturalIdentity|FullyQualifiedName~ManualRegionRoundTrips|FullyQualifiedName~ServerIdentityValidation|FullyQualifiedName~ServerWallTimeKeeps|FullyQualifiedName~LoadData_UsesServerOffset|FullyQualifiedName~PrayerGachaRefresh|FullyQualifiedName~FurinaDatabaseMigration"
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~EmbeddedMetadataTests|FullyQualifiedName~CharacterDetailPresentationTests|FullyQualifiedName~TheaterObservationViewTests|FullyQualifiedName~AchievementStateTests|FullyQualifiedName~DataOriginLabelsTests"
~~~

双端的公共注册、例外和后续候选详见[源码生成与共享注册评估](../architecture/SOURCE_GENERATION.md)。运行专项测试时可使用以下命令。

~~~powershell
dotnet test src/FurinaChronicle.Tests --filter "FullyQualifiedName~SharedServiceRegistrationTests|FullyQualifiedName~GachaPool|FullyQualifiedName~SnapMetadataClientTests|FullyQualifiedName~YsHelperGachaEventCatalog"
~~~
