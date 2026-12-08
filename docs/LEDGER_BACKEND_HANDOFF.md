# 账本重设计后端交接

## 2026-11-18 空名称启动修复

- 真实启动日志定位到MigrateLegacyEntries调用SaveSession时因空RaidName抛异常。LedgerRaidName.Normalize统一兜底“未命名副本”，用于SaveSession校验之前、旧账目InsertEntry及LedgerSessionEditDraft。不得再次直接对用户的空副本名抛异常阻断启动。
- 旧记录按来源合并时先取非空名称，全空则兜底；不删除账目，不推测难度。176项测试通过。

## 2026-11-14 修复交接

- v1.0.4：Boss CD默认范围改为当前Profile未归档角色的有效GetLockouts进度与DungeonCatalog.DefaultViewLabels的并集。不使用HasCustomizedDefaultRaids/DefaultRaidLabels旧白名单过滤，显式隐藏改用HiddenRaidLabels；置顶和排序保留。未打过的角色仍在默认列中，只有ClearedOnly模式过滤角色。172项测试通过。

- v1.0.3：详尽页补回撤销/恢复按钮，绑定CanUndoLedger/CanRedoLedger。名称整理不再因为IsManual就完全跳过：手动记录仅规范明确等价的已知名称，未知自定义名字不改；自动记录可使用唯一JCL地图证据补全难度。结算分配人数不是秘境难度，不得用来推断10/25人模式。

- v1.0.2：副本编辑使用DungeonAutocompleteBox而非普通可编辑ComboBox；输入只筛本地索引，80ms合并并避开IME组合期。详尽表使用CanContentScroll=True + ScrollUnit=Pixel +虚拟化，不能为平滑滚动重新关闭虚拟化。展开状态绑定StructuredLedgerSessionViewModel.IsExpanded。

- 详尽表的复选框由 `DetailedGrid_MouseDown/MouseUp` 接管，避免原生行选择和ToggleButton重复翻转；不要再恢复只读的DataGridCheckBoxColumn。行的IsSelected与场次选择共用状态。
- 双击副本、收入、支出、物品、特殊掉落、团牌进入 `LedgerFieldEditorDialog`；金额/物品逐项编辑，验证失败不保存。保存通过统一账本操作记录支持撤销，并设置IsManual保护人工校正。
- `DungeonNameResolver` 统一“前置难度”和“副本·难度”。自动重新分类只改有证据的名称，先生成 `data/backups/ledger-before-reclassify-*.db`；不得把普通每日金币汇总一律改成团本。
- Boss CD偏好增加DefaultSeason。旧自定义列表补入当前赛季且保留用户选择，首次修改前备份为 `boss-cd-preferences.json.before-cangsheng`；不要用直接清空偏好文件的方式升级。
- 日历源与万能土豆机器人一致：JX3API的 `/active/calendar`。内嵌快照为本月日期与war字段，不包含机器人密钥；按北京时间07:00换日，超出快照范围显示未覆盖，不猜测大战名称。
- 启动扫描在后台，扫描任务串行且按Profile修订号丢弃过期结果。连续双击通过SingleInstanceLease唤回同目录实例。
- 本次只更新独立版，Couchpotato主壳当前没有账本/备份入口，不重新嵌回；便携版dist已更新为1.0.1，旧安装包未重打。

> 本文按开发阶段累计记录后端实现，开头部分保留当时状态。设计师请以根目录
> `claude design.md` 的 2026-07-23 UI/UX 续作交接为当前产品与界面基线。

更新时间：2026-07-20。对应入口 Demo 位于 `design_ledger_handoff/`。本阶段只实现稳定后端，不改现有
`LedgerView.xaml`，等待最终设计稿后再绑定。

## 已实现模块

### 结构化副本场次

- 模型：`Ledger/StructuredLedgerModels.cs`
- 仓储：`Ledger/StructuredLedgerRepository.cs`
- SQLite：继续使用便携目录 `data/couchpotato.db`
- 新表：`ledger_sessions_v2`、`ledger_transactions_v2`、`ledger_drops_v2`、
  `ledger_evidence_v2`、`weekly_cd_targets`

一场副本对应一条 `StructuredLedgerSession`。收入、支出、本人装备、特殊掉落和聊天证据均为子表，
前端不需要解析备注字符串。`SaveSession` 按 `(profile_id, source_id)` 幂等更新，手动补记允许空来源。

### 旧账本兼容

旧 `ledger_entries` 保留，现有 UI 和五步撤销不受影响。`MigrateLegacyEntries()` 按聊天来源把收入和
支出合并成场次，并写入 `legacy_ledger_entry_links`；重复调用不会重复迁移。新前端第一次加载详尽页前
调用一次，之后每次旧扫描流程完成后再调用一次，直到扫描器完全切到新仓储。

### 自动扫描转换

`ScannedLedgerSessionFactory.Create()` 把 `MingYiGkpLedgerRecord` 转成结构化场次：工资/其他收入、
购买/其他支出、本人装备及聊天证据一次完成。`MingYiGkpLedgerRecord.Evidence` 已加入匹配时间窗内的原始
聊天行，详尽页可以直接折叠展示。

### 统计与月报

`LedgerAnalyticsService` 提供：

- 日期范围汇总、平均工资、当前月活跃日历
- 支出分类、副本/角色收益排行
- 黑本人汇总
- 月报、收益率、环比、六个月趋势、掉落数量和估值

服务只接收 `IEnumerable<StructuredLedgerSession>`，不依赖 WPF，可直接映射图表和卡片。

### Boss CD 周常目标

`StructuredLedgerRepository.ReplaceWeeklyTargets/GetWeeklyTargets` 保存每个 Profile、角色的固定周常。
`WeeklyCdService` 以周一 07:00 为周边界：25 人团队秘境每周一重置；10 人团队秘境在周一、周五
07:00 各重置一次，并输出两个独立 CD 周期，两个周期内的同名 Boss 分别计算。`WeeklyCdTarget.Cadence`
可以覆盖按副本名称自动判断的刷新频率。Boss 详情继续复用现有 `MingYiDungeonCdReader` 和地图目录。

### 总数据包

`Services/TotalDataBackupService.cs` 实现 `.jx3backup`：

- 底层标准 ZIP，包含 `data/` 下数据库、设置、宏预设、备份和快照
- 排除日志、缓存、SQLite WAL/SHM
- 在线 SQLite 快照，避免复制到不一致的数据库
- `manifest.json` 保存 schema、程序版本、文件长度和 SHA-256
- 导入先完整校验并暂存，下一次启动时在数据库打开前替换 `data/`
- 原数据移动到同级 `data-pre-import-时间`，启动替换失败时自动回滚

应用启动已经调用 `TotalDataBackupService.ApplyPendingImportIfPresent()`。未来设置页只需绑定导出、检查、
暂存导入和“请重启完成导入”状态。

## 前端接入顺序

1. 创建 `StructuredLedgerRepository`，调用 `MigrateLegacyEntries()`。
2. 自动记账确认时用 `ScannedLedgerSessionFactory.Create()`，再调用 `SaveSession()`。
3. 详尽页使用 `GetSessions(profileId, from, to)`；编辑仍调用 `SaveSession()`。
4. 概览/月报把查询结果传给 `LedgerAnalyticsService`。
5. Boss CD 设置使用周常目标 API，矩阵使用 `WeeklyCdService.BuildStatuses()`。
6. 设置页最后接入 `TotalDataBackupService`。

所有新服务已有独立单元测试。现有前端切换前不要删除 `ledger_entries` 或旧撤销逻辑。
# 2026-07-20 账本修正

- `MSG_MONEY` 的原始值是铜，不是银。聊天普通金钱变化必须除以 `10000` 才是金；旧版除以 `100` 会产生 `2047.15` 之类的错误金额。
- 启动迁移 `chat-money-copper-v2` 会把旧 `:chat-money:` 账目再除以 `100` 并截断到整数金，迁移只执行一次。
- UI 金额统一只显示整数金；超过 `10000` 金由 `MoneyText` 显示为金砖图标加余数金币图标。
- 收入分类固定为 `副本收入` 与 `其他收入`。副本统计、场次和高频副本只使用含 `Wage` 交易的场次，`OtherIncome` 不会再伪装成副本。
- 概览和详尽账目以 `ledger_sessions_v2` 为准。撤销/恢复快照同时覆盖旧账、结构化账、待确认记录、忽略来源和团牌，最多保留 5 步。
- 原“黑本”统计已移除。常用团牌改为当前 Profile 下的手动资料，保存于 `ledger_team_tags`，顶层入口与月报同级。
- 用户界面统一把 `OwnEquipment` 显示为“物品获得”；内部枚举名暂时保留，避免无意义的数据迁移。

## 2026-07-21 实机修正

- 自动账金额原本存在，但 MaterialDesign 全局 `TextBox` 样式在窄表格单元格中把数值裁掉；金额编辑框现在使用明确的两列布局和无轮廓本地样式。
- 茗伊新版 `dungeon_stat.v3.db` 会把部分角色名写成 `角色名·服务器`。CD 导入改为先按账号匹配，再剥离与 `server` 一致的尾缀后匹配角色名。
- Boss 详情除 MVVM 命令外增加直接视图切换，并显示当前选中态。实机验证可在“本周目标”和逐 Boss 矩阵间切换。
- 使用 2026-07-21 的真实插件库验证：戍月和恰一口策策的 Map 794 均识别为 `阆风悬城·25人普通`，各导入 5 个 Boss，重置于 2026-07-27 07:00。

## 2026-07-23 JCL 战斗记录接入

- 茗伊战斗记录开关位于 `settings.db`；新版键为 `MY_CombatLogs.bEnable`，旧版为
  `MY_CombatLogs.bEnableInDungeon`。关闭时仍可扫描聊天账目，
  但不能可靠确认 Boss 击杀和补齐 Boss CD。
- `MingYiCombatLogReader` 解析 `userdata/combat_logs/*.jcl`，支持战斗开始/结束、血量归零、宝箱生成、
  实体 Boss 路径与复活、分身离场时间窗等信号，并区分 `Kill`、`Wipe` 和 `Unknown`。
- `MingYiRaidScanService` 把同地图、两小时内的 JCL 聚合为一场副本，再与同账号、同角色和相邻时间窗内的
  聊天结算合并。JCL 提供副本/Boss 证据，聊天提供工资、支出和物品；纯聊天记录不会伪造 Boss CD。
- 待确认行可展开查看 Boss、判定原因和原始证据。确认 JCL 记录前会检查已有 CD 冲突；确认后才写入正式
  Boss CD。未确认 JCL 仅在矩阵中以描边圆点预览。
- 拒绝记录以来源 ID 持久化，重扫和重启后不会再次出现；拒绝列表可以恢复，操作纳入最近 5 步撤销/恢复。
- 自动扫描只在检测到剑网3进程时按间隔运行；手动“扫描本 CD”不受此限制。扫描范围严格限制为当前
  Profile 的未归档角色和当前 CD，删除角色的历史目录不会被导入。
- 未识别地图保留 `MapId` 并进入手动映射；映射后立即重扫。副本目录仍可通过 JX3BOX 数据源手动更新。

实机样本验证：断宿账号近 14 日共 122 个 JCL，识别 46 次击杀、76 次灭团、0 个未知；首次解析约 5 秒，
同进程缓存复扫约 6 毫秒。当前缓存为内存缓存，程序重启后的第一次扫描仍需重新读取本 CD 文件。

### 当前边界

- GKP 正文仍未解密，只用于辅助副本名；金额继续以聊天结算为准。
- 没有开启茗伊副本战斗记录的历史副本无法补生成 JCL，只能保留聊天账目候选。
- B4 试炼翻牌统计不实施。B6 自动更新和正式发布安装包在功能验收完成后再接入。

## 2026-07-23 增量扫描持久化

- `appsettings.json` 新增 `LedgerAutomaticScanEnabled` 和 `LedgerAutomaticScanIntervalSeconds`，自动扫描开关与
  15–300 秒间隔不再随重启复位。
- `pending_ledger_candidates` 保存当前 Profile 的待确认原始记录以及用户修改后的副本名、收入、支出和
  特殊掉落。确认、拒绝和删除时同步移除；撤销/恢复会整体替换该表。
- 手动“扫描本 CD”仍扫描当前 Profile 全部未归档角色。定时自动扫描只选择最近 10 分钟内聊天数据库或
  JCL 有写入的账号，状态栏显示活跃账号数量。
- `MingYiCombatLogReader` 把解析结果写入 `data/cache/jcl-evidence-v1.json`，最多保留 5000 个仍存在的文件。
  文件长度、UTC 修改时间或地图 Boss 配置变化时缓存自动失效。缓存文件可删除且不进入总数据备份。
- 收入与支出截断后均为 0 的记录不会写入待确认表；旧的零金额候选和已不属于 Profile 的候选会在加载时清理。
