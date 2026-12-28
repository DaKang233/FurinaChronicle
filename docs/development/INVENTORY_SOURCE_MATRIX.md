# 背包来源与范围核对矩阵（Phase 12 P0）

2026-12-28 更新。**FC 已按 [ADR 0043](../decisions/0043-full-inventory-snapshots.md) 验证两次完整返回集合。** 每份 4,370 条。归属由玩家逐次确认，时间为 FC 接收观察的时刻，保留未知种类与数量。详见[全部物品验收](PHASE_12_INVENTORY_ACCEPTANCE.md#全部物品验收)。以下原 P0 核对只覆盖预先声明的材料和来源研究。

2026-12-27 更新。**Windows 国服九项养成材料已完成数量对照与 FC 内置采集验证。** 账号由玩家逐次指定，观察时间由 FC 记录。详见 [P0 判定](#p0-判定)、[ADR 0042](../decisions/0042-confirmed-bag-capture-and-archive.md) 与[背包验收记录](PHASE_12_INVENTORY_ACCEPTANCE.md)。

本表按 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 区分文档契约、源码可证能力、历史库和端到端实测。源码基线与实际运行版本分别记录。第三方本地模型的字段不外推为背包文件字段，也不借用祈愿或成就的数据证明库存归属。Yae 为首选采集来源，经独立验收后才视为相应范围的权威本地观察。养成计算器仅作补充，须独立证明实际持有数量。其他第三方来源与背包交换暂缓。

2026-12-26 的源码复核采用以下基线。行号可在对应检出中用 `git show <提交>:<路径>` 复核。

- `SnapHutaoRemasteringProject/Snap.Hutao.Remastered` @ `4492c1e4ef71a4345fb964d612605af73c1f4c93`；同一目录下 `SnapHutaoRemasteringProject/Yae` @ `143b0827e017974491f8521799e0c267eab25a6f`（`AppVersionName=5.9.3`，`Yae.Lib` 项目版本 5.6.1）。
- `DaKang233/FufuLauncher` @ `3d32d3dc5be792b7bacec53b2bc7b6013e5df704`（现行 fork）；`FufuLauncher/FufuLauncher` @ `1f9e009bb0bd1e3134a608728b40019f5f5742fa`（旧仓；背包相关文件与 fork 逐字节相同）。历史注入 Backpack 以 `bcf0fc8d` 固定核心实现、以移除前最终提交 `da1bd01c^` = `7279a7016019232985a66509a10c53a383904c77` 固定全部行为，`da1bd01c` 移除。
- 独立版基线。旧适配器使用的 `YaeAchievement 5.9.3`（本机缓存 SHA-256 `3D76AD87…`）与胡桃本地库仅用于对照。现行 [Embedded Yae](../../eng/windows/EmbeddedYae/README.md) 以固定源码和依赖构建，随 Windows 包交付。

## Extended 实测

2026-12-27，Windows x64，国服官方客户端 `7.3.0`。经用户授权，从 Extended「背包物品」页选择「通过 Embedded Yae 同步」。每套构建使用独立目录和空白背包存档，未导入用户账号。Yae 遥测退出标志已存在。安装包在打包模式下忽略测试目录，因此首次采用与已安装 [Extended 2.1.6.0](https://github.com/SnapHutaoExtended/Snap.Hutao.Extended.Static/releases/tag/v2.1.6.0) 的 815 个运行文件逐一比对一致的发布目录副本。后续构建均未覆盖安装。全程未切换账号。

### 版本和输出

| 路径 | 核对结果 |
|---|---|
| [独立版 YaeAchievement 5.9.3](https://github.com/HolographicHat/Yae/releases/tag/5.9.3) | 重新取得的 EXE 为 15,650,304 字节，SHA-256 为 `3D76AD87D88E6F6FD4DD55C1CAB550EFB684DC19E145114549D317F9C1654316`，与 FC 固定值相符。[导出列表](https://github.com/HolographicHat/Yae/blob/5.9.3/YaeAchievement/src/Export.cs)中的本地目标 7 产出 UIAF 成就。5.3.0 和 5.8.0 源码中的库存 JSON 写入分别受 `DEBUG`、`DEBUG_EX` 控制。没有确认可用于发行版的库存文件目标。 |
| Extended 2.1.6.0 内嵌库 | 运行目录 `YaeAchievementLib.dll` 的版本为 `5.5.0.0`，产品提交 `04a8b973`，SHA-256 为 `03CA64C077E4A26BAFE7149FE587BD574C77F69AACEB5A3DF454B15FBFDA6AF3`。此次核对的是 Extended 随附版本。独立版 EXE、[NuGet 库](https://www.nuget.org/packages/Yae.Lib/5.5.0)和其他缓存 DLL 分别编号。 |
| [Extended 2.1.7.0](https://github.com/SnapHutaoExtended/Snap.Hutao.Extended.Static/releases/tag/v2.1.7.0) | 使用签名有效的 MSIX，文件 SHA-256 为 `B4FD4FBCBE578F45F33D0A90F7B043AE819A1ABB428658CEB1B5D077DE77E686`，与 GitHub 正式附件一致。未覆盖安装。另建独立目录，核对活动库指向测试目录。随附的内嵌库与 2.1.6.0 逐字节一致。 |
| 维护方测试构建 `client561` | 标题仍为 `2.1.7.0`。实测主程序集 SHA-256 为 `7CD422E8C22B2A731550F2603A0C81ADD8017AB5D23B1F78EB85D49A55C2CD68`。`YaeAchievementLib.dll` 产品版本 `5.6.1+143b0827`，SHA-256 为 `F8D2B54206B67B874B7A45D2DEEB699551D57C7057E26D437A01CDC861EBB635`。发布目录、测试运行目录和 [NuGet 包](https://www.nuget.org/packages/Yae.Lib/5.6.1)的 x64 DLL 一致。此次使用整套测试构建。 |
| 正式版背包页 | 本地 Extended 源码 `ef293cd04` 与主程序集标识的 `7997453d5` 在下列采集相关文件一致。`Service/Yae/YaeService.cs` 的 `GetPlayerStoreResultAsync` 返回内存对象 `PlayerStoreResult`，包括背包数据、可选角色数据和玩家属性。`Service/Backpack/BackpackService.cs` 经 `Service/Yae/PlayerStore/PlayerStoreParser.cs` 将结果交给本地背包存档。另一路养成计划使用内存 UIIF。两条路径都没有提供本次可直接验证的 FC 背包交换文件。 |
| 类型和缺失信息 | 材料读取 `ItemId` 和 `Material.count`，家具另取数量，武器和圣遗物按实例存储。玩家属性会派生额外货币行，未知类型也可能退回数量 1。存档行无法还原所有原始类型。顶层整数被跳过，结果未携带可核实的 `StoreType`、枚举终点、游戏角色身份或观察时刻。 |

### 库内零值的边界

Extended 的 `StoreData.proto` 对 `Material.count` 使用普通 `uint32`，生成的 `Material` 只有 `Count`，没有 `HasCount`。按 [Protobuf 字段存在性规则](https://protobuf.dev/programming-guides/field_presence/)，这个字段省略时读到的也是 0。核对工具可区分数据库缺行、已存 0 和已存正数。即使库中存了 0，也要有独立依据才能认定游戏明确给出了零持有量。

### 实际采集和游戏内对照

**测试构建 `client561` 配合 Yae.Lib 5.6.1 同步成功。** 以下时刻均为北京时间（UTC+08:00）。[九项材料和一项额外对照](../../eng/phase12/README.md#预先声明的范围)在读取数量前已固定，未根据返回结果更换。

| 核对项 | 结果与边界 |
|---|---|
| 采集 | 05:08:17.966 发起，05:08:18 国服进程启动。05:08:58 观察到库文件写入，05:09:04 确认游戏已经退出，Extended 提示物品同步成功、未取得装备角色。只有操作时间区间，不能用文件时刻填 `ObservedAt`。 |
| 角色 | 另获授权后 05:10:26 正常启动同一国服客户端，核对游戏内 UID 与指定天空岛角色相符，期间不换号、不领取或消耗，05:17:06 正常退出。此次核对发生在同步之后。采集存档本身没有 UID、服区或 FC 账号绑定，隔离库的登录用户和游戏账号表均为空。 |
| 材料 | 三种角色经验书、三种精锻矿、三种「自由」天赋书每项各一行正数，三项达到千级。游戏界面与隔离库 **9/9 数量一致**。精锻矿在游戏的「武器」页末尾，另六项在「养成道具」页。Extended 将九项都列在「养成道具」。以官方 Item ID 核对，分类位置不参与身份判断。 |
| 缺失对照 | `104104` 璀璨原钻缺行，游戏养成道具页也未见其明确数量。未证明零持有，不能用来验收真实零值。 |
| 数据构成 | 共 4,567 行、2,662 个不同物品编号。2,190 行无实例标识，按本机 CHS 目录核对为材料 1,418、家具 719、`BeyondItem` 5、目录未收录 48。无重复非实例编号，未发现类别与字段形态冲突。范围外未识别项单列。 |
| 装备 | 游戏页签显示 304 把武器、2,073 件圣遗物，与目录和实例数分别一致，2,377 个实例标识互异。各行 `EquippedAvatarId` 均为 `NULL`。本次只能核实总数，尚未验证逐件属性、装备角色或跨次实例稳定性。 |
| 冷重开 | 退出 Extended 后再打开同一隔离存档，全量比对背包存档与物品表各列，4,567 行无变化，SQLite 完整性和外键检查通过。重开前后 Extended 界面与存档的九项数量均相符。此项只验证来源存档。 |
| 反向对照 | 在同一隔离库上仅改变核对输入。一项错误、一项未填、尝试将缺行对照认作零时，核对工具均返回 1。负数和提前结束输入均返回 2。源表全列保持不变。 |

在 Extended 源码 `95e697cee1c24f0521e1633dca3b7b8321c58a66` 中，`BackpackRepository` 可在本轮缺少装备角色时保留同一存档、同一物品编号与实例标识的唯一旧归属。核对工具分列已存角色、未装备标记和未知。即使已有角色编号，也不能断言它来自本轮。装备所属角色与玩家游戏账号是两种不同身份。

### 早期构建与旧库对照

1. **在线请求**。北京时间 03:50:29、03:54:08 两次由 2.1.6.0 从空测试存档发起。获取国服版本配置时出现 HTTP 502，随后显示 `ArgumentNullException (fieldId)`。04:32:44 发现公开版本请求已恢复 HTTP 200 和 JSON。分别冷启动 2.1.6.0 和 2.1.7.0，在 04:33:50、04:36:38 再次发起，两版仍报告 `fieldId` 为空。四次均停在游戏启动前，两个测试库的背包表各有 0 行。服务恢复响应不能证明客户端已接受该版本的配置，也不能产生空背包事实。
2. **开发中构建**。用户允许使用维护方的 Extended 测试构建。另建空存档，核对宿主程序集 SHA-256 为 `56968E110755B1FB2EB578B96A010063EB987B2689D927164EA77237D64A348F`，其内嵌库与正式版相同。04:38:34 发起同步，随后国服游戏启动，约 04:40:21 观察到游戏退出、背包页提示「背包物品同步失败」。退出后 `backpack_items` 仍为空，未取得本次角色、材料或数量。该结果仅限此构建，现有证据不足以区分采集、解析或后续处理故障。
3. **已有背包数据**。在隔离副本中检查一个旧胡桃存档，共 4,697 行、2,574 个物品编号。交叉核对本机同套游戏元数据的 `Weapon.Id` 和 `Reliquary.Ids`，426 把武器和 2,141 件圣遗物均匹配，2,567 个实例标识互不重复。其余 2,130 行无实例标识，1,366 行匹配材料目录、714 行匹配家具目录、5 行匹配 `BeyondItem`、45 行未匹配。目录类别与字段形态冲突 0 行。没有将无实例行统一当成材料，也未据此断言版本、账号、全量或跨次实例稳定性。
4. **数量**。在读取结果前已固定[九项材料和额外对照](../../eng/phase12/README.md#预先声明的范围)。旧库中 8 项各有一条正数记录，其中 4 项达到千级。`104001` 和对照 `104104` 缺行，数量未知。另一个养成表中有 5 项重叠，3 项数量一致，无法确认同账号同一时刻，不补缺。将这八项及各一件装备放进独立的验证存档，Extended 的「养成道具」页 8/8 数量与副本一致，武器与圣遗物各显示一张卡片。合成样本中，0 和 1 均不显示数字，2 及以上才显示数量。界面空白不能证明为零。
5. **保护**。原胡桃库、Extended 正式库与待导入库的文件哈希在检查前后一致。只保留汇总和结构结论，未将账号标识、原始行、凭据或游戏响应写入报告和测试。

### P0 判定

**通过范围仅限[预定九项养成材料](../../eng/phase12/README.md#预先声明的范围)。** 前述 Extended 与游戏界面逐项核对，证明了同一角色当时的九项数量。Extended 的已有数据库不提供 FC 本次采集所需的观察边界，正式流程不读取该库。

### FC 内置 Yae 实测

在独立档案中从普通权限 WinUI 发起国服 7.3.0 采集。未选账号时不能开始。确认页展示目标档案、角色、UID、服区和客户端。关闭未启动游戏或助手，记录数仍为零。确认后只有随包助手提升权限，收到本次回复后写入 1 份快照，9 个 ID 均有明确数量。备份再导入另一隔离库后，账号、快照 ID、两种时刻、范围和逐项数量一致。此轮验证了 FC 的采集与保存，游戏内数量对照属于前一次 Extended 试验。

- **归属**由用户确认。助手没有回传 UID，FC 在提交前重验所选档案、账号和角色身份。玩家仍须核对实际登录角色。
- **时间**取 FC 读到本次同步结果时的带偏移本地时刻，首次入库时间另记。禁止以文件时间、重开或导入先后推断。
- **覆盖**按预定 ID 逐项判定。九项齐备才可计算同范围净变化。缺项不补零，部分范围仅显示双方明确列出的单项观测差。整包仓库类型、未持有项和所有物品的枚举终点仍无证明，不能外推至全背包。

## 1. 来源能力矩阵

| 来源 | 可访问类别 | 身份口径 | 数量 / 实例标识 | 分页终点 / 覆盖边界 | 观察时间 / 合法空值 | 当前状态与仓库证据 |
|---|---|---|---|---|---|---|
| 官方战绩 `character/list`、`character/detail` | 角色名单及**已装备**武器；国服详情另有已装备圣遗物。仓库当前国际服只读名单，不把国服详情验收外推至国际服。 | 所选 UID 与区服；角色、武器类型、圣遗物及套装用官方整数 `id`。 | 只可按已观测装备汇总；未证明可跨观察关联的仓库实例 ID。 | 国服按名单每批最多 32 个角色 ID；所有批次的返回 ID 集须分别匹配。读齐角色详情不等于读齐仓库。 | 保存本次采集时刻，不是获得时刻。可选集合缺失或 `null` 为未知，空数组与明确零值另存；`times: 0` 不是缺失命中次数。 | [角色历史规范](../specifications/CHARACTER_WEAPON_HISTORY_V1.md#米游社角色详情和-portable-20)及[官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)。既有国服验收非本轮实测，不外推到其他服区、权限或响应版本。 |
| 官方养成计算器 `sync/avatar/list` | 当前国服详情路径按需取得角色突破和计算器的天赋、武器、圣遗物附属证据；不覆盖战绩里的装备事实。 | 同一 UID、区服按角色 `id` 关联；附属装备的整数 `id` 不作为背包实例 ID。 | 现有响应模型无持有材料或全仓库数量字段。 | 校验唯一角色 ID；收到 `total` 后核对后续页一致、累计数匹配；没有 `total` 时读到短页。未读齐不使用该批补充证据。终点只针对计算器角色列表。 | 随角色观察保存独立证据；缺字段、`null` 或补充失败不填零，明确突破 0 保留。 | [官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)及[分页实现](../../src/FurinaChronicle.Infrastructure/HistoryDomains/Collecting/HoYoGameRecordCharacterWeaponSource.Ascension.cs#L41-L86)。源码已核对，不代表其他计算器入口的能力。 |
| 官方养成计算器 `v3/batch_compute` | 胡桃以角色和武器的养成需求调用计算器，为养成计划填充材料参考量；FufuLauncher 现行「我的背包」也以最大化养成需求调用；不是角色列表或仓库枚举接口。 | 请求绑定所选 UID、区服；`overall_consume` 按材料整数 `id`，不证明武器或圣遗物实例。Fufu 的 `avatar/list`、`weapon/list` 只带登录 Cookie、不带所选 UID，且不核验响应归属。 | 胡桃以 `num - lack_num` 替换选中计划库存；Fufu 对取回的角色固定 `1→90`、技能 `1→10`、每武器类别首把武器 `1→90` 后取 `OwnedCount = num - lack_num` 且只保留正数。两者都把需求投影当持有量：需求封顶、未需求条目不可见；`available_material`、`has_user_info`、`items` 均未被使用，语义待实测。 | 请求以养成目标生成需求，`overall_consume` 只含需求相关项；无分页、总数或上限校验，零持有、未需求与缺项不可区分；不能证明任何预先声明子范围读齐。Fufu 只取各列表第 1 页（`size=1000`）、不读 `total`、不翻页。 | 无已核实的观察时间字段；缺组、不带账号的响应和明确的 `lack_num: 0` 不能当成零库存。Fufu 的 `LastUpdateTime` 是本机缓存写入时刻，成功刷新与编辑目标都会重写，不是观察时间。 | [本地胡桃调用链](#胡桃重制版)与 [FufuLauncher 现行路径](#fufulauncher)均将其作为需求参考/投影。按 ADR 0041 仅作补充核验：须独立证明实际持有量及归属、时间、范围，不得以需求投影覆盖 Yae 已核实库存；尚未接入 Furina。 |
| 其他官方战绩 / 网页入口 | 本轮未证实能返回持有材料、未装备武器或未装备圣遗物清单的入口。旅行者札记证实的是收入流水，不是余额或库存。 | 背包身份未知。 | 背包数量及实例标识未知。 | 未证实可枚举的仓库范围或分页终点。 | 背包观察时点与合法空值未知。 | [札记采集范围](../architecture/DATA_ACQUISITION.md#旅行者札记)；有新入口时按 ADR 0032 分服区、权限和版本取证。 |
| **FC 内置 Yae** | [Windows 适配器](../../src/FurinaChronicle.Windows/Composition/WindowsYaeCollector.cs) 与[专用构建](../../eng/windows/EmbeddedYae/README.md)，5.9.3 源码及 Yae.Lib 5.6.1。背包与 UIAF 成就按用途分开请求。 | 用户确认的档案内游戏账号，来源不回传 UID。 | 仅约定的九个官方材料 ID 及持有数量。 | 单次请求、一次结果。校验请求、来源进程、载荷类型、长度和唯一 ID。读齐只覆盖预定九项。 | FC 接收新结果时记录。无法识别来源默认零与缺值，不作零值观察。 | 国服 7.3.0 实测九项读齐，见 [ADR 0042](../decisions/0042-confirmed-bag-capture-and-archive.md)。 |
| [Snap.Hutao.Extended 测试构建](#实际采集和游戏内对照) | Windows 国服 `7.3.0`，Yae.Lib `5.6.1`，经授权从背包页取得物品与装备。 | 本地 `ArchiveId`，无同次 UID、服区或 FC 账号绑定。 | 预先声明的 9 个材料 ID 各一行，游戏数量逐项一致。装备实例总数相符，归属未知。 | 背包表不含 `PACK` / `DEPOT` 或枚举终点。 | 可确定操作区间，无法由库恢复 `ObservedAt`。缺行不推断为零。已完成数量核对，未允许 FC 自动入库。 |
| Snap.Hutao.Remastered：内嵌 Yae | 仅 Windows 提权 + 开启 Island 时，由胡桃新启动游戏进程（`800×450` 窗口化）并注入通用 `Yae.Lib`；背包页订阅 `StoreCmdId`（另加 `AvatarCmdId`）与全部属性后刷新当前选中的本地背包档案；养成页另有只订阅 `StoreCmdId` 的材料路径。背包页按 detail 入库武器、圣遗物、材料、家具等，但本地元数据不识别的条目不显示；养成路径只消费 `Material` 条目并额外合成摩拉。 | 本地自由命名的档案桶（`BackpackArchive.InnerId`、`Name`、`IsSelected`）+ 整数 `ItemId`，名称只用于显示；档案、物品、`PlayerStoreResult` 与内存 UIIF 均无 UID、区服或游戏账号。启动前的当前用户/UID 与所选 `GameAccount` 只用于登录（非 Hoyolab 写注册表；Hoyolab 取 auth ticket；Bilibili 分支直接返回不校验），捕获后不核验实际登录身份；写入目标是 UI 当前选中的档案，不构成可证明的账号归属。 | 仅 `Material.count` 与 `Furniture.count` 真实读取；`Equip` 固定 `Count=1`，武器/圣遗物写入 `Guid`、等级、精炼/主词条等，但 `Guid` 仅对 Equip 写入，跨观察稳定性未证实；`BeyondMaterial`、`Facility`、`VirtualItem`、缺失/未知 detail 一律落为 `Count=1`，真实 count 被丢弃；材料/家具等 `Guid=0`；无去重。货币是属性推导：背包路径只加 6 种正数虚拟货币（201/202/203/204/206/207），养成路径无条件合成 202 摩拉（属性缺失时写入默认 0）；均为派生值，非包内原值。内存 UIIF `v1.0` 仅含 `material`/`equip`/`furniture`，无 `guid`、锁定、装备者等字段。 | 每个 cmdId 只接受第一个响应包：背包路径最多拿到一个 `StoreCmdId` 响应（另可有一个 Avatar 包），养成路径只拿一个 Store 响应；无分页、总数或 `WeightLimit` 校验。`StoreData.proto` 只有 `StoreType`（PACK=1/DEPOT=2）枚举而无 `PlayerStoreNotify` 消息；解析器丢弃全部顶层 varint，`StoreType`/`WeightLimit` 无业务引用、无落库字段，无法区分背包与仓库，也不证明两者都取到，范围不可声明确认。背包路径对非法 protobuf 或空列表保留旧档案，但非空且未知 detail 时仍以 `Count=1` 覆盖；养成路径对空列表/全未知 detail 仍返回非 null UIIF，会先删除项目全部 `inventory_items` 再插入（两次独立调用、非事务），清空旧库存。 | `BackpackArchive`、`BackpackItem`、`InventoryItem` 与对应建表 SQL 均无任何时间列；背包路径不构造 UIIF，也无生成时间。养成路径的 `export_timestamp` 只在内存 UIIF 中，是解析时 `UtcNow` 的 Unix 秒，不落盘、不导出、无偏移且未填 `export_app_version`，不能当观察时刻。解析后的 `Material.count=0` 无法区分省略与明示零，但缺项/空列表不等于 0；例外是养成路径属性缺失时仍写入 `202` 摩拉 `0`。各属性最后观察值不保证同一时刻，不能视为同一观察瞬间的余额。 | [本地胡桃与 Yae 源码](#胡桃重制版)证实采集协议、解析、整档案/整项目替换与内存 UIIF 形状；未发现用户可选背包/UIIF 文件导入导出、剪贴板或第三方入口（`GetPlayerStoreBytesAsync`、`UIIFInfo.CreateForExport`、`UIIF.IsCurrentVersionSupported` 均无调用；`BackpackArchivePickerDialog` 只列本地 SQLite 档案）。`STORE_DATA` 只是 Yae 独立 CLI 默认未启用的编译分支，不进入 `Yae.Lib`；胡桃内嵌为通用 `Yae.Lib` + 胡桃自有请求/服务端/解析器。本机二进制仅辅助确认安装版 `YaeAchievementLib.dll` 为通用转发器（5.5.0.0，哈希与 NuGet 5.5.0 DLL 不同）且安装版主程序集含刷新/解析代码标识，不证明运行成功。不满足 ADR 0032 准入，可作 Yae 路线反例与验证参照。 |
| Starward | [0.19.6 公开发行版](https://github.com/Scighost/Starward/releases/tag/0.19.6)；未证实有背包文件交换。 | 背包文件身份未证实。 | 背包文件数量和实例标识未证实。 | 祈愿文件与本地札记数据库均不能证明背包覆盖。 | 背包文件观察时间与合法空值未证实。 | 上游合并的 [#1903](https://github.com/Scighost/Starward/pull/1903)证实 UIGF v4.2 祈愿导入与导出；Furina 已有的札记数据库迁移不是上游公开背包交换。第三方来源与背包交换暂缓，仅留作调研。 |
| FufuLauncher 现行「我的背包」 | 现行 fork 与旧仓背包代码逐字节相同；仅 `ServerType=="cn"`（天空岛/世界树）的登录账号可刷新，OS 被拒。按所选角色显示 `overall_consume` 中 `num−lack_num>0` 的**需求投影**（材料），不是持有量或仓库枚举；不请求/消费未装备武器、圣遗物实例；可另设本地 `TargetCount` 目标，与计算需求无关。 | 缓存路径按所选角色 `region+game_uid`；仅 `batch_compute` 请求体显式带 `region`/`uid`，`avatar/list`、`weapon/list` 仅带登录 Cookie 且响应不核验归属。缓存 JSON 内无 UID、区服、登录账号或档案字段；同一 UID 在不同 Furina 档案副本之间不隔离，不能当 Furina 档案内账号身份。条目用整数 `Id`，无类别、正整数或去重校验。 | `OwnedCount = num−lack_num`（int，仅保留 >0），在 `num=需求量、lack_num=max(0, 需求−持有)` 假设下为 `min(持有, 需求)`：需求封顶的投影，不能当持有量或精确下界。`TargetCount` 是本地用户目标，同角色刷新按 `Id` 保留，条目不在新投影中即丢失；无稳定实例标识。 | 角色列表 `page=1,size=1000,is_all=true`，武器列表 `page=1,size=1000,weapon_levels=1..5`，均只取一页、不读 `total`、不翻页；跳过旅行者与无 `max_level>1` 技能的角色，每武器类别只取首把；目标固定 `1→90`、`1→10`、`1→90`。`overall_consume` 只含需求项，零持有/未需求/缺项不可区分，不证明任何子范围读齐，不能判 `Complete`；`retcode 0` + 空 `overall_consume` 会以 `Items:[]` 覆盖旧缓存并写新时间。 | `LastUpdateTime` 是本地 `DateTimeOffset.Now` 的缓存保存时刻：成功刷新或编辑 `TargetCount` 都会重写，加载/失败不改，写失败被空 catch 吞掉；无 TTL，有缓存不自动刷新；不是服务端时间或观察时间。失败/取消保留旧缓存；零/缺项不产生零。 | 现行 `InventoryWindow` 无背包文件导入/导出，只有内部 JSON 缓存；UIGF/UIAF 与背包无关。README 的“背包仓库：浏览武器、圣遗物与材料”与现行源码不符（历史 Backpack 已移除），不作能力证据。第三方来源暂缓，仅作需求投影反例与辅助核验，不进入首期验收；[Fufu 验证项](#fufulauncher-现行路径验证项)见下。 |
| FufuLauncher 历史 Backpack 注入（已移除） | `b84c8a65` 引入，`da1bd01c` 移除；提权启动帮助进程并注入仓库外 `modules/backpack.dll`（全历史、工作树与 Git 对象均无该 DLL/源码/构建步骤），经全局命名管道 `ky3-backpack` 接收 `weapon`/`artifact`/`material`/`prop` 四类事件；可显示武器、圣遗物、材料、食物、小道具、个人资产。仅 Windows x64 + 管理员提权 + 游戏本体；现行 HEAD 仅余 `--backpack-elevated-inject` 与启动注入残留死代码。 | 包、模型、DB 均无 UID、区服、登录账号或时间；`backpack.db` 为每 Windows 用户全局库（`AppPaths.DataDir/Backpack/backpack.db`），跨账号/跨区服/跨档案不隔离；`guid` 只作武器/圣遗物 DB 主键。 | `material.count`（ulong）、`prop.value`（long）；`weapon`/`artifact` 有 `guid` 实例键但未证实跨观察稳定；`material.name/category` 不参与显示/存储；无数值、唯一性或分类校验；缺项目录项在 UI 显示为 0。 | 无枚举总数、结束标记或覆盖声明；`weapon`/`artifact` 每包整表 `DELETE` 后插入（空数组清空全表）；`material`/`prop` 合并只增改、不删缺失行；`Task.Run` 解析后按调度应用，顺序不保证；首个被应用的事件即触发 `KillLaunchedGame`；无法证明读齐，跨会话/账号混合。 | 包与 DB 无时间；仅状态栏显示接收时 `DateTime.Now HH:mm:ss`；导出 `ExportedAt=DateTime.UtcNow` 是导出时刻；无 `ObservedAt`；缺项 UI 显示 0，不能区分未知与零。 | 移除前最终状态 `da1bd01c^`；`da1bd01c` 提交信息只有「移除Backpack」，无原因/Issue。`22bb2563` 窗口化时曾加入私有 `.json` 导入/导出（`BackpackExportSnapshot`，无版本/身份/范围/观察时间；导入只查非 null 即写库，清空武器/圣遗物并合并材料），随移除消失；不是标准格式，也不纳入 ADR 0041 首期。明确**不采纳、不接入、不恢复**。 |
| 社区格式 **GOOD**（Genshin Open Object Description） | 文档 v1 有角色、武器、圣遗物；v2 新增可选的 `materials`，v3 保留它。 | `MaterialKey`、武器 `key`、圣遗物 `setKey` 和 `slotKey` 等为社区键，不是官方 Item ID；包头 `source` 是生成工具，不是 UID 或服区。 | 文档的 `materials` 为 `MaterialKey → number`；装备是对象数组，可有内容相同的多条记录，标准未定义跨工具稳定的实例 ID。 | `format: "GOOD"`、数值 `version`、`source` 不声明分页或覆盖。文件读完不等于仓库读齐。 | 标准未声明观察时间。`location: ""` 表示该装备未装备；可选 `materials` 缺失或 `{}` 不证明零库存，`null` 不是文档声明的类型。 | [文档契约](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/page-doc/src/index.tsx)与 Optimizer 实际材料往返能力须分开核对，见下文。按 ADR 0041，GOOD 及其他第三方背包交换暂缓，不进入首期实现与验收；仅留作后续评审参考。 |

### 如何解读覆盖范围

- [ADR 0037](../decisions/0037-windows-third-party-import.md)定义的是 Furina 对指定领域的 SQLite 迁移能力。公开背包查看、私有数据库、本地同步和稳定的用户文件交换是不同能力；不能用前几项替代最后一项的证据。
- 需求满足量/投影（胡桃计算器的 `num - lack_num`、Fufu 的 `OwnedCount`）不是持有量证据；`available_material`、`has_user_info`、`items` 是否提供独立持有事实仍待授权响应核对。只有来源独立证明为实际持有量、账号与观察时间明确、且预先声明子范围已读齐，才可作为快照或差异依据。
- GOOD v3 仅扩充圣遗物字段：`totalRolls`、`astralMark`、`elixirCrafted`、`unactivatedSubstats` 及副词条的 `initialValue`；并未给文件增加全量声明、观察时间或实例 ID。核对的同一上游提交中，[运行时 GOOD Schema](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/good/src/schemas/good-format.ts)虽接受 `version` 1、2、3，却不承载 `materials`；[Optimizer 的实际导入导出](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/db/src/Database/ArtCharDatabase.ts)也未读写该组。不能由 GOOD 文档推断 Optimizer 能保真往返材料，也不能推断某个第三方一定会写入材料。
- 按声明范围判定：已证实且读齐的子范围可就该子范围判为 `Complete`，不能外推到全背包；已知只取得目标范围的子集为 `Partial`；目标范围或终点证据不足为 `Unknown`。区分缺项、`null`、空组和显式零；即使同一文件读完，也不能凭空补全范围或时刻。

## 2. 与现有 `FurinaChronicle.Core.Inventory` 的边界

现有[物品历史模型](../../src/FurinaChronicle.Core/Inventory/ItemHistoryModels.cs)已经承载了 **角色（`Character = 1`）** 和 **武器（`Weapon = 2`）** 的状态观察（见 [ADR 0016](../decisions/0016-character-weapon-observations-and-acquisitions.md)），并区分集合覆盖与条目字段覆盖。

- 已装备武器与圣遗物继续归属角色详情观察，**不能**上推为完整仓库。
- [背包快照](../../src/FurinaChronicle.Core/Inventory/BagMaterials.cs)独立承载可堆叠材料，使用官方物品 ID 并保留观察范围。
- 胡桃、Fufu 等第三方模型不直接映射为 FC 的账号归属或覆盖状态。FC 内置采集仅将本次确认后的新结果标为 `LocalCollector`。

## 3. 首批候选类别评估

| 候选类别 | 身份稳定性 | 比较复杂度 | 依赖实例 ID | 建议 |
|---|---|---|---|---|
| **堆叠材料（`Material`）** | 按官方整数 Item ID 计数。 | 低，要求同一档案内账号、类别和身份口径，时间有序。 | 否 | **已接入预定九项**，其他范围需独立验证。 |
| 全量武器（`Weapon`） | 中（类型 ID 稳定，但跨工具缺乏统一实例 ID） | 高（升级/精炼/消耗无法仅靠数量追踪） | 是（需区分同型号多把武器） | 列为 P2，后续在有可靠实例标识来源后再扩展；胡桃 `Guid`/Fufu 历史 `guid` 均未证明跨观察稳定，不据此解锁。 |
| 全量圣遗物（`Artifact`） | 低（副词条随机、无跨工具统一实例 ID） | 很高（等级、强化次数、锁定、装备归属） | 是 | 列为 P2，待有可靠来源后再评估。 |

## 4. 本地源码定位

以下位置按 Git 提交固定，路径相对对应检出的仓库根目录。可在检出中用 `git show <提交>:<路径>` 复核，不依赖已移除的远端链接。

### Yae（首选路线）

本地 `SnapHutaoRemasteringProject/Yae` 源码提交 `143b0827e017974491f8521799e0c267eab25a6f`（`AppVersionName="5.9.3"`、`AppVersionCode=254`；csproj `FileVersion/AssemblyVersion=5.9.0`；`Yae.Lib` 项目版本 5.6.1）。FC 旧适配器曾固定 5.9.3 发布包（大小 `15,650,304`、SHA-256 `3D76AD87D88E6F6FD4DD55C1CAB550EFB684DC19E145114549D317F9C1654316`），只读取 `uiaf-*.json`。本机缓存的 5.9.3 可执行文件哈希与该固定值一致；只读字符串核对未发现 `PlayerStoreNotify`、`store_raw_data.bin`、`store_data.json`（有 `PlayerPropNotify`、`YaeAchievementPipe`、`uiaf-`），与源码默认未启用 `STORE_DATA` 一致（Native AOT 可能裁剪名称，字符串只作辅助）。

- 独立 CLI 的 `PlayerStoreNotify.cs` 整文件位于 `#if STORE_DATA`，`NativeLibrary.cs` 的 Store 包订阅同样受该符号控制；受版本控制的 csproj、工作流与可见历史构建文件均未定义 `STORE_DATA`，独立 CLI 也没有库存导出目标：`store_data.json` 写入被注释，`Export.cs` 只有成就导出。即使手工启用，`PlayerPropNotify.OnFinish` 还要求 `!PUBLISH_AOT`，而默认发布为 AOT。
- `Yae.Lib` 与实际发布 5.9.3 二进制不包含库存解析器：它只是通用包/属性转发器，按请求的 cmdId 转发首个响应并把玩家属性更新推给宿主。胡桃内嵌路径使用这套通用转发器自行请求、解析；该路径不是 Yae 库存输出。
- 因此 Yae 为首选路线不等于现有 5.9.3 已可采集背包；合法可用版本、输出契约、账号绑定、观察时间与覆盖证据须按 [Yae 验证清单](#yae-验证清单)另行取证/确定。

```text
YaeAchievement/YaeAchievement.csproj:9–26                       TFM net11.0-windows；FileVersion 5.9.0；只定义 ENABLE_SENTRY；默认 PublishAot
YaeAchievement/src/GlobalVars.cs:26–32                          AppVersionName=5.9.3、AppVersionCode=254、PipeName、数据路径
YaeAchievement/src/Program.cs:20–51                             --game/--target/--capture；无库存输出目标
YaeAchievement/src/Export.cs:20–39,101–178                      仅成就导出；uiaf-*.json；无 store 输出
YaeAchievement/src/DataSource/NativeLibrary.cs:11–51            独立 CLI 管道服务端；STORE_DATA 下订阅 StoreCmdId；DoNotify
YaeAchievement/src/Parsers/PlayerStoreNotify.cs:1–64            整文件 #if STORE_DATA；顶层 varint 启发式；ItemList 追加；解析失败写 store_raw_data.bin 并退出
YaeAchievement/src/Parsers/PlayerPropNotify.cs:96–138          10 个货币/代币属性；OnFinish 追加 6 个虚拟货币（仅 STORE_DATA && !PUBLISH_AOT）
YaeAchievement/src/Utils.cs:269–275                             STORE_DATA 下调用 OnFinish；store_data.json 写入被注释
YaeAchievement/res/proto/StoreData.proto                        仅 StoreType/Item 等；无 PlayerStoreNotify 消息
YaeAchievementLib/src/Application.cs:77–88,173–177              Yae.Lib 仅转发请求的包/属性更新；OnUpdateNormalProp 无条件推送
YaeAchievementLib/src/Goshujin.cs:30–40,57–93,114–120            0x03/0x04/0xFA/0xFB 协议；收到 true 即取消订阅；无 protobuf 解析
YaeAchievementLib/YaeAchievementLib.csproj:21–33,44–54          Yae.Lib 5.6.1；仅 CsWin32/libMinHook；无 protobuf 依赖
```

### 胡桃重制版

本地 `SnapHutaoRemasteringProject/Snap.Hutao.Remastered`（另一份 `Snap.Hutao.Remastered` 检出为同一提交），源码提交 `4492c1e4ef71a4345fb964d612605af73c1f4c93`；集中包管理固定 `Yae.Lib` 5.5.0（`Directory.Packages.props:72`），本地 Yae 仓库的 Lib 源码为 5.6.1。

- **计算器 → 养成计划**：用计算器中的角色和武器目录与本地元数据生成需求，校验响应后只消费 `overall_consume`，按材料 ID 以 `num - lack_num` 替换选中计划的库存。`items`、`available_material`、`has_user_info` 虽有模型字段，但此处并未用它们建立持有量或覆盖证据。
- **内嵌 Yae → 背包档案**：胡桃新启动游戏（需提权 + `LaunchIsIslandEnabled`，默认 false）并注入通用 `Yae.Lib`，请求 `StoreCmdId`、`AvatarCmdId` 与全部 10 个属性；`StoreCmdId` 等来自远端 Feature `AchievementFieldId_{版本}` 配置。服务端对每个响应回 `true`，Lib 随即取消该 cmdId 订阅，故每个 cmdId 只收到首个包。解析后按 detail 转 `BackpackItem`，附加 6 种由属性最后值换算的正数虚拟货币（仅 `count > 0` 才写；缺失不写，不能证明余额为零），再在事务中整档案删除后插入选中档案。`StoreType`（PACK=1/DEPOT=2）在解析顶层 varint 时被丢弃，无法区分玩家背包与仓库，也无分页、总数或重量校验。非法 protobuf 或空列表时保留旧档案，但非空且未知 detail 仍以 `Count=1` 覆盖。无账号归属、无观察时间/导入时间。
- **内嵌 Yae → 养成计划**：只消费内存 UIIF `v1.0` 中 `material != null` 的条目（`itemId` + `material.count`），并**无条件**插入合成摩拉 `202`（`PlayerSCoin − PlayerWaitSubSCoin`，属性缺失时为 `0`）；随后先删除该项目全部 `inventory_items` 再插入，两步不在同一事务。空列表或全未知 detail 的合法解析结果也会清空旧库存。另一个「背包档案」入口只读胡桃本地 `backpack_items` 中 `Count > 0` 且 `IsInventoryItem()` 的材料，按 `ItemId` 汇总后替换计划库存，不是文件选择器。
- **用户文件入口**：未发现任何背包/UIIF 文件导入导出、剪贴板或第三方入口；UIIF 只是内存 DTO，`GetPlayerStoreBytesAsync`、`UIIFInfo.CreateForExport`、`UIIF.IsCurrentVersionSupported` 均无调用。本机安装版胡桃 `YaeAchievementLib.dll` 为 5.5.0.0、仅通用转发器符号，与 NuGet 5.5.0 DLL 哈希/大小不同（原因未核）；安装版主程序集含 `RefreshByEmbeddedYae`、`PlayerStoreParser`、`TryParseToBackpackItems` 等字符串。二进制只证明安装版含该功能代码标识，不证明运行成功或对应 4492c1e。

以下路径以 `src/Snap.Hutao.Remastered/Snap.Hutao.Remastered/` 为共同前缀：

```text
ApiEndpoints.csv:32                                          国服与国际服 v3/batch_compute 路由
Directory.Packages.props:72                                  固定 Yae.Lib 5.5.0（仓库根目录）
Service/Yae/YaeService.cs:97–171,174–231,233–317             养成内嵌 Yae、原始字节接口、背包内嵌 Yae 请求与结果
Core/LifeCycle/InterProcess/Yae/YaeNamedPipeServer.cs:18,91–175,177–216  管道协议；每个响应回 true；会话结束杀进程
Core/LifeCycle/InterProcess/Yae/YaeDataRequest.cs:8–15       请求的 PacketCmdIds/PlayerPropTypes；无范围或结束条件
Core/LifeCycle/InterProcess/Yae/InterestedPropType.cs:6–19   10 个货币/代币属性
Core/LifeCycle/InterProcess/Yae/YaeCommandKind.cs:6–16       0x03/0x04/0xFA/0xFB/0xFD/0xFE/0xFF 协议
Service/Game/Launching/Invoker/YaeLaunchExecutionInvoker.cs:14–30  内嵌 Yae 启动序列
Service/Game/Launching/GameProcessFactory.cs:53–71           新启动 800×450 游戏进程，可带 login_auth_ticket
Service/Game/Launching/Handler/LaunchExecutionYaeNamedPipeHandler.cs:31–77  提权 + Island 检查；注入 YaeMain；读取响应
Service/Game/Launching/Handler/LaunchExecutionGameIdentityHandler.cs:34–41,62–102  启动身份：注册表/Hoyolab ticket；Bilibili 不校验
Service/Feature/FeatureService.cs:26–29,31–55                AchievementFieldId_{版本} 远端配置，缓存 6 小时
Service/Yae/Achievement/NativeConfiguration.cs:6–19；TargetNativeConfiguration.cs:34–55  storeCmdId/avatarCmdId/methodRva
Service/Yae/PlayerStore/StoreData.proto:5–9,32–96             StoreType 枚举与 Item/Equip/…；无 PlayerStoreNotify 消息
Service/Yae/PlayerStore/PlayerStoreParser.cs:16–61,63–104,106–225  UIIF、TryParseToBackpackItems、映射与数量规则
Service/Yae/PlayerStore/PlayerStoreResult.cs:9–16             仅 StoreBytes/AvatarDataBytes/PropMap
Service/Yae/AvatarData/AvatarDataParser.cs:10–99              Avatar 包解析与 EquippedAvatarId（可选）
Service/Backpack/BackpackService.cs:47–70,85–110              背包刷新；6 种派生货币；整档案替换
Service/Backpack/BackpackRepository.cs:57–77                 Delete + AddRange + SaveChanges 事务替换
Service/Inventory/InventoryService.cs:69–102,110–171          档案→养成、计算器投影、内嵌 Yae 材料→养成（先删后插）
Service/Inventory/InventoryRepository.cs:20–28               Remove/Add 两个独立仓储调用
Model/InterChange/Inventory/UIIF.cs:9–33                      内存 UIIF v1.0；无序列化调用
Model/InterChange/Inventory/UIIFInfo.cs:11–49                 export_timestamp 等；内嵌构造不填版本
Model/InterChange/Inventory/UIIFItem.cs:8–40；UIIFItemDetail.cs:7–36  材料/装备/家具；Create(long?) 夹到 uint
Model/Entity/BackpackArchive.cs:11–25；BackpackItem.cs:9–46   本地档案桶与物品字段；无账号/时间/范围
Model/Entity/InventoryItem.cs:9–43                            计划库存；无账号/时间/来源
Core/Database/Schema/20260802042126_AddBackpack.sql:1–28       backpack_archives/backpack_items 建表
ViewModel/Backpack/BackpackViewModel.cs:247–289              检查提权后用内嵌 Yae 刷新选中档案
ViewModel/Cultivation/CultivationViewModel.cs:326–356,384–417 养成页内嵌 Yae 与背包档案两个入口
UI/Xaml/View/Page/BackpackPage.xaml:557–595                   背包页 CommandBar，仅档案/移除/刷新/评分，无导入导出
UI/Xaml/View/Page/CultivationPage.xaml:657–674                内嵌 Yae、背包档案、计算器三个入口
Web/Hoyolab/Takumi/Event/Calculate/{CalculateClient,BatchConsumption,Item}.cs  计算器请求/响应字段
ViewModel/Setting/SettingGachaLogViewModel.cs:53–70,125–142   UIGF 祈愿文件入口
ViewModel/Achievement/AchievementImporter.cs:72–91；AchievementViewModel.cs:223–248  UIAF 成就文件入口
```

### FufuLauncher

本地现行 fork `DaKang233/FufuLauncher` 源码提交 `3d32d3dc5be792b7bacec53b2bc7b6013e5df704`；旧仓 `FufuLauncher/FufuLauncher` 提交 `1f9e009bb0bd1e3134a608728b40019f5f5742fa`（fork 为其后代，多 28 个提交；`InventoryWindow`、`InventoryItemModel` 与旧仓逐字节相同，唯一相关偏移是 `ApiEndpoints.cs` 新增札记路由后计算器路由下移 5 行）。

- **现行「我的背包」**：仅 CN 登录账号（`ServerType=="cn"`，天空岛/世界树）可刷新。请求 `avatar/list {page:1,size:1000,is_all:true}`、`weapon/list {page:1,size:1000,weapon_levels:[1..5]}`，再以所有角色 `1→90`、可升级技能 `1→10`、每武器类别首把武器 `1→90` 构造 `batch_compute` 请求（跳过旅行者、无 `max_level>1` 技能的角色及武器类别例外）。只读取 `data.overall_consume[]` 的 `id`、`name`、`num`、`lack_num`、可选 `icon`，计算 `owned = num - lack_num`，仅保留 `owned > 0`；不读 `available_material`、`has_user_info`、`items` 或 `message`，只取列表第 1 页、不读 `total`、不翻页。
- **缓存与时间**：`<DataDir>/inventory_<region>_<uid>.json`；JSON 内无 UID、区服、账号或档案字段。`LastUpdateTime` 为本机 `DateTimeOffset.Now`：成功刷新或编辑 `TargetCount` 都会重写，加载/失败不改，写失败被空 `catch` 吞掉；无 TTL、有缓存不自动刷新。`retcode 0` + 空 `overall_consume` 会以 `Items:[]` 覆盖旧缓存并写新时间。`TargetCount` 为本地用户目标，同角色刷新按 `Id` 保留，条目不在新投影中即丢失。现行入口无背包文件导入/导出；UIGF/UIAF 属于祈愿/成就。
- **历史注入 Backpack（已移除，不采纳）**：`b84c8a65` 引入，`bcf0fc8d` 核心定稿，`22bb2563` 窗口化并新增私有 `.json` 导入/导出，`85ab66a8` 改注入参数，`da1bd01c` 移除全部；移除前最终状态为 `da1bd01c^`（`7279a701`）。`runas` 提权启动帮助进程，`CreateProcessW(CREATE_SUSPENDED)` + `VirtualAllocEx/WriteProcessMemory/CreateRemoteThread(LoadLibraryW)` 注入仓库外 `modules/backpack.dll`（全历史与 Git 对象中无该 DLL/源码/构建步骤）。全局命名管道 `ky3-backpack`：16 字节头（小端 `uint32` 长度 + 12 字节 ASCII 事件名）+ UTF-8 JSON；事件 `weapon`/`artifact`/`material`/`prop`，模型均无 UID/区服/账号/时间；`backpack.db` 为每 Windows 用户一个全局库（`weapons`/`artifacts` 整表删除重建，`materials`/`props` 合并只增改不删缺失）；首个被应用的事件即触发杀死启动的游戏进程。`22bb2563` 的私有导出为 `BackpackExportSnapshot { Weapons, Artifacts, MaterialCounts, MaterialProps, ExportedAt }`，`ExportedAt = UtcNow` 仅为导出时刻；导入只查非 null 即写库，无版本/身份/范围/时间且非原子。`da1bd01c` 提交信息只有「移除Backpack」，无原因或 Issue；后续旧仓与 fork 均未恢复。现行两端 HEAD 仍残留 `--backpack-elevated-inject` 与注入 helper 死代码，不应调用。README 的“背包仓库”宣传与现行源码不符。

```text
现行（fork 3d32d3dc 行号；旧仓 1f9e009b 的 InventoryWindow/Model 相同，ApiEndpoints 为 213–220、batch 为 219–220）：
FufuLauncher/Views/Windows/InventoryWindow.xaml:124–125,177–220,274–301   角色选择、投影卡、目标编辑
FufuLauncher/Models/Game/InventoryItemModel.cs:12–70                       Id/OwnedCount/TargetCount 与 LastUpdateTime 缓存模型
FufuLauncher/Views/Windows/InventoryWindow.xaml.cs:83–119,121–161,163–205,207–279  缓存、CN 检查、目标保留、请求构造与投影
FufuLauncher/Constants/ApiEndpoints.cs:218–225                            三条国服 calculate 路由
FufuLauncher/Views/Pages/ControlPanelPage.xaml.cs:73–77；Views/Pages/MainPage.Widgets.cs:84–88；Services/Mcp/McpToolInvoker.App.cs:32–43  打开 InventoryWindow
FufuLauncher/Services/Account/GameRoleService.cs:13–17,82–102              所选登录账号/角色/Cookie/ServerType
FufuLauncher/ViewModels/Gacha/GachaAnalysisViewModel.Uigf.cs:130–149,151–161  UIGF 祈愿文件入口（非背包）
FufuLauncher/Views/Windows/AchievementWindow.Uiaf.cs:127–151,309–334      UIAF 成就文件入口（非背包）

历史注入 Backpack（核心以 bcf0fc8d 固定，最终为 da1bd01c^ = 7279a701）：
FufuLauncher/Services/Backpack/Launch/GameLaunchService.cs:12–22,24–51,96–148
FufuLauncher/Services/Backpack/Launch/GameLaunchService.Inject.cs:12–44
FufuLauncher/Services/Backpack/Launch/GameLaunchService.Native.cs:29–83
FufuLauncher/Program.cs（da1bd01c^）:24–28；现行 HEAD 残留在 fork:26–32
FufuLauncher/Services/Backpack/PipeListenerService.cs:13–77               ky3-backpack 16 字节头协议
FufuLauncher/Models/Backpack/{MaterialBag,WeaponBag,ArtifactBag,PropBag}.cs:9–36  事件模型（无时间/账号）
FufuLauncher/Services/Backpack/Db/BackpackDbService*.cs:14–78            全局 backpack.db 四表与合并/替换
FufuLauncher/ViewModels/Backpack/BackpackViewModel.Packet.cs:18–124      事件解析、合并/清空、持久化、DataReceived
FufuLauncher/ViewModels/Backpack/BackpackViewModel.Rebuild.cs:11–75      缺失目录项显示 0、prop 映射
FufuLauncher/Services/Backpack/BackpackRuntimeService.cs:54–76,100–153   启停管道、LaunchAndSync、首包杀进程
FufuLauncher/Views/Model/BackpackWindow.xaml.cs（da1bd01c^）:167–234,285–292  私有 JSON 导入/导出、ExportedAt
FufuLauncher/Views/Model/BackpackWindow.xaml（da1bd01c^）:472–485         导入/导出按钮
```

## 5. 核对结论与后续前置条件

1. [Extended 测试构建](#实际采集和游戏内对照)验证九项数量。[FC 内置采集](#fc-内置-yae-实测)另行验证账号确认、本次新结果、观察时间和限定范围。下列取证项用于扩展范围或接入其他来源。
2. 官方养成计算器仅作补充：胡桃与 FufuLauncher 都把 `num - lack_num` 当作养成需求投影使用，不能据此认定实际持有量；只有独立验证实际持有量且归属、时间与范围明确的事实才可补充 Yae 未覆盖子范围，并保留独立来源；不得覆盖 Yae 已核实库存。FufuLauncher 现行路径仅作为需求投影反例与补充核验参照；其历史注入 Backpack 已移除、无源码/DLL、提权注入且无身份/时间/覆盖，明确不采纳。Starward、GOOD 及其他第三方背包交换暂缓，保留调研供后续评审。
3. 外部输入要区分生成工具、所属档案内账号、实际观察时刻（无证据则未知）、导入时刻、来源声明与已核实覆盖。缺项、空组或跨工具不匹配的身份都不能推断为数量归零或已消耗。只凭导入次序不能判定先后；需求变化会让投影变化，不能用作库存历史比较。
4. 待验项目
   - **Yae**。补查其他服区、游戏版本和真实零值。若扩展至完整分类，再按[Yae 验证清单](#yae-验证清单)核实仓库类型、枚举终点和覆盖。
   - **内嵌 Yae / 胡桃**：可作 Yae 路线的协议对照（通用 `Yae.Lib` 转发、首包确认、`StoreType` 丢失等），但当前不满足 ADR 0032 的 `Complete` 准入，不接入权威快照；若将来重新评估，须先补齐账号绑定、观察时刻与 PACK/DEPOT 范围/读齐证明。
   - **FufuLauncher**：现行仅按 F1–F6（见下文）核对 `num`/`lack_num`/`available_material`/`items`/`has_user_info` 语义与账号绑定；在证明实际持有事实前不得作持有量或差异依据。历史注入路径不启动、不复现、不接入。
   - **养成计算器**：将[养成计算器验证清单](#养成计算器验证清单)用于辅助核验，核对官方响应与已核实 Yae 观察（保持实际持有量不变、改变需求）；另确认不同服区、权限及版本，不把需求投影当成权威库存。
   - **后续暂缓项（不纳入首期验收）**：若将来重新评估 GOOD 材料导入，先构造 v2／v3 合成文件及 v1 不含材料对照；记录具体生产者、版本和往返是否保留材料。验证版本化 `MaterialKey` ↔ 官方 Item ID 映射（未映射项不猜身份）、显式零、缺失组、空映射、`null`、重复键和非法数量（负数、非整数、超出承载范围）。这是候选校验要求，不是声称 GOOD Schema 本身已拒绝这些值。
   - 观察、差值、去重及备份按 [ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md) 与 [ADR 0042](../decisions/0042-confirmed-bag-capture-and-archive.md) 执行。

### FufuLauncher 现行路径验证项

FufuLauncher 属暂缓的第三方来源，以下只用于将来重新评估其需求投影时的授权取证，不进入首期验收；历史注入 Backpack 不做实测、不复现。

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 同一账号，需求分别小于、等于和大于持有量 | 截获同构造请求（不改生产库），记录 `num`、`lack_num`、`available_material`、`items`、`has_user_info` 等字段是否存在及其值；改变需求后观察 `num − lack_num` 是否随需求变化 | 需求变化导致差值变化即确认是投影，不得用于快照/差异；`lack_num: 0` 不能推出持有量 |
| 响应是否存在独立持有字段 | 枚举响应字段路径、类型与可空性；检查 `available_material` 是否覆盖非需求类别、是否与游戏内持有一致；`has_user_info` 在无权限/未绑定时的取值 | 存在字段不等于已接入；无字段/无权限/空值不得判零，不得为现行路径写适配器 |
| 多角色账号与列表页 | 同一登录账号绑定多个 UID/区服时分别核对 `avatar/list`、`weapon/list` 返回集是否随所选角色变化（源码不带 UID）；`is_all=true` 是否包含未拥有/试用角色，是否有 `total`/截断 | 列表与所选角色不匹配或存在截断风险时，归属不能成立；不得写“全角色” |
| 零、缺项与空成功 | 对照游戏内 5–10 个不同类别材料（含不持有、未需求、大量堆叠）；检查是否出现零条目；验证 `retcode 0` + 空 `overall_consume` 是否覆盖旧缓存 | 缺项不可判零、未需求不可见；空成功覆盖旧缓存进一步证明不适合作为历史来源 |
| 服务端时间与错误/取消 | 记录响应时间/版本字段、权限失败、未登录、网络中断、关闭窗口时缓存与 `LastUpdateTime` 的变化 | `LastUpdateTime` 仅是本机写入时刻（编辑目标也会重写）；无服务端观察时间则 `ObservedAt` 未知 |

### Yae 验证清单

以下为取证用例，不是字段语义或输出契约已成立的声明。先固定合法版本、平台与授权账号；只记录脱敏字段、数值关系与结构，不记录账号标识、原始响应或凭据。

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 可用版本与输出入口 | 记录 FC 随附的 Yae 源码版本、依赖、目标与确认流程，核对发布包和结果类型。 | 禁止用独立版 UIAF、已有缓存或第三方存档代替本次背包采集。 |
| 账号归属 | 逐次核对所选账号与实际角色，分别测试切换账号、失效目标和不同服区。 | 用户未确认、目标失效或已知冲突时不得入库。没有来源 UID 时不得声称自动识别。 |
| 观察时刻 | 比较确认、收到有效结果和首次入库的带偏移时刻。 | 仅本次新结果采用 FC 读取时刻。来源历史缺失观察时刻时不反推。 |
| 声明范围 | 逐项核对九个材料 ID，覆盖重复、缺项、默认零等情况。扩大范围前核实仓库类型、条目总数与终点。 | 缺项不填零。九项读齐仅对这九项有效，不能声明整个仓库读齐。 |
| 异常、截断、重放 | 合成/受控输入覆盖空包、截断、结构漂移、未知 detail、重复/非法 ID、缺失或越界数量、多个 Store 包与首包确认、取消/超时/失败；同一有效输入重放与两次独立观察分别验证。 | 任何字段/结构不明或部分解析的批次整批拒绝并保留旧快照；不按零补齐、不跳过坏行、不覆盖旧数据；同账号同观察 ID 同内容重放为 NoOp，异内容冲突，独立观察不因数量相同而合并。 |
| 辅助计算器与 Yae 对照 | 保持游戏内持有不变，改变养成目标的需求量；对照 `num`、`lack_num`、`available_material`、`items`、`has_user_info` 的变化，确认 `num - lack_num` 是否随需求变化；同时比对已核实的 Yae 材料数量。 | 需求变化导致差值变化时不得作持有量；缺组、`null`、空数组与明确零分别保留含义；不得以计算器结果覆盖 Yae 已核实库存。 |
| 平台、版本与授权边界 | 记录 Windows 版本、游戏版本、服务区、是否提权/注入或独立运行、用户明确触发与取消、遥测退出设置；其他平台或未验证游戏版本不自动沿用。 | 未覆盖的平台/服区/版本逐项保留未验证；不得外推；不后台自动采集，不将凭据或原始包写入日志、文档或样本。 |

### 养成计算器验证清单

先固定少量候选 Item ID 和可验证的账号/服区，在用户授权下，保持游戏内持有量不变，改变养成目标的需求量。每次请求对照游戏内可见数量；只记录脱敏字段及数值关系，不记录账号标识、原始响应或凭据。国服与国际服分别执行。以下是辅助取证用例，不是字段语义已成立的声明：

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 同一材料，需求分别小于、等于和大于持有量 | `overall_consume` 中 `num` / `lack_num` 的变化；`num - lack_num` 是持有量还是最多满足多少需求，有无负缺口或其他哨兵值 | `lack_num: 0` 不能证明恰好持有 `num`；需求变化导致投影变化时，不用该投影比较库存历史 |
| 仅改变养成目标，一种已持有材料不再被需求 | `available_material` 是否仍含该 ID、数量是否与游戏内一致，是否包含不适用类别或存在输出上限；`items`/`has_user_info` 是否存在及语义 | 不把这类材料从快照中判成已消耗；缺组、`null`、空数组和明确零分别保留含义；不得把存在字段写成已接入 |
| 有明确需求但游戏内持有为零 | 是否存在这个 ID 的明确零证据，和未列出、不适用有何区别 | 只有真实字段契约能确认零；缺行、字段缺失或解析默认值均不能代替零 |
| 无用户信息的响应、出错或取消 | `has_user_info`、权限状态、空组、异常类型，以及字段缺失和拒绝提交时旧数据是否保留 | 不生成新观察或新的观察时间 |
| 合成异常：重复/非法 ID、缺少数值、非整数、负数、越界或 `lack_num > num` | 入库前须验证字段存在、身份唯一、数值范围与已确认的字段语义；差值运算不得截断或回绕 | 不按零补齐、跳过坏行或采用最后一项覆盖；未核实的值不进入背包快照 |
| 固定子范围包含多个材料，改变请求批次 | 响应是否明确绑定所选账号、是否有稳定枚举边界、跨批次是否可证明是同一观察 | 不按已返回 ID 事后缩小范围，也不把跨轮结果拼作读齐快照 |

**合成反例（不是官方字段实测）**：假设 `lack_num = max(0, 需求 - 持有)`。同一材料持有 8 份不变，需求为 5、9 时，`num - lack_num` 分别为 5、8。若把投影当持有量，会误报增加 3 份；需求 5、`lack_num: 0` 时也不能区分持有 5 份或 8 份。假设下，持有 0、需求 5 则有 `num: 5` 和 `lack_num: 5`；这与缺行或缺字段不同，尚须用真实字段契约确认。

若计算器只返回需求相关数量，应把它留在养成参考用途。只有另有明确持有数且归属、观察时刻与读齐边界均已验证，才作为独立补充事实，并按 ADR 0032 评审同范围事实契约；不得仅凭需求计算结果覆盖已核实 Yae 库存。
