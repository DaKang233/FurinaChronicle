# 数据采集

状态：Target

避免建立包含登录、网络、文件和本地采集全部职责的万能 Provider。目标能力拆分为：

```text
IAccountAuthenticator
IProviderRoleResolver
IDataCollector<T>
IDataImportCodec<T>
IDataExportCodec<T>
ILocalGameDataCollector<T>
IProviderCapabilityDescriptor
```

米游社、HoYoLAB、UIGF、UIAF、Yae、游戏缓存和手工输入可以组合不同能力。上层领域只依赖能力端口，不依赖具体来源。

一次采集应记录批次 ID、Provider、账号引用、开始和完成时间、结果范围、限流或失败、Collector 版本以及原始响应保留等级。各用例依 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 预先声明业务范围。适配器检查响应字段与来源控制信号，领域用例在提交前检查集合、分页和跨请求一致性，不能将输入的部分结果直接改标成功。明确无数据、无权读取、缺少必要详情、取消分别反馈。

高难挑战按[整期战绩判据](../specifications/CHALLENGE_HISTORY_V1.md#整期战绩判据)在同一轮取齐。读取端从保存的快照重建资格，详情页离线可读，无需再次请求玩家资料。公开元数据与图片可以单独加载。

Yae 等本地采集器是可选组件：不进入 Core，不成为 Android 或基础档案功能的依赖；用户明确授权后运行；记录采集器和游戏版本；版本不兼容时安全禁用；崩溃不得破坏主数据库；结果标记为 `LocalCollector`，不冒充官方 API。

## 旅行者札记

依据 [ADR 0033](../decisions/0033-travelers-diary.md)，采集范围为所选角色当次可查的所有月份，每月包括原石和摩拉两类收入。进入页面和切换账号只读本地。用户主动采集时先核对通行证绑定角色，用 `month=0` 读取当前月汇总，再按 `optional_month` 逐月请求。若登录过期，可在内存中更新会话并从头重试一次。

| 响应 | 校验及承载 |
|---|---|
| 外层 | 解析 `retcode`、`message`、`data`。失败按状态反馈，成功响应拒绝重复键和未知字段。 |
| 公共字段 | `uid`、`region`、`account_id` 必须能核对到所选角色和通行证。用 `date` 和月份确定统计年月，跨年回推。整轮统计日及可选月份须一致。昵称和活动标记只作协议字段。 |
| 国服 `monthInfo`、国际服 `month_info` | `month` 是服务端当前月，`data_month` 是查询月，若提供 `data_last_month` 则校验前月。保存 `day_data` 当日和前日、`month_data` 当月和前月两类收入、原石等级字段、官方环比及 `group_by` 的来源编号、名称、金额、占比。原石分类金额须与月报一致。 |
| 国服 `monthDetail`、国际服 `month_detail` | 国服明细的 `month` 是查询月，`data_month` 是当前月。国际服兼容与汇总同序的返回。逐页核对 `page`，保存 `list` 中的 `action_id`、`action`、`num`、`time`。时间使用官方当地时间到秒，按倒序检查，同秒重复奖励逐笔保留。 |

即使汇总为零也要核对明细。只有两类逐笔金额分别等于月报，并且读到分页终点，才允许整轮事务写入。任一月份失败时保留上次记录。官方可查询范围之外的月份按最后一次采集时间显示，不能据此推断玩家此前是否获得收入。原石采用官方分类，摩拉按来源编号与描述在本地统计。导出整月 Markdown 时忽略当前筛选和分页。
