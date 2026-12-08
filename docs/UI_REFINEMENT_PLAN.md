# 账本 UI 精修计划

> 作者：Claude（设计负责）　创建：2026-07-23
> 本文是我自己的执行计划。设计方向由我决定；`claude design.md` 的**功能与结构事实**采纳，
> 其**视觉约束（圆角≤8px、禁半透明/装饰、卡片仅用于重复对象）不采纳**——那是协作者为方便
> 测试做的临时改动，会把观感做硬。

## 0. 视觉基线（我定的，不再反复）

保留并贯彻：**半透明毛玻璃卡 · 碑刻打光文字 · 门派色换肤 · 扁平胶囊 · SVG 勾选框 · 圆角 14–20**。
收入红 `#E06B62` `+`、支出绿 `#7FB685` `-`、净结算按正负取色。金额只显示整数金。

采纳的产品事实：六个一级页签（含团牌）、黑本已删、JCL 链路、10 人双 CD、276px 卡片架构、
Profile 隔离、「物品获得」文案、§13 的 16 个状态。

---

## 1. 扫描结果（24 项）

### A. 内容重叠 / 看不清
| # | 位置 | 问题 |
|---|---|---|
| A1 | `LedgerView.xaml:538-541` | 待确认卡 CheckBox 与副本名**同在 Row0** 且标题居中 MaxWidth=210。可用宽 248 → 标题左缘 19px，CheckBox 约 22-25px，**直接压住标题** |
| A2 | `LedgerView.xaml:553-559` | 中央大数字 `Row=1 RowSpan=2` 居中，与 Row1 角色名/收入、Row2 门派名**同层重叠**；长名或大金额必撞 |
| A3 | `LedgerView.xaml:535-536` | 4 行**固定 30px**；MoneyText 内嵌图标高 = FontSize×0.95，125%/150% 下裁切 |
| A4 | `LedgerView.xaml:721` | 概览 6 指标 `UniformGrid Rows=1 Columns=6`；1100px 下每卡内容仅约 123px，`FontSize=22` 六位金额必裁 |
| A5 | `LedgerView.xaml:866` | 月报 `Columns=5`、`FontSize=24`，同上 |
| A6 | `:210-215 / :258-267` | 本周目标与 Boss 矩阵**固定列宽**（210/176 + 116/92×N），角色多即横向溢出，横滚变成主交互 |
| A7 | `:211 vs :227`、`:261 vs :293` | 表头与数据行是**两个独立 ItemsControl**，靠手写相同固定宽度对齐——改一处就错位 |

### B. 僵硬
| # | 问题 |
|---|---|
| B1 | 全项目**零 Storyboard**。卡片悬停、Expander、Boss 圆点、按钮按下、视图切换全是瞬变（页签已修） |
| B2 | Expander 展开/收起无高度动画（WPF 默认就没有） |

### C. 不符合人类操作
| # | 位置 | 问题 |
|---|---|---|
| C1 | `:561-563` | 卡片 `编辑/导入/拒绝` **仅悬停可见** → 键盘完全不可达；且绑 `IsMouseOver, AncestorType=Border` 语义模糊 |
| C2 | `:316` | Boss 圆点非编辑态**仍是 `Cursor=Hand`** → 误导，点了没反应 |
| C3 | `:642, :784` | 详尽/概览明细**只能双击展开**，无可见展开箭头，不可发现 |
| C4 | `:918` | 状态栏钉在最底部，反馈离操作点极远 |

### D. UI 逻辑混乱
| # | 位置 | 问题 |
|---|---|---|
| D1 | `:175-181` + `.cs:67-70` | 视图切换**双轨**：Command 改 VM 状态，Click 又直接改 Visibility，两套真相 |
| D2 | `:331-334` | 空态覆盖层盖住**两个视图**，却只绑 `WeeklyCdRoleRows.Count=0` → Boss 详情有内容时也可能被盖 |
| D3 | `:680` | 详尽空态用 `Card` 覆盖在同为 `Card` 的表格上 → **两张卡叠加**，边框阴影重影 |
| D4 | `:355→376/417` | **三层嵌套 Expander**；且「已拒绝」被塞进「扫描与数据源」内，语义不属，文档也定为平级 |
| D5 | `:465-470 / :701-706` | 撤销/恢复在两页重复出现，位置不一致 |
| D6 | 详尽/概览/团牌/月报 | 仍是 DataGrid，与自动记账的卡片语言割裂 |
| D7 | `:357` | `Expander MinWidth=720` 在 1100px 窗口强制撑宽 |
| D8 | 全文 27 处 | **硬编码** `IndianRed`/`MediumSeaGreen`，不走 Token；而 `LedgerDesignStyles.xaml:143` 的 `IncomeCellText/ExpenseCellText` 是死代码 |
| D9 | `:501` | **`SurfaceRaisedBrush` 未定义**（Theme/ 全局无此键）→ 卡片悬停背景静默失效，只有边框在变 |

### E. 金额控件与图标
| # | 位置 | 问题 |
|---|---|---|
| E1 | `MoneyText.cs:85` | 两个图标写死同一 **25:18** 宽高比；重绘后比例不同就变形 |
| E2 | `MoneyText.cs:45` | `Rebuild()` 只在 Loaded/属性变化触发，**FontSize 变化不重算**图标尺寸 |
| E3 | `MoneyText.cs:75` | `ToolTip` 被无条件覆盖，调用方设的 Tooltip 被吃掉 |
| E4 | `MoneyText.cs:73` | 砖>0 且余数=0 时显示「2砖0金」 |

---

## 2. 动效规范（统一，全站照此）

- **时长**：微交互（悬停/按下）120–140ms；状态切换（选中/视图）160–180ms；展开折叠 200–240ms。
- **缓动**：进场 `CubicEase EaseOut`，退场 `CubicEase EaseIn`。
- **分层原则**：悬停与选中各用**独立叠底元素**，绝不在同一属性上叠两条 Storyboard（会互相覆盖 → 跳变）。
- **不动共享画刷**：禁止对 `DynamicResource` 画刷做 `ColorAnimation`（会污染全局），一律动 `Opacity`。
- **位移克制**：最多 `translateY(-1px)` 或轻微缩放，不做弹跳。

## 3. 布局规范

- 动态文本**禁止固定行高**：一律 `MinHeight` + `Auto`。
- 指标卡从 `UniformGrid` 固定列改为**自适应换行**，窄窗口换行而非裁切。
- 矩阵表头与数据行**共用列宽**（`Grid.IsSharedSizeScope` + `SharedSizeGroup`），消除手写宽度错位。
- 卡片内**分层不重叠**：中央大数字降为背景底纹层，文字始终在其上且有独立行。
- 收支色全部走 Token，删除硬编码。

---

## 4. 执行阶段与状态

### ✅ 本轮已完成（构建 0/0，102 测试全过，已发布 dist）

| 项 | 处理 |
|---|---|
| 导航 | 悬停展开 42↔160px 面板 → **常驻 48px 紧凑头**，页签始终可见；删除 `PreviewMouseMove` 命中测试等三套互斥处理器 |
| 页签动效 | 140/180ms + CubicEase；hover 与 selected **各用独立叠底层**，避免同属性动画互相覆盖 |
| D9 | 补 `SurfaceRaisedBrush`（DesignTokens 默认值 + AccentTheme 运行时按门派重算）——原先未定义，卡片悬停背景静默失效 |
| A1 | 卡片头行改三列（勾选/标题/等宽占位），标题真正居中且不再压住勾选框 |
| A2 | 件数水印移到**最底层**（声明提前 + `ZIndex=0` + 不吃命中测试）+ 降透明度，文字行加右边距避让 |
| A3 | 4 行固定 30px → `Auto` + `MinHeight` |
| A4/A5 | 概览 6 卡 / 月报 5 卡：`UniformGrid` 固定列 → `WrapPanel` + `MetricCard`(MinWidth 190) 自适应换行 |
| D1 | 删除 `Click` 处理器——它给 `Visibility` 赋**本地值**，优先级高于 Style Setter，**第一次点击后 DataTrigger 永久失效** |
| D2 | Boss CD 空态改 `MultiDataTrigger`，只在「本周目标」视图且无角色时才盖 |
| D3 | 详尽空态去掉 `Card` 样式，不再与表格卡叠出双层边框/投影 |
| D7 | 去掉 `DockPanel MinWidth=720` |
| D8 | 27 处硬编码 `IndianRed`/`MediumSeaGreen` → `IncomeBrush`/`ExpenseBrush` Token |
| C1 | 卡片操作行常驻（可 Tab 聚焦）+ 0.5↔1.0 淡入淡出；绑定改 `ElementName` 精确指向卡片 |
| C2 | Boss 圆点手型光标只在「编辑进度」开启时出现 |
| P5 图标 | **重绘金币 + 金砖**：统一金色梯度/左上光源/描边权重，4× 超采样。金砖改**元宝**船形剪影（方条在 16px 下必读成纸箱），与圆币在小尺寸一眼可分 |
| E1/E2/E3 | `MoneyText`：去掉写死的 25:18（换比例图标会变形）→ 只给高度、按图片自身比例自动算宽；高度改**绑定** FontSize（DPI/响应式变化跟随）；Tooltip 只接管自己写过的 |

### 🔍 实机视觉验证（本轮首次做成：启动 dist 版、UIA 探测 + 逐屏截图）

方法：PowerShell 启动 dist exe → UIA 枚举元素 → 按窗口比例坐标点击各页签 → `CopyFromScreen` 截图。
两个踩坑记下来备用：① PS 5.1 按 ANSI 读无 BOM 的 .ps1，脚本里出现中文路径/中文查找串会静默失效，
脚本要保持纯 ASCII；② 账本的 TabItem **不在 UIA 树里**（只有左侧模块 rail 的 6 个），
所以页签切换只能用坐标点击，不能靠 UIA 查名字。

截图查出 5 个**构建期发现不了**的问题，均已修复：

| 问题 | 根因 |
|---|---|
| 六个一级页签**竖排成一列** | 页签放在 `Auto` 列、说明文字占 `*` 列；窄窗口下 Auto 列被挤到只剩一个页签宽，WrapPanel 于是逐项换行。改放 `*` 列并删掉说明文字 |
| 卡片「编辑」按钮渲染成乱码疙瘩 | 又踩 MaterialDesign 隐式 `ToggleButton` = 固定尺寸开关 的坑。新增 `LedgerToggleChip` 自带完整 Template（不 BasedOn MD） |
| 详尽「日期时间」被裁 | 105px 装不下 `MM-dd HH:mm`，显示成 `07-22 03:3`。→ 135px |
| 表头压成 `选...` / `装...` | 54/55px 太窄 → 66/72px，并把「装备」改名「物品」（与正文「物品获得」一致） |
| 展开箭头列空白不显示 | `PackIcon` 的 `Kind` 走 Style Setter 实机不渲染；改用文本字形 `›`/`⌄` |

### ✅ 第二轮（用户看实机截图后的四点反馈，均已实机验证）

| # | 反馈 | 处理 |
|---|---|---|
| 1a | 详尽应单击展开、再单击收起（不是双击） | `DetailRow_Click`（`PreviewMouseLeftButtonUp`）单击整行切换；跳过点在按钮/勾选框/输入框/明细区内部的情况。实机点 副本 单元格已确认展开 |
| 1b | 原始聊天证据无法往下滚 | 证据 `TextBlock` 包进 `ScrollViewer MaxHeight=220` |
| 1c | 展开行日期/图标没对齐，像根杂散标记 | 展开箭头改两个 `PackIcon`（Kind 直写）+ **清零该列 DataGridCell 内边距**（默认内边距把 26px 图标挤成一条细线，放大验证过）；现渲染为清晰 `>`/accent `⌄` |
| 2 | 自动记账角色名大一号 | CharacterName `FontSize=15` |
| 3+4a | 概览应与导入一样是卡片（表格留给双击进入的明细） | 概览 总览 每日 DataGrid → **场次卡 WrapPanel**；单击=勾选、双击=展开明细（`IsExpanded` + `OverviewCard_MouseDown`）。实机确认卡片化 |
| 4 | 两处卡片用同一格式、改一处两处变 | 抽出共享 `SessionCard` 外壳样式（玻璃底+悬停+选中），自动记账与概览卡片共用 |
| 4b | 悬停太久才出信息 | `SessionCard` 加 `ToolTipService.InitialShowDelay=120`，几乎即时 |

顺带修的实机 bug：`OverviewSessionGrid_MouseDoubleClick` 已删（孤儿）；详尽列宽 105→135（日期不再裁）、表头 54/55→66/72（不再 `选...`/`装...`）、「装备」→「物品」。

### ✅ 第三轮（再一批六点反馈，均已实机验证）

| # | 反馈 | 处理 |
|---|---|---|
| 1 | 详尽滚轮一格跳太远 | DataGrid `ScrollViewer.CanContentScroll="False"`——默认按整项滚，展开行很高时一格跳一大截；改按像素平滑滚 |
| 2 | 金砖不要放倒 | 重绘为**正面金条**（下宽上窄梯形+薄顶面），不再是躺平的等距砖 |
| 3 | 概览卡片：悬停看详尽/单击展开/双击跳详尽 | 卡片加 detail Tooltip（悬停即时）；`OverviewCard_MouseDown` 改单击=展开(IsExpanded)、双击=跳详尽标签(SelectedLedgerTabIndex=2)；点勾选框不触发 |
| 4 | 本周目标应与 Boss 详情同向（角色在上/副本在侧） | 新增 `WeeklyCdCharColumns`+`WeeklyCdRaidRows`(转置)；XAML 重排成 角色列×副本行 状态矩阵。实机确认转置 |
| 5 | 所有角色名跟门派染色，未知门派不染色 | 新增 `NameBrushForSect`(认得出→UI强调色/认不出→#ECECEC 白)；`BuildSectByCharacterName` 从名册按名解析；铺到 待确认卡`NameBrush`、概览卡/详尽`CharacterSectBrush`、本周目标&Boss详情列头。实机确认 |

### ✅ 第四轮（两点小修）

| 反馈 | 处理 |
|---|---|
| 角色服务器被截断（`斗转星...`） | 根因：列头第二行「Server + Sect」两个挤一行，名字已按门派染色→Sect 文字冗余。去掉 Sect 文字、只留 Server 且允许换行不截断，列宽 92→104。本周目标 + Boss 详情都改。实机确认 `电信区 / 斗转星移` 完整显示 |
| Boss 详情角色名也要染色 | 列头名字 `Foreground` 从固定 AccentBrush 改 `SectBrush`（跟本周目标一致）。实机确认 |

**待办**：金币想用用户给的参考图直接替换——但聊天里贴的图我拿不到文件，需用户把图存成 PNG 给路径（或后续给更详尽的图文件），到手直接丢进 `Assets/Money/`。

### ✅ 第五轮（换真图标 + 门派第三行 + 月报 + 拆三层嵌套）

| 反馈 | 处理 |
|---|---|
| 金币直接用用户给的图 | `jx3 resources\coin.png` 是 4 图标白底横排。写脚本 flood-fill 从四周去白底（停在图标深描边，不留光晕），切出 金砖/元宝/铜币 三个，覆盖 `Assets\Money\{zhuan,jin,tong}.png`。月报 KPI 已见真图标 |
| 门派卸到第三行 | 列头改三行：角色名(门派色)/服务器/门派(门派色)。本周目标 + Boss 详情都改。实机确认服务器完整、门派独立第三行 |
| Boss 详情也染色 | 列头名字 Foreground AccentBrush→SectBrush（上一轮已做，这轮门派第三行也同色） |
| 做月报 | 六个月趋势 数值列表→**柱状图**(正红负绿，柱高归一)；支出分类 DataGrid→**条形图**(宽度归一)；本月之最补齐 上月环比/最高工资/最大消费/掉落数量与估值。新增 `MonthlyTrendBars`/`MonthlyExpenseBars` VM + `CategoryLabel` 中文映射。实机确认 |
| 拆三层嵌套 Expander | 自动记账「扫描与数据源」里套的「数据源状态」「已拒绝」提到同级——三个平级折叠条。实机确认 |

### ⏳ 未完成（下一轮）

| 项 | 说明 |
|---|---|
| D4 | 「已拒绝」仍嵌在「扫描与数据源」内（三层 Expander）。拍平需新增一行并重排 `Grid.Row`，改动面较大 |
| D5 | 撤销/恢复在自动记账与概览重复出现，位置不一致 |
| D6 | 详尽/概览/团牌/月报仍是 DataGrid，与自动记账卡片语言割裂（工作量最大，属"详尽重做"主线） |
| C3 | 双击展开缺可见指示（展开箭头列） |
| C4 | 状态栏仍钉在最底部，反馈离操作点远 |
| A6/A7 | 两个矩阵仍是手写固定列宽、表头与数据行分离；应改 `SharedSizeGroup` |
| B2 | Expander 展开/收起仍无高度动画 |
| E4 | 砖>0 且余数=0 时显示「2砖0金」（未改，避免动到已有测试的显示语义） |

> 优先级依据文档：`详尽 > 概览 > 月报 > Boss CD 矩阵 > 团牌/总数据`；自动记账保持卡片信息架构不推翻。
