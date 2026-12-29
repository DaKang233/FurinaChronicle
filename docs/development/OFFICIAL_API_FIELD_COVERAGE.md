# 官方 API 字段覆盖、整期战绩与实施差距

2026-12-17 复核，FurinaChronicle 基线 `master / 6d7bd94` 及本地工作区。契约见 [ADR 0032](../decisions/0032-official-api-record-completeness.md)。本次查阅官方战绩前端、既有脱敏验收记录、采集代码和三个参考项目，并用国服三类挑战近两期真实响应验证新读取器。下文只记录结构和分支覆盖。

## 官方接口能提供哪些证据

米游社和 HoYoLAB 的公开前端可核对入口、请求意图及显示条件。应用接口与网页路径可能不同。下表采用仓库适配器使用的路径末段。正式字段表仍须按国服／海外服、本人权限、响应版本逐一核对脱敏样例。[米游社战绩入口](https://webstatic.mihoyo.com/app/community-game-records/index.html) · [HoYoLAB 战绩入口](https://act.hoyolab.com/app/community-game-records-sea/index.html)

| 入口 | 查到的信号 | 采集与持久化需要验证的内容 |
|---|---|---|
| `spiralAbyss` | `schedule_type=1/2` 分别读取本期、上期。页面区分解锁、进度与楼层、间、战斗列表 | 核对账号、实际期次、最高进度与应有战绩，区分免打、占位、已打但缺半场和仅缺时间。最高进度无法还原阵容。[官方深渊页面逻辑](https://act.hoyolab.com/app/community-game-records-sea/r_pc_ys_abyss_b6a60137.js) |
| `role_combat` | 米游社概览可请求 `need_detail=false`，详情请求使用 `true`。前端用 `has_detail_data` 判断详情入口，详情读取 `detail.rounds_data` 和表现显示开关 | 分别核对 `has_data`、`has_detail_data`、实际幕次和 `stat`。只有概览时拒绝保存新战绩。[米游社概览](https://webstatic.mihoyo.com/app/community-game-records/bundle_028bbc9a1dc69fb80a46.js) · [HoYoLAB 剧诗详情](https://act.hoyolab.com/app/community-game-records-sea/r_pc_ys_role_combat_1efcd603.js) |
| `hard_challenge` | 详情请求带 `need_detail=true`。单人、联机各有 `has_data`、`best` 和 `challenge`，另有 `blings` | 逐支判断是否有战绩及是否读齐，核对缺失分支、空对象与明确无成绩的差异。只有增辉名单时不能生成个人战绩。[官方危战页面逻辑](https://act.hoyolab.com/app/community-game-records-sea/r_pc_ys_hard_challenge~r_pc_ys_index_44f5d730.js) |
| `character/list`、`character/detail`、`sync/avatar/list` | 既有国服验收重开后 85 个角色都有详情，83 个返回命座集合，71 个有圣遗物副词条命中次数 | 名单和详情须按 ID 逐批匹配。不能要求每个角色都有每个可选集合。独立计算器分页成功后补充突破证据。[角色验收](CHARACTER_DETAILS_ACCEPTANCE.md) |
| `getGachaLog` | 官方帮助说明游戏记录有可查询窗口和更新延迟，角色活动池还存在共享保底 | 分别验证每个接口池的账号、分页、停止原因和已有记录衔接，再在共享保底池判断目标区间。游戏内说明不能替代各区服分页契约，不能把天数硬编码成连续性证明。[HoYoverse 帮助中心](https://support.hoyoverse.com/hc/en-us/articles/50333940684953-How-does-the-Wish-guarantee-system-work) |

项目已有[三模式双期真实只读记录](../project/WINUI_GACHA_CHALLENGE_ALIGNMENT.md#2026-11-20-强敌说明与双期采集)，证明当时可取得两期。本轮新增的分支验收见[已核对的入口](#已核对的入口)。页面脚本按核查时的构建引用，资源轮换后从入口重新定位。

Phase 12 另行调研的养成计算器 `v3/batch_compute` 不同于这里的 `sync/avatar/list`；批量计算的材料字段与持有量待对照，不计入已验收字段。见[背包来源矩阵](INVENTORY_SOURCE_MATRIX.md#养成计算器验证清单)。

## 参考实现与取舍

- **胡桃重制版**分别建模剧诗的两个标志，按期保存类型化对象。危战在单人、联机均无数据时跳过。可借鉴分支校验和单份详情离线回看。Furina 保留每次内容变化的观察。历史参考在本地 `Snap.Hutao.Remastered` 提交 `b0fa7ce2141abc31fb7e3ae2b65951e0ab40153a`；以 `src/Snap.Hutao.Remastered/Snap.Hutao.Remastered/` 为基准：`Web/Hoyolab/Takumi/GameRecord/RoleCombat/RoleCombatData.cs:8`、`Model/Entity/Configuration/RoleCombatEntryConfiguration.cs:13`、`Service/HardChallenge/HardChallengeService.cs:96`。
- **Starward** 把同一期的摘要列和详情放在同一事务中保存，同一 UID 与期次采用替换策略。Furina 从同一不可变观察生成摘要与详情，按档案内副本隔离。抽卡增量遇到已有 ID 仅作为停止取数的线索，跨池最大 ID 不能证明各池均连续。[剧诗模型](https://github.com/Scighost/Starward/blob/ae5fcf9759289d86950ec486cf0daeb9a73616cc/src/Starward.Core/GameRecord/Genshin/ImaginariumTheater/ImaginariumTheaterInfo.cs#L51) · [战绩读写](https://github.com/Scighost/Starward/blob/ae5fcf9759289d86950ec486cf0daeb9a73616cc/src/Starward/Features/GameRecord/Genshin/GameRecordGenshinService.cs#L293) · [增量查询](https://github.com/Scighost/Starward/blob/ae5fcf9759289d86950ec486cf0daeb9a73616cc/src/Starward/Features/Gacha/GachaLogService.cs#L138)
- **FufuLauncher** 主动请求战绩详情，区分剧诗有记录和有详情，可退回概要展示，并按 UID、模式和期次更新缓存。Furina 只接纳能完整回看的战绩。抽卡可借鉴严格模式先校验身份与列表，再判断空页和增量边界，另外须检测反序列化默认值掩盖的缺字段。历史参考在本地 `FufuLauncher` 提交 `bb490745348f984ae3b2e4a82dd5396b114ed7c7`；以 `FufuLauncher/` 为基准：`Services/CycleChallenge/GameRecordApiClient.cs:66`、`Models/CycleChallenge/Mapping/RoleCombatMapper.cs:48`、`Data/Repositories/CycleChallengeRepository.cs:98`、`Services/Gacha/GachaService.cs:212`。

## 三类挑战的响应字段与去向

三个读取器以 2 MiB 为单次响应上限。成功响应使用 `ChallengeResponseJson.Options` 逐层解析，允许十进制整数以字符串传输，拒绝未知属性、重复键及类型不匹配。下表均用接口原字段名。可选计数缺失或 null 时保持未知，已知零值按字段语义处理。可选列表为空只表示此处无条目，不能替代必需战绩。

对已解锁的正式刷新，深渊按两个请求分别核对期次，再检查返回的期次 ID 与周期是否冲突。剧诗与危战按响应中的期次数核对双期窗口，明确无成绩的期次也参与计数。只返回一份合格战绩时，须能证明另一段无战绩。只有空数组无法证明本轮读齐。

| 路径 | 类型与用途 |
|---|---|
| 外层 `retcode`、`message`、`data` | 整数业务码、可空提示字符串和响应主体。先处理 HTTP 和业务码，成功时要求主体为对象。错误正文和原始提示不写入观察。 |
| `data.is_unlock` | 布尔。区分未解锁与无记录，拒绝未解锁却含战绩的组合。 |
| 剧诗与危战 `data.data[].schedule` | `schedule_id` 为正整数，`start_time`、`end_time` 为 Unix 秒。保存期次 ID 与有效时间。拒绝重复期次和已知周期重叠。可选 `start_date_time`、`end_date_time` 由 `year/month/day/hour/minute/second` 六个整数组成，用于校验日历与秒数。剧诗 `schedule_type` 为整数，危战 `is_valid` 为布尔、`name` 为字符串，均作为接口元数据解析，不用作观察身份。 |
| 剧诗与危战 `data.links` | `lineup_link` 及危战 `play_link`、剧诗 `lineup_link_pc/strategy_link/lineup_publish_link/lineup_publish_link_pc` 为可空导航字符串，不记录为个人成绩。 |

### 深境螺旋

| 路径 | 字段、类型、校验和去向 |
|---|---|
| `data` | 可选 `uid` 为字符串或整数，仅核对目标角色。正整数 `schedule_id` 与 Unix 秒 `start_time/end_time` 确定期次，按请求的本期或上期校验。非负整数 `total_battle_times/total_win_times/total_star`、进度 `max_floor`、布尔 `is_just_skipped_floor`、进度 `skipped_floor` 存入 `SpiralAbyssStatistics`。进度可为字符串或整数，按层和间解释，零值表示无进度。 |
| `data.reveal_rank/defeat_rank/damage_rank/take_damage_rank/normal_skill_rank/energy_skill_rank` | 有序排行数组。正整数 `avatar_id`、非负 64 位整数 `value`、可空字符串 `avatar_icon` 和整数 `rarity` 随统计保存。角色 ID 为 0 且数值为 0 或空的排行占位略过，带正数成绩的无角色记录仍拒绝。 |
| `data.floors[]` | 整数 `index` 对应层号，`star` 与逐间星数合计核对，`max_star` 如有须为 9。`icon` 为字符串资源提示，不下载或存为玩家事实。布尔 `is_unlock`、秒数 `settle_time`、本地日历 `settle_date_time` 及字符串数组 `ley_line_disorder/ley_line_disorder_upper/ley_line_disorder_lower` 存入楼层详情。结算秒数 0 保留为占位。 |
| `floors[].levels[]` | 整数 `index` 对应间号，`star` 为 0～3，`max_star` 如有须为 3。`top_half_floor_monster/bottom_half_floor_monster` 按半场关联，保留敌方字符串 `name/icon` 和整数 `level`。零星且无战斗的空槽不生成通关结果。 |
| `levels[].battles[]` | `index` 为整数 1 或 2。`avatars[]` 存正整数 `id`、字符串 `name/icon`、整数 `level/rarity`。Unix 秒 `timestamp` 决定场次时间。第 1～4 层取单场时间，双半场时间均有效且有序时取下半场时间。可空 `settle_date_time` 接受六项日历对象或本地日期时间字符串，单独保存，不推定时区。结算秒数为零或缺失时，六项全零的日历视为空。明确空阵容、没有时间的空位不计实战。 |

`SpiralAbyssCoverage` 按最深进度逐层逐间检查场次与队伍。循环层仅接受明确至第 9 或 10 层的免打，允许免打层仅有楼层汇总，重打时不重复加星。纯免打可用明确标志和最深进度，或明确免打终点、对应的最深进度和两项零次数核验。总星数须与免打相符且无实战及实际排行。无战绩须有明确零进度、零星数、无实战及合法期次证据。空字符串进度还要求已解锁且战斗和胜利次数都明确为零。重复挑战次数不能推算间数。正星但缺可靠时间可保留，零星需适用的全部场次和完成时间证明。已返回的战斗时间必须在该期内。

### 幻想真境剧诗

| 路径 | 字段、类型、校验和去向 |
|---|---|
| `data.tarot_card_state` | 整数 `total_num/curr_num` 与 `list[]` 的字符串 `icon/name`、布尔 `is_unlock`、整数 `unlock_num` 属于账号收集状态。检查计数，不并入某一期。 |
| `data.data[]` | 布尔 `has_data` 和 `has_detail_data` 控制分支。有战绩须明确开放详情且存在 `stat` 与非空 `detail.rounds_data`。无战绩不得同时声称有详情或返回实际进度。`detail.lineup_link` 只作导航字符串解析。 |
| `stat` 与 `detail.detail_stat` | 整数 `difficulty_id/max_round_id/heraldry/tarot_finished_cnt` 和 0/1 数组 `get_medal_round_list` 描述各自的进度。总览保留在观察及 `TheaterStatistics`，不同的演出范围写入 `DetailProgress`，同时保留总览奖章位置 `OverviewMedalFlags`。`medal_num/coin_num/avatar_bonus_num/rent_cnt` 四项在两处可不同，分别保存汇总和 `TheaterDetailCounters`。 |
| `detail.rounds_data[]` | 正整数 `round_id`、布尔 `is_get_medal/is_tarot`、整数 `tarot_serial_no` 形成幕次结果。普通幕的 -1 序号为不适用，圣牌幕用幕号和序号区分，拒绝重复。Unix 秒 `finish_time` 保存为发生时间，`finish_date_time` 日历作校验。敌方 `enemies[]` 保存字符串 `name/icon` 和整数 `level`。 |
| `detail.backup_avatars[]` 与每幕 `avatars[]` | 正整数 `avatar_id`、字符串 `name/element/image`、整数 `level/rarity/avatar_type` 分别随候补和出场队伍保存，来源类型保持可区分。 |
| 每幕 `choice_cards[]/buffs[]` | 字符串 `name/desc/icon`、整数 `id`、布尔 `is_enhanced` 按类型和顺序存入结构化效果，保留兼容文本。 |
| 每幕 `splendour_buff` | `summary.desc` 为总览文本，`total_level` 为总等级。`buffs[]` 保存字符串 `name/icon` 和整数 `level`。`level_effect[]` 的 `name/icon/desc` 及 `links` 字典进入效果详情，字典整数键必须与条目的 `id` 相同，保留引用 `name/desc`。 |
| `detail.fight_statisic` | 沿用接口拼写。整数 `total_use_time` 与布尔 `is_show_battle_stats` 分别保存总用时和显示开关。`max_defeat_avatar/max_damage_avatar/max_take_damage_avatar/shortest_avatar_list[]` 保存角色整数 `avatar_id/rarity`、字符串 `avatar_icon` 与指标 `value`。`total_coin_consumed` 使用其 `value`。指标允许数字或字符串，规范化后保存文本，空串为零，未返回为未知。 |

国服实测[月谕模式](../decisions/0026-spiral-abyss-battle-details.md#月谕模式进行中的奖章核对2026-12-29)在演出中途保留 12 个奖章位置。第 1～10 位对应普通幕 `round_id`，第 11～12 位对应圣牌 `tarot_serial_no` 1～2。对应同一场演出时逐一核对 `is_get_medal`，每个位置至多对应一条战绩，未上场的位置只允许零。没有圣牌战绩时兼容难度 1～4 各自的 3、6、8、10 位列表和保留 10 或 12 个位置的列表，均需逐幕核对且多余位置为零。非固定长度的逐幕列表按实际出场顺序核对。奖章位置不产生关卡。

同一响应中，国服总览和逐幕演出可能各自完整但范围不同。总览的普通幕奖章数与普通幕获奖位置核对，含圣牌总数取总览中值为 1 的位置数。逐幕战绩必须覆盖详情自身明确给出的最高幕和圣牌数，核对详情奖章标记、连续普通幕、圣牌、出场队伍与结果。没有独立进度时，仍按总览完整核对。仅有概要、缺少范围证据或一处自身矛盾均不能通过。参见 [ADR 0026](../decisions/0026-spiral-abyss-battle-details.md#剧诗总览和逐幕演出分别核对2026-12-29)。

本次对照本地 `Snap.Hutao`（`dc270e975`）、重制版（`4492c1e4e`）和 Extended 的 `Service/RoleCombat/RoleCombatService.cs`、`ViewModel/RoleCombat/RoleCombatView.cs` 与 `RoundView.cs`。三者均按 `has_data` 筛选、用总览显示普通幕与圣牌，用详情生成逐幕记录。

Starward `7970990a` 的 [国服客户端](https://github.com/Scighost/Starward/blob/7970990a251f7dfffe3920204dda12beaa3dbf5e/src/Starward.Core/GameRecord/Genshin/HyperionGenshinClient.cs#L184-L206)和[海外客户端](https://github.com/Scighost/Starward/blob/7970990a251f7dfffe3920204dda12beaa3dbf5e/src/Starward.Core/GameRecord/Genshin/HoyolabGenshinClient.cs#L198-L202)以普通幕加圣牌计算完成场数，按总览标记统计奖章。[详情页](https://github.com/Scighost/Starward/blob/7970990a251f7dfffe3920204dda12beaa3dbf5e/src/Starward/Features/GameRecord/Genshin/ImaginariumTheaterPage.xaml#L419-L428)逐幕读取自身的获奖标记。五档容量按[展示规则](https://github.com/Scighost/Starward/blob/7970990a251f7dfffe3920204dda12beaa3dbf5e/src/Starward/Features/GameRecord/Genshin/ImaginariumTheaterPage.xaml.cs#L225-L235)建立合成覆盖，低难度和海外服未据此视为实测。

### 幽境危战

| 路径 | 字段、类型、校验和去向 |
|---|---|
| `data.data[].single/mp` | 两个对象分别解析。布尔 `has_data` 为假时拒绝非空关卡或非零最佳成绩。为真时须有 `best` 的非负整数 `difficulty`（0 为未评级）、正整数 `second` 和对应的 `challenge[]`，保存各自汇总及可空图标字符串 `icon`。 |
| 各分支 `challenge[]` 与 `monster` | 关卡字符串 `name`、正整数 `second` 保存为关卡名和用时，完成时刻保持未知。强敌正整数 `monster_id` 确定新关卡身份，保留字符串 `name/icon`、整数 `level`、字符串数组 `desc`、标签数组 `tags[]` 的整数 `type` 与字符串 `desc`。同名不合并，旧关卡 ID 不改写。 |
| `challenge[].teams[]` 与 `blings[]` | 正整数 `avatar_id`、字符串 `name/element/side_icon/image`、整数 `rarity`。头像优先侧像，其次使用图片。出场队伍另存等级 `level` 和命座 `rank`。增辉名单另存布尔 `is_plus`，只有增辉名单不生成观察。 |
| `challenge[].best_avatar[]` | 正整数 `avatar_id`、字符串 `side_icon`、64 位整数 `dps` 和整数 `type` 保存为角色表现，角色 ID 为零且无指标的占位跳过。 |

`StygianCoverage` 要求至少一个分支确有战绩。单人、联机各自核对一至三关的不同强敌、出场队伍和正数用时。明确零秒、空阵容且无关名、强敌和表现的关卡空位不计入。每支逐关用时之和须等于该支正数总秒数。缺少分支或明细、只有 `0/0` 汇总及总秒数不符都不提交该批。

## 米游社角色详情字段清单

本表记录当前 Reader 接受的成功响应字段。字段类型与去向以强类型 Reader 为准，后续用脱敏真实响应核对增量。三种响应的外层均采用 retcode（整数）、message（字符串或空）及 data（对象）；前两者用于控制流程。角色接口中的 data.list 必须存在且为数组。可选标量与分支的缺失或 null 保持未知，空数组和显式零保留原值。未知字段、重复属性和类型错误触发兼容失败。游戏属性值保留官方字符串，包括百分号和显示精度。

| 来源路径 | 字段与类型 | 映射与校验 |
| --- | --- | --- |
| character/list 的 data.list[] 和 character/detail 的 data.list[].base | id、level、actived_constellation_num（必需整数）；rarity、fetter、promote_level、weapon_type（可空整数）；name、element、icon、side_icon、image、card_image（可空字符串）；is_chosen（可空布尔）；weapon（可空对象） | 名单体保存在 CharacterDetail.Roster，详情 base 写入主字段。ID 必须大于零并且不重复，级数不得为负，命座数和突破为 0～6。名单与详情的角色 ID 集必须逐批一致。 |
| 名单武器、详情的 base.weapon 和 weapon | id（整数）；type、rarity、level、affix_level、promote_level（可空整数）；name、icon、type_name、desc（可空字符串）；main_property、sub_property（可空属性对象） | 分别保存到 Roster.Weapon、BaseWeapon 和 Weapon。详情 weapon 缺失时使用 base.weapon。武器 ID、等级、精炼及突破通过范围校验。名单中出现的武器必须有等级和精炼，按种类汇总时仅声明已装备范围。 |
| data.list[] 的 selected_properties、base_properties、extra_properties、element_properties，以及武器的主副属性 | property_type（必需整数）；base、add、final（可空字符串） | 保存为 CharacterStat，四个列表按来源独立保存，武器面板分别保存 MainStat、SecondaryStat。 |
| data.list[].constellations[] | id（必需正整数）；pos（可空整数，1～6）；name、icon、effect（可空字符串）；is_actived（可空布尔） | 命座 ID、位置、官方机制和解锁状态。can_enhanced、is_enhanced（可空布尔）及 enhanced_effect（可空字符串）保存为强化证据。 |
| data.list[].skills[] 及其 skill_affix_list[] | skill_id（必需正整数）；skill_type、level（可空整数）；desc、icon、name（可空字符串）；is_unlock（可空布尔）；倍率项为 name、value（可空字符串） | 天赋类型、等级、图标、解锁、介绍和倍率，保留数组顺序。can_enhanced、is_enhanced（可空布尔）、enhanced_desc（可空字符串）及 before_enhanced_skill_attr_index、after_enhanced_skill_attr_index（可空整数数组）保存为强化证据。 |
| data.list[].relics[]、其 set、set.affixes[] | relic 的 id（必需正整数）、pos、rarity、level（可空整数）、name、icon、pos_name（可空字符串）；set 的 id（必需整数）、name（可空字符串）；套装效果的 activation_number（可空整数）、effect（可空字符串） | 保存圣遗物部位、等级、套装与套装效果。 |
| data.list[].relics[] 的 main_property、sub_property_list[] | property_type（必需整数）；value（可空字符串）；times（可空非负整数） | 主副词条及官方命中次数，缺失次数与次数为 0 可区分。 |
| data.list[].costumes[]、unlock_tps、weapon_skin | 时装 id（必需整数）、name、icon（可空字符串）；unlock_tps（可空布尔）；幻化 weapon_skin_name、weapon_skin_icon（可空字符串）、weapon_skin_rarity（可空整数） | 保存在 Costumes、IsTpsUnlocked 和 WeaponSkin，展示可按客户端支持逐步接入。 |
| data.list[].recommend_relic_property 和 data.relic_property_options | recommend_properties、custom_properties（可空对象），has_set_recommend_prop（可空布尔）；各推荐对象的 sand_main_property_list、goblet_main_property_list、circlet_main_property_list、sub_property_list（可空整数数组） | 独立保存官方推荐、自定义推荐和属性选项目录。 |
| data.property_map 与 data.relic_wiki、weapon_wiki、avatar_wiki | 属性字典值的 property_type（必需整数）、name、icon、filter_name（可空字符串）；Wiki 为字符串字典 | 一个快照保存一份目录。属性键与 property_type 一致，详情批次间相同键的内容不能冲突。 |
| 养成计算器 sync/avatar/list 的 data 和 data.list[] | total（可空非负整数）；list（数组）；角色 id（必需正整数）；weapon_cat_id、avatar_level、element_attr_id、max_level、level_current、level_target、promote_level、constellation_num、fetter_level（可空整数）；name、icon、wiki_url、wiki_recommend_weapon_url（可空字符串）；skill_list、weapon、reliquary_list（可空数组或对象） | total、页大小与 ID 用于分页完整性校验。通过分页校验后，同一角色的字段保存为 AscensionEvidence。突破优先使用详情及名单明确值，计算器用于补充。 |
| 养成计算器 skill_list[]、weapon、reliquary_list[] | 各自 id（必需整数）；name、icon（可空字符串）；level_current、level_target、max_level（可空整数）；各自的 group_id，或 weapon_cat_id、weapon_level，或 reliquary_cat_id、reliquary_level（可空整数） | 保存为独立计算器证据，不覆盖详情天赋和已装备武器、圣遗物事实。 |

无角色名单与详情解析失败分别处理。详情请求是一个保存批次，任何一批失败均不提交该次新快照。计算器是独立补充证据，其失败时保留已完整解析的详情，无法证明的突破保持未知。Snap.Metadata 补充显示用元数据，原始官方快照与导出保留采集事实。对应边界见 [角色历史规范](../specifications/CHARACTER_WEAPON_HISTORY_V1.md)。

## 旅行者札记

2026-12-21 在国服本人授权范围内只读验证，使用隔离 SQLite 库。条目按[札记采集规则](../architecture/DATA_ACQUISITION.md#旅行者札记)映射。未保存原始响应、账号标识或个人流水样本。国际服仅用模拟请求和响应验证。

- 先读 `monthInfo` 的 `optional_month`，对全部可查月份分别取得汇总和 `monthDetail` 两类分页。历史月的 `month` 与 `data_month` 在两个响应中的含义相反，按接口分别核对。实测可查三个月，分页总计 38 页，每月两种货币均逐笔加总并与官方月报一致。
- `action_id` 相同的明细存在不同来源描述，逐笔显示原描述。实测存在时间、来源编号、文案、金额与货币均相同的奖励，重开后按顺序逐项比较，保留所有重复次数。原石的官方来源类别可能覆盖多个明细名称，不能把名称模糊匹配的结果直接当作该类别的明细。
- 另用合成数据覆盖跨年、满页后空页、月报与明细不符、响应出现新字段、登录失效重试、账号变更、旧库迁移回滚和整档替换保护。Windows 和 Android 均用隔离档案验证分页、来源筛选、同 UID 多档案隔离和筛选后整月 Markdown 导出。

## 原神普通祈愿

`getGachaLog` 的字段表依据社区协议资料、公开国服与国际服响应样例以及本地 Snap.Hutao.Remastered、Starward 和 FufuLauncher 的读取模型核对。以下实现覆盖这些已知字段，本轮使用合成 HTTP 响应回归。[UIGF 接口字段表](https://uigf.org/zh/mihoyo-api-collection/hoyolab/user/game_account_info.html#获取祈愿记录) · [国际服响应样例](https://github.com/jvergerolle/Genshin-Impact-Wish-history-API#returned-json-example)

| 字段 | 类型、校验和去向 |
|---|---|
| `retcode`、`message`、`data` | `retcode` 为 JSON 整数，仅 0 进入成功解析。保留 -110 的有限重试。`message` 在成功响应中为字符串，仅校验类型。响应消息和未知字段的名称及内容不写入记录或错误文本。成功时 `data` 必须为对象。 |
| `data.page`、`size`、`total`、`list` | 页号和页容量必须符合请求，当前每页 20 条。`total` 为已知的 0 占位，即使有记录也可为 0。非零值报告协议不兼容。`list` 必须是最多 20 条的数组。有效短页或空页结束，满页使用末条原始 ID 续页。 |
| `data.region`、`list[].uid` | 区服须与接口主机、请求指定区服（若有）、记录 UID 及采集目标相符，空页也校验区服。使用角色对应的服区时间，按档案内账号副本保存。 |
| `list[].id`、`gacha_type`、`op_gacha_type` | 检查正十进制记录 ID 严格递减且小于上一页游标，一轮内跨池也不能重复。原始池号须属于查询池，301 与 400 同组，保存原始池号和归一池号。现行国服非空页还返回 `op_gacha_type`，须为与原始池号或归一池号一致的十进制值。旧版无此字段时仍可读取。 |
| `list[].name`、`item_type`、`lang` | 名称、类别保留官方本地化文本，均为非空字符串。`lang` 用于核对响应文本语言，允许 `en` 请求返回 `en-us` 等短码扩展。语言不参与身份和持久化。 |
| `list[].item_id`、`rank_type`、`count`、`time` | 物品 ID 为正十进制，旧响应明确传入空字符串时保留未知，现有可选目录可按名称补充。星级须为 3～5，数量须为正整数且可用 Int32 保存。时间须为当地时间到秒，保留服区偏移。 |

数值型数据字段接受规范十进制字符串或 JSON 整数。成功响应缺少必需字段、出现未知或重复字段、类型不匹配、JSON 截断和字段不合法均拒绝。国服官服、渠道服及国际服的区服映射由合成样例覆盖。增量可以在同账号同系统同查询池的已知 ID 停止，仍须先校验该页全部记录。已知 ID 只证明当次遇到该记录。所有预定查询池通过校验后才提交，一页失败即保留既有事实。用例覆盖 SQLite 重开及已知物品字段的 UIGF 4.2 往返。

获准只读核对的现行国服响应覆盖角色活动祈愿的连续页、武器活动与常驻的非空页，以及集录和新手的空页。角色活动祈愿同页实测有 `gacha_type=301, op_gacha_type=301` 和 `gacha_type=400, op_gacha_type=301` 两类响应，字段均为字符串。后者应保存原始池号 400 并归入 301，合成回归同时验证了合法池号组合和拒绝跨池数据。较新客户端的协议适配见 [HoYo.Gacha 的修复提交](https://github.com/lgou2w/HoYo.Gacha/commit/88148eb524cc71024d42f7b7000ece2e0abc405a)。

## 原神颂愿

依据 ADR 0038 和本地 Snap.Hutao.Remastered 的 `BeyondGachaLogItem`、`BeyondGachaLogPage` 及 Starward 的 `GenshinBeyondGachaClient`、`GenshinBeyondGachaItem` 核对 `getBeyondGachaLog`。已获授权用国服官服角色只读验证通行证采集、常驻多页和末页、活动空页，以及隔离库重开和 UIGF 往返。真实常驻记录的下表各项均为字符串，`data.total` 也是字符串。活动非空响应与国际服请求仍以客户端实现和合成测试为依据。核对过程不保存凭据或原始响应。

对照官方重叠记录确认服区时间和中文类别名称（装扮形录、互动动作、互动表情）。旧版胡桃零偏移的兼容与手动选择见 [ADR 0037](../decisions/0037-windows-third-party-import.md)。三方结果按系统与原始 ID 交叉核对，来源仅有的早期记录不能用于断言官方查询不完整。

| 字段或范围 | 用途和处置 |
|---|---|
| `retcode`、`message`、`data` | 只接受成功状态的完整对象。限流时有限重试，错误只报告状态码，消息不进入记录、日志或异常。 |
| `data.total`、`data.list` | 校验数值和数组。存在非空列表但总数为零的情况，按池从零游标开始，每页 5 条，整页时以末条原始 ID 续页。空页和短页结束，增量模式也允许停在同系统同池已知 ID。 |
| `uid`、`region`、`time` | 验证 UID、角色所在服区和接口区域相符，按服区时间转换并保存。 |
| `id`、`op_gacha_type`、`schedule_id`、`is_up` | 逐页校验 ID 递减、原始池号与查询池匹配，保留原始池号、期次和 UP 标识。持久化时才给记录键添加系统前缀。 |
| `item_type`、`item_id`、`item_name`、`rank_type` | 保存原始物品信息，按常驻 2～4 星、活动 3～5 星校验。每条一件。 |

成功响应任一层缺失、重复、未知字段或字段值不合法均拒绝整次刷新。两个查询池 1000 与 2000 全部完成后原子写入。单条记录通过校验及命中本地 ID 均不能证明整段抽卡历史完整。

## 已核对的入口

2026-12-23 补记了札记与颂愿。以下真实样本覆盖国服相应分支，版本和平台边界见[开发进度](../project/DEVELOPMENT_STATUS.md)。

| 路径 | 当前证据 | 下一步／验收缺口 |
|---|---|---|
| 米游社角色列表、详情及养成计算器 | 已加入强类型 Response、未知字段拒绝、角色 ID 集校验、不可变快照和便携保真机制。计算器有界分页按角色 ID 提供突破补充证据。 | 已有国服真实样例验收，其他版本和分支仍需补证。已装备武器汇总只覆盖装备。HoYoLAB 沿用概况采集。 |
| `MiYouSheSpiralAbyssResponseReader.cs` | 国服两期均通过新读取器，覆盖纯免打、免打后实战、无楼层和楼层结算秒数占位 | 未实测全部低层、零星、未解锁和国际服分支 |
| `MiYouSheRoleCombatResponseReader.cs` | 国服两期均通过新读取器，含普通幕和同幕号两次圣牌挑战。实测摘要与详情的四项计数可不同，已分开承载 | 未实测全部隐藏表现、无详情及国际服分支 |
| `MiYouSheHardChallengeResponseReader.cs` | 国服两期均通过新读取器，覆盖单人三关及联机明确无成绩 | 联机有战绩、双分支均有战绩和国际服仍需实测 |
| [旅行者札记](#旅行者札记) | 国服三个可查月份，原石和摩拉逐笔核平，重复明细在重开后仍保留 | 海外响应及未出现的可选字段仍需实测 |
| `getBeyondGachaLog` | [原神颂愿](#原神颂愿)常驻多页、末页和活动空页已在国服核对 | 非空活动响应和国际服尚无真实样本覆盖 |
| `getGachaLog` | [普通祈愿](#原神普通祈愿)已核对国服新字段与 301／400 同组的真实响应，合成回归检查分页、账号校验及失败保留旧事实 | 国际服新版与国服非空集录仍待真实样例。正式安装包的采集、写入及重开另做端到端验收 |

此表不宣称已审计全部官方接口。后续涉及其他游戏数据、账号资料或公共元数据的接入同样遵守 ADR 0032；登录／验证／凭据响应仍由安全适配器处理，秘密不能因全字段要求进入游戏事实或公开导出。

## 从采集到读取

1. **提交前复核。** `CollectChallengeMode`、`CollectSpiralAbyss` 使用 Core 的[整期判据](../specifications/CHALLENGE_HISTORY_V1.md#整期战绩判据)复核每份快照。单个模式的本轮检查完成后一次提交。缺少必要明细返回 `IncompleteSeason`，结构不兼容或字段冲突受控拒绝，既有观察不被改写。
2. **验证离线重建。** `ChallengeSeasonCoverage` 按原有覆盖声明与同一份已存事实重新判断，旧版只有摘要的 `Complete` 无法通过。新增事实通过 SQLite 私有载荷、分类挑战最高 2.5 和 Archive 必需挑战子数据集最高 1.6 往返。合成回归检查重开、版本拒绝和恢复。不得把不同观察拼成一期。
3. **统一战绩读取。** 当前证据、战绩页、Chronicle、Markdown 战绩报告和 AI 引用均筛选合格观察。查询在分页与计数前应用筛选。Chronicle 自投影版本 2 起排除旧缓存，版本 4 在默认历程展示三类整期战绩，[版本 5](../../src/FurinaChronicle.Services/Chronicle/ChronicleContracts.cs)按更新后的深渊和危战判据重新筛选。原始历史和机器导出保留未通过展示判据的观察。
4. **让证据决定结论。** Chronicle 界面、Markdown 和 AI 资料使用具体依据与范围。旧通用置信字段保留读取兼容，AI 恢复已保存的旧资料时会去除程序生成的评级文字。抽卡区间和全途径获取仍按各自的可证明范围判断。

## 接口适配通则

1. 为每个实际接口收集去敏样例，并核对已用参考实现；建立递归字段清单，明确业务事实、传输控制、公共缓存和安全敏感字段的去向。
2. 先冻结新增领域承载与适用的 Portable／Archive 版本，验证旧记录、旧指纹与旧包兼容；不使用数据库行或未审查原始响应替代领域模型。
3. 补齐 Response、校验、映射、持久化；加入未知字段检测。不能只加 JsonExtensionData 后宣称字段语义已支持。
4. 在已支持真实响应、分支和字段 fixture 验证后接入成功门禁；未完整解析的结果不能宣称采集成功，也不能提交完整事实。任何临时不支持要受控报告。
5. 单独验证来源记录 Complete 与更大集合覆盖的区别。不能先统一覆盖所有集合标记，再补充解释未取到的数据。

## 当前证据边界

- 本次国服真实样本验证三模式各两期的读取、分支判断、SQLite 重开、Portable 导入和完整 Archive 恢复。详见[挑战 P0 验收](CHALLENGE_SEASON_ACCEPTANCE.md)。没有将真实账号战绩、原始响应或凭据写入本清单。合成用例覆盖拒绝路径及双端界面，不外推到实体设备的真实登录和文件交换。
- HoYoLAB 请求路径与字段映射有代码和合成样例，海外真实响应、不同权限、历史版本及未出现的分支须单独验证。出现未知结构时保留上次有效战绩。
- 角色详情沿用既有专项验收。普通祈愿的新版读取器以公开协议样例和合成回归为据，真实接口补测见上表。
