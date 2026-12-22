# WinUI 提瓦特小助手导入

Windows 在「原神·祈愿」下提供自动和手动导入。选中「原神·颂愿」时，程序在发送请求前提示改用通行证、抽卡链接、网页缓存或 UIGF。此处的第三方导入授权与公开卡池元数据更新相互独立，真实第三方导入请求仍待验证。

## 两种入口

在抽卡页打开「数据操作」→「从提瓦特小助手导入…」，再选择自动或手动。手动导入由用户填写 UID 和链接，选择本地写入范围。手动导入不需要通行证、SToken 或已绑定角色，读取本机登录摘要失败时仍可使用。

自动导入使用[当前选中的通行证及原神角色](DATA_ACQUISITION.md#windows-通行证与采集目标)，支持能够生成抽卡链接的国服官服和 B 服角色。开启「采集前始终询问通行证和角色」后可以临时改选，取消或改选都不会修改默认选择。已失效的选择不会自动切换到另一个绑定相同 UID 的通行证。

自动导入按以下步骤执行。

1. 在当前档案中按游戏、服区和 UID 匹配所选角色的账号副本，固定档案、导入模式和目标。页面浏览范围不影响采集身份。同 UID 账号身份未解析时先提示处理。
2. 用户确认向 lelaer.com 发送 UID 和含 authkey 的临时链接。取消时不会生成链接或发出请求。发送前再次核对通行证、角色、档案与目标副本，任一失效即停止。
3. 生成本次临时链接并请求 UIGF。链接不进入计划、界面、日志或持久化存储。
4. 下载后校验并展示统一 UIGF 预览。已有副本只允许写入该副本，缺少副本时在预览中说明将新建账号，无需单独确认建号。用户确认导入后才将新副本与记录一起原子提交。此时取消只取消本地写入，不能撤回已发送的数据。

预览和提交都检查目标是否符合准备时的条件。若原计划新建副本，随后同一档案中出现该 UID 的账号，停止写入并提示重试，避免改写刚出现的副本。事务还会拒绝同 UID 的未解析账号。

自动和手动导入都要求来源只包含请求的一个 UID，且服区与该 UID 一致。错误或额外账号会在预览前被拦截。

## 复用与数据语义

- `WindowsCollectionPassport.ChooseGachaAsync` 与抽卡刷新共用登录选择。下载时将通行证 ID 和 UID 显式传给 `TeyvatHelperUigfImportSource.DownloadForRoleAsync`，沿用国服、SToken／MID、UID 和区服验证。
- 只在执行下载时调用 ISTokenGachaUrlProvider，生成的链接不跨次使用。
- ServiceGachaTeyvatHelperImportGateway 接入相同请求客户端。没有增加另一套 HTTP 或业务写入体系。
- UIGF 2.2 等兼容版本进入同一个 UigfCompatibleGachaReader、GachaImportCoordinator、ImportUigfGachaRecords 和 CommitGachaRecords。
- 文件事实记为 StandardImport 与实际导入时间；不会因链接由官方生成就改成 OfficialApi 或补造 FetchedAt。
- 当前账号／档案范围、增量／全量、Revision、Undo、Tombstone、清理确认和原子性继续采用已有规则。新建父对象的整次导入不承诺 Undo；已有账号的纯事实变更按原规则撤销。
- 新增工作不改变 Schema、公开 Portable／Archive 格式或第三方上传用途。

## 自动化与 Windows 窗口证据

通行证选择回归使用合成凭据、模拟请求与隔离 SQLite，验证默认角色对应的已有副本和新建目标、另一通行证绑定同 UID 时的失效拦截、发送前目标变化以及跨档案隔离。

### 2026-11-19 原有流程的验证记录

新增 12 项自动模式测试覆盖：本地准备不生成链接；删除／停用凭据、角色改变、Cookie-only、目标档案消失；取消；手动方式不读取凭据；失败秘密清理；真实旧版 UIGF 升级和原子导入；全量更新与撤销；同 UID 跨档案独立；错误／多个来源 UID。

当前混合工作区全量 Release 1157/1157；WinUI x64 Debug／Release 均 0 警告／0 错误。Release 产物检查不含 SyntheticTeyvatHelperSource 类型和 FURINA_UI1_TEYVAT_SCENARIO 标记。

隔离合成 SQLite 和虚构 DPAPI 凭据的实际 Windows UIA：
- 无登录时自动按钮禁用、手动表单可开；手动取消无请求。
- 有国服合成角色后，可选自动；发送确认取消时计数仍为 0。
- 下载后取消本地预览可返回；发送次数与本地提交次数不混同。
- UIGF 2.2 兼容预览、增量成功、全量预览与更新实际通过；关闭后数据库只有两条目标记录，最终发生时间秒数为第 3 次响应值，偏移 UTC+08:00，ImportedAt 非空、FetchedAt 为空。
- 网络失败／返回另一 UID 时没有预览或写入，原 Gacha 事实哈希不变，操作恢复可用；错误 UID 的安全通知已进入本机诊断。
- 所有 case 的原有记录内容不变，quick_check=ok，foreign_key_check 无结果；日志扫描不含合成 token 或生成链接。
- 最终截图已检查。测试根目录：E:\Workspace\FurinaWorkspace\.validation\winui-teyvat-20261119。

上面的 UIA 使用真实生产编排、文件读取、升级和原子存储；只将官方链接生成及第三方下载端口替换为显式 Debug 合成源。替身只在显式隔离目录下选择，只写请求计数，不保存链接／凭据。其计数不代表真实第三方网络证据。

真实米游社角色生成链接、真实 lelaer.com 响应与系统网络条件：Not run。本轮未上传用户凭据／数据，未安装 Android 或执行真机验收。
