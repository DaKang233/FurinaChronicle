# 源码生成与共享注册评估

评估基线为 `935e858`，三个 P0 项目在 `761145c` 已全部实现。2026-12-23 完成两项 P1 和两项 P2。[ADR 0039](../decisions/0039-compile-time-source-generation.md) 规定生成器边界。下表的重复点来自改造前。

## 优先级

| 优先级 | 范围和问题 | 处理方式 |
|---|---|---|
| P0 | 两个生产宿主有 39 个等价服务注册，其中 4 个只适合启用线上元数据时使用 | 将强类型扩展方法链接到两个宿主和测试项目。测试服务类型、生命周期、同一实例和延迟构造。 |
| P0 | 四处维护活动池名单，目录选择也散落在采集、导入、历史和图片显示中 | 扩展已有的 GachaPoolGenerator，要求每个已知池声明是否按期展示。系统到物品目录的一对一对应关系只需一个共享方法。 |
| P0 | Snap.Metadata 与提瓦特小助手公开元数据使用泛型 JSON 反序列化 | 使用 System.Text.Json 的源码生成上下文和强类型 JsonTypeInfo。保留大小写、数字字符串、深度限制、缓存和失败回退。 |
| P1 | 6 个离线 JSON 文件分散使用资源名常量和后缀扫描 | 在 Infrastructure 项目中显式列出 OfflineMetadata，固定 LogicalName，由 [EmbeddedMetadata](../../src/FurinaChronicle.Infrastructure/Metadata/EmbeddedMetadata.cs) 统一按完整名称读取。 |
| P1 | 6 个服区的官方代码在身份、采集和导入中反复出现 | [GameServerRegion](../../src/FurinaChronicle.Core/Archives/GameServerRegion.cs) 保留原整数值。由 [GenshinServerGenerator](../../src/FurinaChronicle.SourceGeneration/GenshinServerGenerator.cs) 生成服区与服务器代码的双向映射。 |
| P2 | 角色属性、元素别名、剧诗元素编号与图标选择分散 | [CharacterElement](../../src/FurinaChronicle.Presentation/History/CharacterElement.cs) 集中七元素对应关系。双端共享武器属性投影、图标文件名与图片地址校验。 |
| P2 | 成就筛选、编辑状态与来源文案重复 | [AchievementOptions](../../src/FurinaChronicle.Presentation/History/AchievementOptions.cs) 将十项筛选标签和条件放在一起。编辑器按明确的枚举值取三种状态。[DataOriginLabels](../../src/FurinaChronicle.Presentation/DataOriginLabels.cs) 保留抽卡专用措辞和成就采集器版本。 |

## 离线资源与服区

目前九个文件覆盖成就目录、祈愿和颂愿活动、物品及本地化，包含[游戏名称目录](APP_LOCALIZATION.md)和两份[背包资源](../../eng/metadata/README.md#背包图鉴)。程序集资源名为 `FurinaChronicle.Metadata.<文件名>`，禁用区域性推断。构建时文件必须存在，清单测试比对所有名称并逐个打开资源。背包物品表使用生成的 JSON 序列化上下文，图标按文件名从内嵌 ZIP 打开。运行时不按后缀搜索，不将 JSON 正文编入 C#。

服区正向和反向查询返回同一份定义。原始服务器代码按序数精确匹配，未识别时返回空。自然身份的规范化、UID 推断与手工补全仍遵循 [ADR 0002](../decisions/0002-archive-account-copy-identity.md)。抽卡备份、官方祈愿和战绩接口各自限制可接受的服区。新增声明不会自动扩充这些接口的接收范围。

已知服区的固定时差由普通方法返回。导出优先使用记录自身可用的时差，服区也无法提供时回退到 UTC。祈愿和第三方本地时间解析保留原有的 UTC+8 回退。以上改动不改变旧库身份、时间表示、UIGF、UIAF 或备份格式。

## 双端服务注册的边界

以 WinUI 生产模式和 MAUI Android 的注册调用比较，按服务的完整类型区分同名页面。两者共有 81 个服务键。15 个生命周期不同，另有 27 个虽同生命周期，工厂、实例所有权或依赖不同。剩余 39 个包括 32 个普通泛型注册、4 个仓储别名、3 个等价实例或工厂。统计不含框架默认服务。

- `AddSharedServices()` 集中 35 项，两端正式组合根各调用一次。使用显式 AddSingleton、AddTransient 和工厂，方便直接查找实现。对这组普通注册再建立特性与生成器只会复制已有 DI 泛型约束。若将来有多种插件实现需要按同一组声明生成注册、索引和冲突诊断，再评估专用生成器。
- `AddSharedGachaMetadata()` 另含 4 项。WinUI 仅在生产分支调用，隔离环境继续使用内置活动目录。MAUI 独立 UI1 预览跳过业务注册。共享代码不创建容器、不解析服务、不访问目录和凭据。
- 锁、数据库会话、具体仓储、凭据、UI 调度、缓存路径、AI 配置和降级工厂仍由宿主决定。4 个公共写入接口延迟解析同一个 SqliteGachaAtomicChangeStore。MAUI 独有的恢复和导入接口保持原位。
- SettingsState 在 Windows 为瞬态，在 MAUI 为单例。档案查询、抽卡历史和刷新等 14 个服务则相反。保留原有生命周期。两个平台的 CompositeDomainMetadataService 还分别使用正式提供者与仅缓存提供者，不能仅按名称合并。

## 验证

与基线对照，10 种启动配置的服务键、生命周期、工厂和别名绑定一致。共享注册提前执行，宿主其余注册的相对顺序保留。运行时的实例共享与延迟构造见[注册测试](../../src/FurinaChronicle.Tests/Composition/SharedServiceRegistrationTests.cs)。

七个已知卡池都声明了 `HasEventPeriods`，漏填会触发 `FCG004`。公开元数据读取已为 8 个 Snap.Metadata 根类型和 1 个提瓦特小助手根类型生成 JSON 类型信息。关闭默认反射回退后的独立检查只覆盖这些路径。

运行 [测试指南](../development/TESTING.md) 内的源码生成与组合测试，再分别构建 WinUI 和 MAUI Android。检查隔离 Windows 的离线活动目录、两端登录选择及抽卡页。元数据测试使用本地构造的响应，不能要求 CI 登录或访问在线服务。
