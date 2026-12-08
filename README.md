# 剑网3备份器

剑网3备份器是一个 Windows 便携式桌面工具，用来备份、恢复和切换剑网3的键位、界面与角色配置。程序数据都放在 exe 同目录的 `data/` 里，复制整个文件夹就能带走。

## 下载即用

普通用户请到 GitHub Releases 下载：

```text
JX3BackupSwitcher-win-x64-self-contained.zip
```

解压后双击：

```text
剑3备份器.exe
```

自包含版本已经带 .NET 运行时，下载后通常可以直接使用。

## 主要功能

- 自动扫描所有盘符下的 `X:\JX3`，并自动定位 `userdata`。
- 支持 `userdata\账号\大区\服务器\角色` 这类真实剑网3目录结构。
- 每个用户 Profile 独立管理 99 个保存档 Slot。
- 支持通用档、角色专用档和自动快照。
- 恢复、覆盖、删除等危险操作前自动给目标角色创建快照。
- 通用档默认不包含宏、技能/动作按钮、完整 dump，尽量避免覆盖角色技能栏。
- 技能/动作按钮模块会解析 `userpreferences.jx3dat` 里的 `ActionBar...` 条目，保存为独立快照；恢复时只合并技能摆放，不整文件覆盖。
- 宏模块会精确抽取 `custom.dat` 里的 `g_Macro`，恢复时不覆盖其它角色设置。
- 内置按 Profile 和门派/心法隔离的宏/动作栏预设管理。
- 内置截图管理：缩略图浏览、复制、删除、资源管理器定位、前后切换、缩放、裁剪副本、全屏和幻灯片。
- 保存档可以选择附带截图，默认只收录最新 20 张，数量可在截图管理页调整。
- 支持 OneDrive、Google Drive、坚果云等网盘的本地同步文件夹。
- 团本账本按 Profile 隔离：Boss CD、聊天自动记账、手动补记和日期范围概览共用同一角色归属。
- 自动账本从茗伊聊天库读取结算工资、本人购买和其它金钱变化；GKP 文件只补充副本名，避免重复生成账目。
- 自动账本支持筛选、多选导入/删除和最近 5 步撤销/恢复，待确认记录可在导入前修正金额与掉落。
- Boss CD 可读取茗伊 `dungeon_stat.v3.db`，并保留手动修正能力。
- 可备份茗伊、鹿鸣、SG 插件配置以及客户端画面/声音设置；聊天、邮件和统计历史不会混入普通设置备份。

## 如何使用

1. 打开 `剑3备份器.exe`。
2. 软件会自动扫描类似 `G:\JX3` 的游戏目录；有效根目录必须同时包含 `bin\zhcn_hd` 和 `userdata`。
3. 如果没有找到，手动选择剑网3根目录，例如 `G:\JX3`。
4. 点击“扫描”，确认角色列表中出现角色。
5. 选择用户 Profile、保存档 Slot、来源角色和模块。
6. 点击“创建备份”。
7. 恢复时选择备份版本、目标角色和模块，再点击“恢复到角色”。

恢复前软件会自动给目标角色创建快照。游戏运行时默认禁止恢复，只允许备份，避免游戏退出时把恢复结果写回覆盖。

## 团本账本

账本包含 `Boss CD | 自动记账 | 详尽 | 概览 | 月报 | 团牌` 六个视图：

- **Boss CD**：同步茗伊秘境统计与已确认 JCL，按当前 Profile 的未归档角色显示副本和 Boss 状态。
- **自动记账**：扫描本 CD 的 JCL 与聊天记录，先进入待确认列表；可以筛选、编辑、批量导入、拒绝或恢复。
- **详尽**：查看和修改已确认场次的收支、物品、特殊掉落与证据。
- **概览/月报**：按日期、副本和角色汇总已确认场次。
- **团牌**：手动维护当前 Profile 的常用团牌资料。

自动扫描以聊天结算摘要中的工资为准；JCL 用于确认击杀、Boss 和 CD，不替代聊天金额。普通到账消息可能来自邮寄、补贴或出售物品，只会在排除已知结算后作为“其他收入”候选。要启用 Boss 级自动识别，请在茗伊中开启副本战斗记录（新版设置键 `MY_CombatLogs.bEnable`，旧版为 `MY_CombatLogs.bEnableInDungeon`）。详细逆向记录和已知边界见 [`docs/JX3_DATA_FORMAT_RESEARCH.md`](docs/JX3_DATA_FORMAT_RESEARCH.md)。

自动扫描开关和间隔会随程序保存。游戏运行时，定时扫描只检查最近有聊天/JCL 写入的当前 Profile 账号；
手动“扫描本 CD”仍会完整检查该 Profile。待确认卡片的副本名、金额和特殊掉落修改会保存到本地数据库，
程序重启后继续保留。收入和支出均为 0 的记录不会生成候选。

下一阶段账本重设计以“一场副本一条主记录”为核心，完整产品和交互要求见 [`claude design.md`](claude%20design.md)。

## 截图管理

第三个“截图管理”标签页提供类似 Steam 截图管理器的本地操作：

- 自动识别游戏附近的 `ScreenShot` / `Screenshots` 目录，并检查普通客户端 `JX3\bin\zhcn\ScreenShot`、高清客户端 `JX3\bin\zhcn_hd\ScreenShot` 和幻境云图 `JX3\bin\zh\DCIM`；也支持 `SeasunGame\Game\JX3` 安装层级和手动选择目录。
- 左侧缩略图列表，中间高清预览。
- 上一张、下一张、复制到剪贴板、删除、在资源管理器中定位。
- 放大、缩小、适应窗口、框选裁剪并另存 PNG 副本。
- 全屏查看、普通幻灯片、全屏幻灯片；全屏时可用左右方向键切换，`Esc` 退出，`Space/F5` 暂停或继续。

勾选“随保存档备份最新”后，创建手动保存档时会把最新 N 张截图写入备份 zip 的 `screenshots/` 目录。截图只是附件，不会在恢复角色配置时写入角色目录；自动快照和跨角色覆盖也不会携带截图。

## 技能摆放备份

实测剑网3的技能/动作按钮摆放位于角色目录的 `userpreferences.jx3dat` 中，文件格式是带 `CNDK` 头和 CRC32 校验的 Lua 表。动作栏位置主要表现为：

```lua
["ActionBar1_Page1/1"]={5,9005}
["ActionBar2_Page1/2"]={}
```

本工具不会为了技能摆放整份覆盖 `userpreferences.jx3dat`。选择“技能/动作按钮”模块时，程序会：

1. 从来源角色抽取 `ActionBar...` 条目。
2. 写入备份包的 `special/skill-placement.json`。
3. 恢复时读取目标角色现有 `userpreferences.jx3dat`。
4. 只替换/补充对应 `ActionBar...` 条目。
5. 重新写入 CNDK 头、长度和 CRC32。

建议只在同职业、同心法或高度相似的技能栏布局之间使用这个模块。目标角色需要至少登录过一次并生成 `userpreferences.jx3dat`。

## 宏 / 动作栏预设

第四个标签页可以按 Profile 和门派/心法保存独立预设：

- 仅宏：只抽取 `custom.dat` 的 `g_Macro` Lua 表。
- 仅技能/动作栏：只抽取 `userpreferences.jx3dat` 的 `ActionBar...` 项。
- 组合预设：同时保存宏列表和动作栏，适合跨账号复制同门派布局。
- 宏编辑：可在已保存预设内新增、删除、修改宏名称、说明、图标 ID 和命令文本；保存只更新预设文件，应用到角色时仍会先自动备份。
- 宏规则：内置常用宏规则速查页，并提供打开本地完整 PDF 手册的入口。

预设保存在 `data/macro-presets/<profile-id>/`。应用前会创建目标角色完整快照；宏和动作栏都是定向合并并重算 CNDK CRC，不整份覆盖目标的其它设置。游戏运行时禁止应用。

## 网盘备份

本软件不直接登录网盘账号，而是使用网盘客户端的本地同步目录。

### OneDrive

1. 安装并登录 OneDrive。
2. 建一个同步目录，例如 `C:\Users\你的用户名\OneDrive\JX3Backups`。
3. 在软件里把“同步文件夹”设置为该目录。
4. 选择备份版本，点击“同步所选备份”。

### Google Drive

1. 安装 Google Drive for desktop。
2. 选择或新建同步目录，例如 `G:\My Drive\JX3Backups`。
3. 在软件里设置为同步文件夹。
4. 点击“同步所选备份”。

### 换电脑

1. 新电脑安装同一个网盘客户端并完成同步。
2. 下载或复制剑网3备份器文件夹。
3. 设置同一个同步文件夹。
4. 选择备份恢复到目标角色。

## 安全说明

通用档默认只勾选：

- 界面布局
- 快捷键/键位
- 显示/聊天/插件

通用档默认不勾选：

- 宏
- 技能/动作按钮
- 完整 dump / 完整 `userpreferences.jx3dat`

如果手动勾选高风险模块，恢复前请确认目标角色、职业和心法。完整 dump 和完整 `userpreferences.jx3dat` 仍然可能覆盖宏、动作栏和角色专用设置。

## 开发

需要 Windows 和 .NET 8 SDK。

```powershell
dotnet restore
dotnet build .\JX3ConfigSwitcher.sln
dotnet test .\JX3ConfigSwitcher.sln --no-build
dotnet run --project .\JX3ConfigSwitcher\JX3ConfigSwitcher.csproj
```

## 发布

普通依赖运行时版本：

```powershell
dotnet publish .\JX3ConfigSwitcher\JX3ConfigSwitcher.csproj -c Release -r win-x64 --self-contained false -o .\publish-framework-dependent
```

自包含版本：

```powershell
dotnet publish .\JX3ConfigSwitcher\JX3ConfigSwitcher.csproj -c Release -r win-x64 --self-contained true -o .\publish-self-contained
```

## 开源协议

MIT License
