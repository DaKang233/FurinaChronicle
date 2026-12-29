# 挑战观察历史与 Portable

状态：Accepted implementation；内部格式未发布

本规范依赖 ADR 0017、0024 和 0032。2026-12-17 修订采集与展示要求，实施进度见[字段核查](../development/OFFICIAL_API_FIELD_COVERAGE.md)。以下文件字段和版本继续按既有格式解释。

## 观察范围

期次身份由目标账号副本、稳定模式代码和官方期次 ID 构成。观察保存独立引用、规范内容指纹、周期（可空）、覆盖范围、来源、ObservedAt／FetchedAt 以及来源明确提供的子关卡事实时间。

一次刷新必须取齐采集时该期实际进度对应的全部适用战绩。可以保留多次进度不同的合格快照。首日只完成两间且这两间资料齐全，可以展示。只拿到最终满星数、缺少应有的逐间战绩，不能展示。未挑战、规则允许的免打、来源明确隐藏的可选统计和未知发生时间，分别按实际含义保留。

## 整期战绩判据

先按 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 完成全字段解析。对每个来源版本列明必要明细、合法空值、免打规则、可比总数与终止条件。将应有的关卡、幕次或分支集合与实际结果逐项核对，检查唯一性、必需内容和汇总一致性。只有相同口径的计数才能比较。不能仅以列表非空、长度相等、请求了详情或写有 `Complete` 放行。

| 模式 | 一轮中须核实的事实 | 不足以形成一期战绩的情形 |
|---|---|---|
| 深境螺旋 | 按期核对进度、楼层、间、星数和实际有战斗的各半场阵容、战斗详情。按适用期次规则识别免打与占位，核对可比星数、最深进度和结果。零星须有有效完成证据 | 有进度却只返回总星数，或缺少应有楼层、间、半场。不得要求每期都打到 12-3，也不能用战斗总次数推算间数 |
| 幻想真境剧诗 | 取详情，核对 `has_data`、适用版本的 `has_detail_data` 和 `stat`。按 `detail.detail_stat` 明示的独立进度或同一份总览核对 `detail.rounds_data` 的普通幕和圣牌挑战、出场角色、该幕适用的效果与结果。允许官方明确隐藏表现统计 | 有成绩但明示无详情、缺必要幕次或只有概要。普通幕和圣牌挑战可能同号，不能把最大幕号直接当数组长度 |
| 幽境危战 | 分别核对 `single` 和 `mp`。有成绩的每个分支须取齐适用的 `best`、`challenge`、关卡结果、强敌及队伍。明确单人无记录且联机战绩齐全时可展示联机战绩 | 只有增辉名单、只有最佳汇总、任一有成绩分支缺应有明细，或分支丢失且无法证明该版本允许省略。不能用联机数据补单人 |

未解锁和明确无战绩分别反馈，二者均跳过写入。危战两边均明确无战绩，附带增辉名单也不生成观察。标志与实际战绩冲突、必需标志缺失、期次不明、返回被截断或无法核实应有范围时，报告本轮失败。来源暂不提供必要详情时不降级展示。图片、公开期次配置和缓存失败可单独退化，它们不能补充玩家战绩证据。

新官方观察通过上述判据后，整期及相应楼层按各自范围声明 `Complete`。通关、满星、历年覆盖另行判断。历史和导入按单份已保存的业务证据复核，允许等价证据，保留原始声明、来源、身份和指纹。原范围无法对应整期或证明不足时保留归档，不补造字段或拼接多份观察。

### 各模式适配范围

- 深境螺旋按官方进度逐层、逐间核验。周期楼层从 9 开始，前置免打仅接受明确的 9、9-3、10、10-3。免打星数只计一次。仅免打标志为真且未提供免打终点时，须有 9-3 或 10-3 的最深进度。仅免打标志缺失时，须另有明确免打终点、对应的最深进度及明确为零的战斗和胜利次数。纯免打必须同时满足星数一致且无实战、无实际排行。免打层可只有楼层汇总。若另有重打记录，仍须核实其阵容和分半，不能再次加星。未实战的空位不能生成半场、发生时间或 12-3 完成节点。
- 幻想真境剧诗核对普通幕从 1 到最高幕连续、圣牌完成数和每幕阵容。圣牌与普通幕可共用幕号。[月谕模式的 12 位奖章列表](../decisions/0026-spiral-abyss-battle-details.md#月谕模式进行中的奖章核对2026-12-29)按普通幕号和圣牌序号核对，未挑战的位置只允许零占位。奖章列表长度不能用来推断实战场数或奖章总数。总览和详情的范围可不同，普通幕奖章合计按总览、逐幕结果按演出范围核对。两处的奖章、金币、声援和助演计数分别保留，禁止取最大或相加。
- 幽境危战依据[进行中战绩的判据](../decisions/0026-spiral-abyss-battle-details.md#深境螺旋和幽境危战进行中的战绩2026-12-29)分别核对单人、联机。有数据的分支接受一至三关。每关须有独立的正整数强敌 ID、强敌资料、非空阵容和正数秒数。逐关秒数之和须精确等于同一分支的官方正数总秒数，难度须明确，0 表示未评级。无数据分支须有明确标志。只有 `0/0`、缺关导致总秒数不符，或一支多出的秒数正好抵消另一支缺少的秒数，都拒绝整批提交。
- 程序可以按明确的官方期次指出本地尚无快照。赛程以外的历史及未观察到的行为由玩家判断，不能仅凭缺期或观察时间间隔断言未参与。

## 历史和当前视图

Portable 保存全部不可变观察。重复引用同内容为 NoOp，同引用不同内容为 Conflict；可信顺序证明的 A→B→A 保留第二个 A。迟到观察补充历史但不因导入时间成为当前最佳证据；同刻矛盾或缺少顺序证据使用结构化 Conflict／Ambiguous。

战绩查询在分组、计数、分页和选择最新快照之前统一筛选合格观察。合格范围内按可信顺序选取当前快照，摘要和详情须引用同一观察。切换期次时立即清空旧内容。本轮失败只可回看同一期上次合格快照，显式标出采集时间。无合格观察则不生成该期战绩、统计、Chronicle 节点或 AI 证据。可报告“缺少逐幕战绩”等原因，不能据此断定玩家未参与。

## 在线采集窗口

每次正式采集所选挑战模式时，检查官方当前可取得的本期和上期。深渊使用两个显式 period 请求；剧诗与危战读取响应中的两期期次，不仅取第一项。不据此承诺找回官方窗口外的历史，也不删除本地更早观察。

同一模式本期和上期共用 acquisition batch。先逐期校验再一次原子提交。核对请求范围和返回期次，来源明确只开放一期时按实际窗口处理。当前剧诗与危战正式接口没有可证实仅开放一期的标志，解锁后要求两份独立且不重叠的期次，包含明确无战绩的期次。不能把意外少一期解释为该期无成绩。全部跳过时保留各自原因。任一必要请求失败、任一期不合格、换期导致前后不一致或提交前取消时，整批不提交，不跨轮拼接。保留原有判重、抑制与撤销规则。

危战强敌机制的源 desc／tags 富文本原样保存；显示可以跳过空白占位，不能截断为第一段、丢失顺序或将显示文字回写为事实。旧快照缺字段仍为未知；重新采集得到的机制按正常新增观察规则处理，不静默回填旧快照。

## 可读导出

Markdown 战绩报告按账号、模式和期次列出合格观察、周期、来源、楼层／间、星数、实际完成时间和未知项。存在未纳入的存档时说明排除原因和数量。机器格式仍携带全部原始观察。不得用周期末或抓取时间填充 `OccurredAt`。

剧诗／危战按阶段展示分数、阵容、增益与敌人；未知完成时间保持未知；未支持模式仍受控拒绝。

深境螺旋以官方 `levels[].battles[].timestamp` 保存完成时刻。第 1～4 层每间为单场，有唯一第 1 场及有效 Unix 秒时使用该场时间。从第 5 层起，上下半均有唯一场次及有效 Unix 秒、且下半不早于上半时，保存下半时刻为该间的 `CompletedAt`，精确到秒。已有正星结果缺少可靠时间时保留该结果，时间为 Unknown。零星结果须有适用的全部场次、阵容和有效完成时间才纳入。剧诗使用官方 `rounds_data[].finish_time`，精确到秒。幽境危战在线观察的完成时刻为 Unknown，采集时间单独保存。旧观察保持原有内容，后续刷新按既有观察规则处理。

公开期次的敌方波次、数量、词缀、上下半异常和机关仅为展示元数据，不表示玩家实际击破或出战，也不补造完成时间或提升观察完整度。它们不进入本观察／Portable 格式；实现与缺失规则见 [挑战展示元数据](../architecture/CHALLENGE_DISPLAY_METADATA.md)。

## Portable 版本与深渊详情

深渊 `spiral_abyss_floors[].chambers[].battles` 可携带最多两场。单场间使用 `half = 1`，双半场间的 `half` 值 1／2 对应上／下半，同一间不允许重复场次。阵容来自官方 `battles[].avatars`，敌人来自对应场次的 `top_half_floor_monster`／`bottom_half_floor_monster`。缺失详情保持为空。有可靠时间的场次可单独保存时间，间的整体发生时间遵循上面的单场或双半场规则。

```json
{
  "half": 2,
  "completed_at": { "kind": 0, "start": null, "end": null, "precision": null },
  "participants": [{ "id": "10000089", "name": null, "icon_url": null, "level": 90, "rarity": 5 }],
  "enemies": [{ "name": "示例敌人", "level": 99, "icon_url": null }]
}
```

包含半场详情或官方统计的完整 Archive 使用挑战子数据集 `1.1`，并将该数据集标为必需。旧客户端会明确拒绝不能完整还原的 Archive。Archive 容器版本及不含上述详情的旧挑战子数据集 `1.0` 保持兼容。

- 机器契约见 [JSON Schema](schemas/challenge-history-v1.schema.json)。格式名 `furina-domain-history`，`dataset_kind = 2`，版本 `2.0` 保存深渊半场详情与官方统计，`2.1` 增加下述剧诗详情，`2.2` 增加危战／命座详情，2.3 增加剧诗结构化卡牌／祝福，2.4 增加整期战绩字段，2.5 增加剧诗独立详情进度。无这些详情的数据仍导出为 `1.1`，旧 `1.0`／`1.1` 可读，无需迁移。旧读取器接受未知次版本并会忽略新增字段，因此新增深渊详情使用新的主版本，以免旧客户端导入时静默丢失。
- `mode` 接受 `1` 深境螺旋、`2` 幻想真境剧诗、`3` 幽境危战；其他值拒绝。
- 观察可选携带 `stages`（阶段 ID、分数、完成时间、阵容、增益、敌人）、`difficulty`、`medal_count`；缺失按空值读取。
- Chronicle 完成节点仍只由 ADR 0019 的深境螺旋 12-3 规则产生；剧诗／危战不产生完成节点。
- Portable 保存全部不可变观察和 provenance，不保存本机 Undo、Tombstone、操作重试结果或派生“当前”视图。
- 同 ObservationId 同业务内容、同稳定来源记录重试及相邻可信时点同内容均为 NoOp；同来源不同内容或同可信时刻矛盾为 Conflict；可信 A→B→A 保留。
- Plan 与 Apply 使用同一判重语义；目标改变、指纹改变、未知顺序或 future major 均在提交前拒绝。父实体、观察、Receipt 和 ChangeSet 同事务。
- 资源上限与角色／武器数据集相同：单文件 10 MiB、最多 100,000 个观察；当前没有旧版 Migrator。

### 官方深渊统计

可选 `spiral_abyss_statistics` 与半场详情采用相同版本门槛。计数缺失为 null，不从已有楼层补齐。排行按官方顺序保存，`value` 为非负 64 位整数，不能截断为 32 位。此处是当期官方汇总，不宣称覆盖该账号历年记录，也不据此推断完成时间。不能附在非深渊模式上。

```json
{
  "total_battle_times": 17,
  "total_win_times": 12,
  "max_floor": "12-3",
  "total_stars": 34,
  "reveal_rank": [{"avatar_id": "10000089", "value": 12, "icon_url": null, "rarity": 5}],
  "defeat_rank": [],
  "damage_rank": [{"avatar_id": "10000089", "value": 3000000000, "icon_url": null, "rarity": 5}],
  "take_damage_rank": [],
  "normal_skill_rank": [],
  "energy_skill_rank": []
}
```

可实际读取并校验指纹的完整合成示例见 [challenge-history-v2-abyss-statistics.json](examples/challenge-history-v2-abyss-statistics.json)。

六个排行分别为出战、击破、最强一击、承伤、元素战技和元素爆发。SQLite 私有载荷、Portable、完整 Archive、内容判重、恢复摘要与 Markdown 均保留上述字段。恢复映射必须连同既有的 stages／difficulty／medal_count 处理，不能只保留楼层。旧观察不回填，Schema 保持 12。

## 剧诗完整详情（内部 2.1）

可选 `theater_statistics` 保存官方汇总和实际候补角色。字段为 `max_round_id`、`heraldry`、`coin_count`、`avatar_bonus_count`、`rent_count`、`tarot_finished_count`、`total_use_time`（秒）、`show_battle_stats`、`medal_rounds`、`backup_avatars`、`max_defeat`、`max_damage`、`max_take_damage`、`total_coins_consumed` 和 `shortest_avatars`。未知计数为空；数组缺失不宣称完整覆盖。

角色表现为 `{ "participant": { "id": "...", "name": null, "icon_url": null, "level": null, "rarity": 5 }, "value": "3000000000" }`。字符串值不截断为 Int32；采集边界规范化数值表示，官方明确的空串值表示零，缺字段保持 null。隐藏标记为 false 时 UI 和 Markdown 不展示角色表现，机器格式保留收到的字段与标记。

阵容／候补角色的可选 `origin` 为 1 自有、2 试用、3 助演；缺失为空，不能据此默认判断自有，未知代码拒绝。它只描述该次挑战中的角色来源，不创建角色仓库记录。阶段可选 `theater_round` 为 `{ "is_tarot": true, "tarot_serial_number": 1 }`；普通幕与塔罗标记缺失均保留原含义，不推断未知精度或时间。发生时间仍来自 finish_time。舞台仅在展示时按数字幕次排序，持久化稳定 StageId 不变。 新的官方采集适配为塔罗幕使用稳定组合键 `tarot:<round_id>:<tarot_serial_no>`（序号缺失为 `unknown`），避免与普通幕共用源幕号时冲突；普通幕仍为数字幕号，非塔罗的 -1 序号表示不适用。已有观察／导入的 StageId 不回写，详见 [ADR 0026](../decisions/0026-spiral-abyss-battle-details.md#剧诗官方幕次兼容修正2026-11-20)。

这些字段至少要求分类挑战 2.1 或 Archive 必需挑战子数据集 1.2（及其受支持后继版本）。旧 1.x／2.0 分类包以及 1.0／1.1 Archive 子数据集携带它们均受控拒绝。旧载荷与旧 1.x 数据不回填。仅含概要的旧观察可原样往返，不能据此展示整期战绩。

完整合成文件见 [challenge-history-v2-1-theater.json](examples/challenge-history-v2-1-theater.json)，其指纹由正式导出器生成并由兼容测试读取。

初始／特邀角色和准入元素来自版本化期次元数据，展示时明确标为“期次配置”；它们不进入玩家所有权或 OfficialApi 观察事实。此元数据缺失时降级，不伪造角色名单。

公开发布仍需 Windows↔Android 文件语义往返；在此之前属于内部支持格式。

## 幽境危战详情（内部 2.2）

单人关卡仍为 stages；multiplayer_stages 为同一次观察中独立的联机关卡集合，各自按 StageId 判重，不相互合并。旧 StageId 不重写。单人／多人每关均保存阵容、敌人和耗时；官方没有给出完成时间时 CompletedAt 为 Unknown，不能从成绩、期次或抓取时间推导。

新增可选 stygian_statistics：

- single_player／multiplayer：has_data、difficulty、seconds（官方最佳总成绩）、icon_url。分支对象缺失或为空表示未知，不推断 false。明确 has_data=false 时不保存默认占位成绩，也不能同时有该分支关卡。
- bling_avatars：participant、可空 is_plus、可空 element。增辉／上榜信息不表示玩家持有角色，不生成仓库事实。

阶段可选 stygian_details 保存 monster_id、monster_descriptions、monster_tags（type／description）和 best_avatars（participant／value／type）。怪物描述保留来源文本，UI 可消除已知颜色标记以便阅读。角色表现值为非负 Int64；官方字段 dps 的类型 1 为最强一击，2 为最高总伤害，不将其解释为每秒伤害。未知非负指标代码保留并明确显示未知。缺失值为空，不补零。

participant.constellation 为可空 0～6，明确 0 命和未知不可混同；这里只描述该关卡的角色。观察的既有 Difficulty 是单人难度的兼容投影：有官方单人总览难度时保持一致，矛盾拒绝；没有单人数据时不能把联机难度写入它。UI 分别显示两类难度／总成绩，不以各关求和或最小值替代官方汇总。

这些字段只由分类挑战 2.2／Archive 必需挑战子数据集 1.3 及其受支持后继版本承载。仅旧字段继续使用原最低版本，未知未来次版本以及旧版本冒称新字段均拒绝。仅联机结果按上文整期判据验证，增辉信息不能单独形成战绩。新增私有可选字段为空时不改变旧载荷，嵌入剧诗统计的旧角色 JSON 保留其 null 字段和顺序，未知命座不额外写出。

同一观察 ID 的联机成绩或关卡差异是冲突，不能被 Preview 误判 Skip；新可信抓取的相邻业务内容变化按既有规则形成新观察。单人／联机数据在同一原子提交、可移植映射、恢复摘要和可读导出中处理。

完整合成示例见 [challenge-history-v2-2-stygian.json](examples/challenge-history-v2-2-stygian.json)。该格式仍属内部支持，尚未完成真实账号及跨端新增字段验收。


## 剧诗结构化卡牌与祝福（内部 2.3）

theater_round 可选增加：

- buff_details：按来源顺序保留的列表。kind 为 choice_card、buff 或 splendour；必需 name。其余 source_id（非负整数）、description、icon_url、level（非负整数）、is_enhanced、effects 可空／缺失；未知标量不补默认值。effects 表示本次保存到的效果文字，缺失／空均规范化为空列表，不承诺完整效果目录，原顺序保留。
- buff_summary：来源的辉彩祝福总览文字，可空。缺少结构化内容时不写扩展属性。

来源 ID 仅在官方提供时保留；不为辉彩祝福生成伪 ID，也不使用名称或列表序号作为全局事实身份。同名卡牌不能因此合并。is_enhanced=false 与未知不同；缺图标仍能读取全部文本。已有 stages[].buffs 兼容文本继续保留，旧观察不补回已经丢失的来源字段。结构化内容的变化沿用相邻观察判重，单独抓取时间变化不产生新观察。

新增字段最低需要分类挑战 2.3、Archive 必需挑战子数据集 1.4。其他包保持原最低版本；冒称旧版本和未知未来版本在写入前拒绝。私有 Schema 仍为 12；新增属性缺失时旧 payload 和内容哈希不变。Portable Wire 显式映射类别字符串，不能直接序列化 SQLite Row。完整合成示例见 [challenge-history-v2-3-theater-buffs.json](examples/challenge-history-v2-3-theater-buffs.json)。

显示层去掉官方已知颜色／加粗／尺寸等样式标记并解码换行，保留内容；不会反写原始描述。图标使用既有受信任公共图片缓存，图片失败不阻塞文字。发生时间继续取官方 finish_time（秒），上述字段不改变完成规则或 Chronicle 节点。

以上为 2.3 的历史实施边界。ADR 0026 记录当时的兼容范围。

## 整期战绩字段（内部 2.4）

新增事实使用分类挑战 2.4、完整 Archive 必需挑战子数据集 1.5。版本按实际出现的字段选择，外层 Archive 版本保持不变。[分类示例](examples/challenge-history-v2-4-season-details.json)与 [Archive 示例](examples/ARCHIVE_V1_PROPOSED_EXAMPLES.md)分别演示两种封装。

| 路径 | 含义 |
|---|---|
| `spiral_abyss_statistics.is_just_skipped_floor / skipped_floor` | 仅有免打进度的标志及免打终点。零占位与实际免打分别处理 |
| `spiral_abyss_floors[].details` | 保存楼层解锁状态、结算秒数及本地日历、共用与上下半地脉异常。零秒是占位，不显示为 1970 年 |
| `chambers[].battles[].settle_date_time` | 来源无时区的结算日历字符串，不能代作确切完成时刻 |
| 各类参战、候补与统计角色的 `element` | 角色在本次战绩中的来源元素。危战增辉外层已有的同名字段沿用旧契约 |
| `theater_statistics.detail_counters` | `medal_count / coin_count / avatar_bonus_count / rent_count`，详情独立计数，零与未知分开 |
| `theater_round.splendour_total_level` 与 `buff_details[].effect_details` | 祝福总等级和按来源顺序保留的效果名称、图标、说明与引用列表。原有 `effects` 文字兼容保留 |
| 单人和联机 `stygian_details.stage_name` | 官方关卡显示名。新观察的 `stage_id` 使用当期分支内的十进制 `monster_id`，旧观察的键保持不变 |

### 读取和迁移

私有 SQLite Schema 保持 12。现有可选 JSON 载荷按字段演进，缺失的新属性不写出。旧库无需批量改行，旧包按原版本解码，不回填、重算或替换原观察。写出时按所有嵌套事实确定最低版本，读入时由分类包的 `SupportsVersion` 与 Archive 的 `ArchivePackageReader` 检查载荷是否越级。冒称低版或未知的 2.x 次版本及不支持的必需子数据集在应用前拒绝。旧应用直接降级打开新私有库不在兼容承诺内。

展示与机器迁移分别处理。旧数据只有通过同一份战绩的独立复核才能出现在战绩页和派生结果中。投影版本升至 2，旧 Chronicle 缓存按需重建。实测范围见[挑战 P0 验收](../development/CHALLENGE_SEASON_ACCEPTANCE.md)。

## 剧诗独立详情进度（内部 2.5）

官方同一次响应的总览和逐幕记录可以对应不同演出。两组进度、徽记或奖章位置不同，且详情明确给出自己的最高幕和圣牌数时，按 [ADR 0026](../decisions/0026-spiral-abyss-battle-details.md#剧诗总览和逐幕演出分别核对2026-12-29)独立复核。两组数据属于同一观察。不得选成绩更高的一组代替另一组，也不得跨次拼接。

| 字段 | 含义 |
|---|---|
| 观察的 `difficulty / medal_count` 与 `theater_statistics.max_round_id / tarot_finished_count / heraldry / medal_rounds` | 仍为总览的难度、普通幕奖章数、最高幕、圣牌完成数、徽记、已知获奖普通幕号 |
| `theater_statistics.overview_medal_flags` | 仅在独立进度下按来源顺序保存总览 0/1 标记。值为 1 的总数包含圣牌奖章。紧凑列表若无法区分普通幕与圣牌的位置，只核对总数范围，不猜测幕号。缺少列表时不得从另一场演出推断总览圣牌获奖数 |
| `theater_statistics.detail_progress` | 对应逐幕记录的 `max_round_id` 为正整数，`tarot_finished_count` 为非负整数，两者必需。`difficulty / heraldry` 可空。详情的四个计数仍归 `detail_counters` |
| `detail_progress.medal_stage_ids` | 逐一核对详情奖章标记后，按同一观察的关卡键保存所有获奖关卡，包含圣牌。无标记列表时为未知，明确没有获奖关卡时为空数组。重开后按集合复核，避免受关卡排序影响 |

只在出现独立进度时写出分类挑战 2.5 和必需挑战子数据集 1.6。见[最小示例](examples/challenge-history-v2-5-minimum.json)、[含圣牌和逐幕详情的示例](examples/challenge-history-v2-5-theater-progress.json)和[完整备份描述符](examples/ARCHIVE_V1_PROPOSED_EXAMPLES.md#c03-挑战子数据集-16)。分类和 Archive 读取器共用 `TheaterStatisticsWire.ToDomain` 映射。旧版缺少新增字段时迁移为空，沿用原有的同范围复核。字段为空时不写出，原观察键、内容指纹及原始范围不变。带新字段却声明较低版本的包在应用前拒绝。主库 Schema 17 和外层 Archive 1.5 不变。
