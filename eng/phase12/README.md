# 背包材料核对工具

Windows 应用直接使用随包交付的 [Embedded Yae](../windows/EmbeddedYae/README.md)，无需胡桃或本工具。本工具用于 [Phase 12 P0](../../docs/project/PHASE_12_PLAN.md) 的离线检查。工具仅核对指定的胡桃背包存档，不会启动游戏、联系服务、导入 FC 档案或生成背包快照。实测记录和放行条件见[来源矩阵](../../docs/development/INVENTORY_SOURCE_MATRIX.md#extended-实测)。

这里的九项是首期离线核对样本。FC 正式采集路径已扩展为本次返回的全部物品，见[完整采集验收](../../docs/development/PHASE_12_INVENTORY_ACCEPTANCE.md#全部物品验收)。

## 预先声明的范围

| 官方 Item ID | 游戏中的材料 |
|---|---|
| 104001、104002、104003 | 流浪者的经验、冒险家的经验、大英雄的经验 |
| 104011、104012、104013 | 精锻用杂矿、精锻用良矿、精锻用魔矿 |
| 104301、104302、104303 | 「自由」的教导、指引、哲学 |
| 104104 | 璀璨原钻，额外对照缺行和明确零，不计入上面九项 |

核对前固定这九项。保留大堆叠、当前无养成需求和未持有的观察证据，不根据结果更换样本。

国服客户端 `7.3.0` 中，精锻矿在「武器」页末尾，经验书和天赋书在「养成道具」。Extended 将这九项都列在「养成道具」。按表中 ID 对照，不以页签或界面顺序匹配。游戏页签的武器和圣遗物总数可以额外核对实例数。

## 本机复核

仅在用户授权后使用真实数据。创建只含一个背包存档的独立测试目录，核对本次游戏内实际登录的角色与服区，保持材料数量不变。记录本次开始和结束时刻及偏移，并单独确认数据实际观察时间的依据。

```powershell
$project = 'eng/phase12/FurinaChronicle.Phase12Probe'
dotnet run -c Release --project $project -- '<隔离目录>\Userdata.db'
dotnet run -c Release --project $project -- '<隔离目录>\Userdata.db' --catalog '<元数据目录>\Genshin\CHS' --compare
dotnet test src/FurinaChronicle.Tests -c Release --filter 'FullyQualifiedName~BackpackInspectionTests'
```

默认只报告结构、数量是否存在和缺项。加 `--compare` 后按上表顺序逐行输入同时期的游戏内数量，最后一行为额外对照。缺行、未显示、看不清均留空。仅在游戏明确给出零时输入 `0`。在无录屏和无终端日志的本地会话中操作，不把数量放在命令行。工具不打印数量、档案名、实例标识或账号。

`--catalog` 和 `--compare` 可独立使用。前者从指定的同版胡桃元数据目录读取 `Material.json`、`Furniture.json`、`Weapon.json`、`Reliquary.json` 和 `BeyondItem.json`。按整数 `Id` 匹配，圣遗物使用 `Ids` 中的所有编号。样本必须全部在材料目录中。范围外未收录条目单独计数，不推测类别。

| 退出码 | 含义 |
|---|---|
| 0 | 九项均有数量。比较模式还要求九项全部相符，且已输入的额外对照相符。 |
| 1 | 至少一项缺失、未完成要求的对照、数量不符，或行的字段与目录类别不符。 |
| 2 | 读取失败、存档数量不为一、结果为空、行归属或字段异常、实例重复、目录编号重复或无效、对照输入不合法等。 |

读取复用 FC 第三方导入的临时副本和 WAL 一致性检查。只查询副本的 `backpack_archives` 和 `backpack_items`。无实例行包含材料、家具和其他条目。非零实例按是否带主词条区分两种装备形态，正式类别仍须用游戏元数据核实。工具不读取养成计划填补缺失项。

有装备时另报 `EquippedAvatarId` 的存储状态。正整数表示存有角色编号，0 表示库内标记未装备，`NULL` 表示未知。旧表缺少该列时单独提示。Extended 在某些刷新中会沿用旧的装备归属，故这里只统计库内状态。该字段不能标识玩家账号。

**退出码 0 只涵盖表中列出的检查。** [库存表中的零](../../docs/development/INVENTORY_SOURCE_MATRIX.md#库内零值的边界)可能来自解析器默认值。背包存档的自由名称、当前选择和文件时间都不能证明实际登录角色、观察时刻或完整范围。FC 依照 [ADR 0042](../../docs/decisions/0042-confirmed-bag-capture-and-archive.md) 仅接收用户确认账号后由随包组件交付的新结果。该工具的输出不用于入库。
