# 剑网3本地数据格式研究

最后更新：2026-07-16

本文记录 `JX3BackupSwitcher` 对当前剑网3重制版客户端本地文件的实测结果。样本来自
`G:\JX3\bin\zhcn_hd`。结论分为“已验证”“可实现但尚未接 UI”“仍需逆向”，避免后续
仅凭文件名猜测数据含义。

## 1. 当前结论

| 数据 | 位置 | 状态 | 可做功能 |
|---|---|---|---|
| 游戏完整设置 | `userdata/<账号>/<大区>/<服务器>/<角色>/userpreferences.jx3dat` | 已解析 | 按顶层键查看、分类备份、合并恢复 |
| 游戏宏和声音等自定义数据 | 角色目录 `custom.dat` | 已解析 CNDK/Lua | 宏提取；还可继续展示声音等细项 |
| 键位保存索引 | 角色目录 `hotkey.data` | 已解析 CNDK/Lua | 显示键位历史文件和日期 |
| 剑心插件启用状态 | 角色目录 `addon.jx3dat` | 已解析 CNDK/Lua | 可按角色显示每个插件开关 |
| 商城外观缓存 | 角色目录 `CoinShopOutfitData.jx3dat` | 已解析 CNDK/Lua | 可读取外观列表；更像缓存，不建议默认跨角色恢复 |
| 茗伊设置 | `interface/my#data/<账号>/config/settings.db` | 已验证 SQLite + 二进制 Lua 值 | 已逐项显示并备份 config |
| 茗伊角色用户数据 | `.../userdata/userdata.db` | 已验证 SQLite + 二进制 Lua 值 | 角色映射、聊天切换、密聊历史 |
| 副本 CD | `!all-users@zhcn_hd/userdata/role_statistics/dungeon_stat.v3.db` | 已解析 | 角色副本进度/CD |
| 装备、背包快照 | 同目录 `equip_stat.v4.db`、`bag_stat.v4.db` | 已验证 SQLite | 装分、装备套装、物品和银行统计 |
| 茗伊聊天 | `.../userdata/chat_log/chatlog_*.v2.db` | 已解析 | 金币、拍卖、结算聊天还原 |
| 茗伊金团 | `.../userdata/gkp/*.gkp.jx3dat` | 容器和加密算法已定位，缺业务密钥 | 目前用文件名 + 聊天还原；直接解密后可得到完整掉落/账目 |
| 茗伊战斗日志 | `.../userdata/combat_logs/*.jcl` | 文件名与 GBK 正文均已解析 | 副本、地图 ID、首领、击杀/灭团、时间与 Boss CD 证据 |
| 剑心设置 | `interface/JX#DATA` | 明文 Lua | 可逐项读取，当前已整目录备份 |
| 菜盘/LM 设置 | `interface/lm#data/<账号>/config/settings.db` | 与茗伊相同的 SQLite/BLOB | 已逐项显示并备份 config，不含邮件 |
| SG 角色数据 | `interface/SG#data/<guid>.jx3dat` | AES SaveData，长度 `16n+1` | 业务密钥未知；已做原文件备份恢复 |
| 客户端全局画面/声音 | `config.ini`、`engineoptionsnap.ini`、`userdata/custom.dat` | 已验证 | 已备份恢复；`config.ini` 排除并保留目标 Login 段 |
| NPC/采集点数据库 | `npc_doodad_rec.v5.db` | 已验证 SQLite | 地图 NPC/采集点，不属于用户设置 |
| 玩家备注 | `player_remark.v4.db` | 已验证 SQLite | 可备份玩家备注；属于用户数据而非缓存 |

## 2. CNDK Lua 文件

角色目录中的以下文件使用同一明文容器：

- `custom.dat`
- `hotkey.data`
- `userpreferences.jx3dat`
- `userpreferencesasync.jx3dat`
- `addon.jx3dat`
- `CoinShopOutfitData.jx3dat`

结构（小端）：

```text
0x00  4 bytes  ASCII "CNDK"
0x04  4 bytes  CRC32(payload)
0x08  4 bytes  payload length
0x0C  4 bytes  payload length（重复）
0x10  N bytes  Lua 文本，实测以 "return {" 开头
```

已验证示例：

```lua
-- addon.jx3dat
return {
  tAddonState={
    ["JX/JX_SchoolAssist"]=false,
    ["JX/JX_Target"]=true,
    ["JX/JX_Buff"]=false
  },
  bEnableOverdue=false,
  szRoleAddonVersion="1.0",
  nVersion=2
}
```

`CndkLuaFile` 已能读取、写回和校验该格式。写回必须重算 CRC32，并保持两个长度字段一致。

## 3. userpreferences 的细粒度设置

当前角色样本包含 1124 个唯一顶层键。主要分组：

| 前缀 | 数量 | 含义 |
|---|---:|---|
| `GasFieldVisibleSetting` | 241 | 气场/效果可见性 |
| `Hotkey` | 202 | 快捷键 |
| `UISetting` | 137 | 系统 UI/显示选项 |
| `MiddleMap` | 82 | 地图筛选 |
| `ActionBar1/2/...` | 248+ | 技能与动作栏摆放 |
| `OnlineFrameAnchor` | 54 | 原生及插件窗口锚点 |
| `ChatPanel` | 12 | 聊天频道面板 |
| `QuestTrace*` | 15 | 任务追踪 |
| `VideoSetting` | 4 | 画面相关设置 |

当前 `UserPrefsSectionService` 已按顶层 Lua 表安全切分，但现有路由仍较粗：

- `Hotkey[/_]` -> 快捷键
- `OnlineFrameAnchor[/_]`、`HideActionBarBg[/_]`、`OpenActionBar[/_]` -> 界面布局
- `ActionBar*`、`BarBind_*` -> 技能/动作按钮
- 其余全部 -> 显示/聊天/插件

后续可以把“显示/聊天/插件”细分为画面、聊天、地图、任务、战斗提示、气场可见性、插件窗体，
同时在恢复层仍可映射回现有大模块，保持备份包兼容。

### 3.1 角色目录之外的游戏设置

当前备份器主要从角色目录取文件，但以下真实设置位于更高层：

- `zhcn_hd/config.ini`：窗口/分辨率、全屏、刷新率、鼠标缩放、几百项渲染参数、声音、登录显示、
  UI 画质选项。它也含 `[Login] Account/RememberAccount`，跨机器备份时必须默认排除登录字段。
- `zhcn_hd/engineoptionsnap.ini`：当前前向渲染、阴影、植被、相机距离等少量快照值。
- `zhcn_hd/userdata/custom.dat`：CNDK/Lua，实测包含完整声音设置和录像参数。
- `zhcn_hd/userdata/config.dat`：CNDK/Lua，包含区服、服务器、账号记忆、CG/EULA 状态；有隐私字段，
  不应跟普通“画面设置”一起默认同步。
- `zhcn_hd/userdata/customconfigure.dat`、`customEnter.dat`：CNDK/Lua，全局自定义/入口状态。
- `zhcn_hd/userdata/<账号>/config.dat`、`custom.dat`：账号级 CNDK/Lua 数据。

建议新增“本机画面/声音设置”模块，只选择性备份 `config.ini` 的画面/声音节和全局 `custom.dat`；
登录账号、区服历史、机器性能检测、缓存和 DXVK shader cache 不默认备份。

## 4. 茗伊 SQLite 与二进制 Lua 值

### 4.1 `config/settings.db`

表结构：

```sql
CREATE TABLE data (key NVARCHAR(256), value BLOB)
```

37 个账号目录中实测汇总出 156 个唯一设置键、720 条记录。代表性键：

- `MY_GKP.bMoneySystem`
- `MY_GKP.bMoneyTalk`
- `MY_GKP.aSubsidies`
- `MY_GKPLoot.bOn`
- `MY_GKPLoot.anchor`
- `MY_ChatLog.bAutoConnectDB`
- `MY_ChatLog.tUncheckedChannel`
- `MY_CombatLogs.bEnable`（新版）/ `MY_CombatLogs.bEnableInDungeon`（旧版）
- `MY_RoleStatistics_DungeonStat.bSaveDB`
- `MY_Cataclysm.*`（团队框架大量细项）
- `MY_LifeBar.*`、`MY_Notify.anchor`、`MY_Recount.*`、`MY_TeamMon.*`

这证明备份器当前复制 `config` 目录确实会带走茗伊设置，但尚未把设置逐项解码给用户查看/比较。

### 4.2 二进制值编码

每个 BLOB 是一个类型标记驱动的 Lua 值。设置 BLOB 外层通常为：

```lua
{ v = "", d = <实际设置值> }
```

已确认标记：

| 字节 | 类型 | 后续数据 |
|---|---|---|
| `0x74` (`t`) | table | `uint16` 项数，随后为成对 key/value |
| `0x73` (`s`) | string | `uint16` 字节数 + 原始字节（中文样本为 GBK/CP936） |
| `0x62` (`b`) | boolean | `int32`，0/1 |
| `0x6E` (`n`) | number | IEEE-754 `double` 8 字节 |

例：`MY_GKP.bMoneySystem` 的 19 字节 BLOB 可解为 `{v="", d=true}`。

已用上述四种标记遍历本机 39 个 `settings.db`：720/720 条记录全部完整解码，未出现未知标记或
尾随字节。实现位于 `MingYiLuaValueReader` 和 `MingYiSettingsReader`；后者会自动拆掉 `{v,d}`
包装并返回实际设置值。

### 4.3 其它数据库

- `userdata.db`: `MY_RoleStatistics_RoleStat.tAlertTodayVal`、`MY_ChatSwitch.tChannelCount`、
  `MY_ChatSwitch.aWhisper`。
- `dungeon_stat.v3.db`: 角色、副本进度、装分、更新时间。
- `equip_stat.v4.db`: `OwnerInfo` 与每套装备的 `EquipItems`。
- `bag_stat.v4.db`: `OwnerInfo`、`BagItems`、`ItemInfo`，可统计背包/仓库。
- `chatlog_*.v2.db`: `ChatInfo` 与 `ChatLog(hash,type,time,talker,text,msg)`。
- `player_remark.v4.db`: 玩家 GUID、服务器、名字、备注。

### 4.4 剑心、LM 与 SG

`JX#DATA` 当前样本都是无 CNDK 头的明文 Lua（中文为 CP936），包括：

- `CustomData.jx3dat`：大量 `JX_<Module>.<setting>` 开关/数值。
- `skillcastmode/CastModeData.jx3dat`：心法/技能施法模式。
- `skillnotice/<guid>.jx3dat`：按角色保存的技能提醒。
- `targetlist/CustomMod.jx3dat`、`FocusTarget.jx3dat`：目标列表和焦点目标。
- `CrossInfo/CrossBossInfo.jx3dat`：跨服首领历史，属于历史数据而非纯设置。

`lm#data` 的 `settings.db` 与茗伊共用二进制 Lua 值格式，本机已出现 9 个设置键，例如
`LM_Notify.anchor`、`LM_AdventureStatistics.bSaveDB`、`LM_Monster.bEnableCD`。此外 `mail_log.db`
明确保存邮件标题、正文、金币、价格、附件和时间，属于敏感历史数据，必须独立勾选且默认关闭。

`SG#data/<guid>.jx3dat` 的样本长度固定为 49（`16n+1`），属于同一 AES SaveData 外层，但每个角色
密文不同且业务密钥未知。

## 5. `.gkp.jx3dat` / 加密 SaveData 容器

2026-07-24 团长实测：未归档的实时团账保存在 `userdata/gkp/current.gkp.jx3dat`，
离开副本后仍可能只保留 `current` 而没有带日期的归档文件。当团长未广播最终“每人底薪”时，
聊天库仍可通过以下证据还原：

- 团长的“将装备以 X 金记录给了某人”可标识团长角色。
- 全团“花费 X 金购买了装备”可还原成交额和掉落明细。
- 拍卖结束后的 `MSG_MONEY` 大额变化可作为团长实际到账；前面每个 Boss 重复出现的小额金钱要排除。
- `ChatLog.text` 中的金钱原始数值实测为 `1/100 金`；应优先解析 `ChatLog.msg` 的
  `Text_Gold` / `Text_Silver` / `Text_Copper`。例如 `text=你获得：234000`在 `msg` 中是 `Text_Gold=2340`。
- 10 人连刷可能完全没有“向团队里追加资金”，但聊天会有“某队员进入了范阳夜变/敖龙岛/狼牙堡·狼神殿”。
  该消息可作为场次起点，下一条进入副本消息是上一场的结束边界。成交总额除以 10 与拍卖后团长 `MSG_MONEY`
  完全相等时，可确认为团长工资。2026-07-25 戍月实测三场为 `2800/10=280`、`3200/10=320`、`2100/10=210`。

### 5.1 已确认的 AES 外层

历史金团文件、`current.gkp.jx3dat`、`role_stat.jx3dat` 都满足：

```text
encrypted length = 16 * n + 1
```

`KGUIX64.dll` 反汇编确认：

1. 明文补零到 16 字节边界。
2. 按 CBC 方式逐块异或并 AES 加密。
3. 文件末尾追加 1 字节，记录补齐的字节数。
4. 解密时先处理前 `16*n` 字节，再按末字节截断。

密钥派生函数：

```text
derived = MD5(UTF8(plugin_key) + "2RSDGFGDSGH34SFS")
AES key = derived
AES IV  = derived
```

游戏代码会重复计算 MD5，但每轮输入相同，最终 key/IV 相同。AES 是 128 位。

### 5.2 AES 内层 SaveData 容器

解密后的前 4 字节应为：

```text
[CRC flag][compression flag]DK
```

其中 CRC flag 为 `C` 或 `N`，compression flag 为 `F` 或 `N`。随后保存原始长度、可选压缩长度、
CRC 和序列化数据。压缩函数在游戏中对应 LZO。

### 5.3 当前阻塞点

`MY_GKP` 传给 SaveData API 的 `plugin_key` 位于当前加密/打包后的插件 Lua 中。已尝试插件名、模块名、
角色名、账号、文件名和路径等常见候选，均未得到合法 `[CN][FN]DK` 文件头。

进一步从当前 `MY_GKP` 的 UI、语言包、manifest、文件名和路径提取并组合了 20,327 个候选，也没有
合法文件头。因此 key 不是可见资源中的简单模块名/路径。插件的 28 个 `src.*.lua` 样本共享相同
8 字节密文头，说明源码由客户端认可的统一封装器处理；`manifest.key`/`publisher.key` 更像 256 字节
RSA 签名材料，不能直接当作 SaveData 的 AES key。

下一条可靠路线是：

1. 继续逆向 `MY_GKP` 的加密 Lua 载入格式，取得调用参数；或
2. 游戏运行并加载金团模块时，只读观测传入 AES 函数的 key；或
3. 找到相同版本插件的未加密源码/符号。

在业务密钥取得前，不能伪称已直接解析 GKP 内容。2026-07-19 新生成的文件仍全部满足 `16n+1`，
头部与可打印字符呈高熵分布；开启插件只让文件内容增加，并未暴露业务密钥。当前账本扫描器只使用
GKP 文件时间/文件名补充副本名，金额和本人装备均从聊天数据库读取，不再显示推断掉落件数。

AES 外层已实现为 `Jx3EncryptedSaveData`，包括长度/裁剪校验、客户端一致的 MD5 派生和 SaveData
四字节头验证。拿到业务密钥后可直接接入扫描器，剩余工作是解析/解压 SaveData 内层。

### 5.4 JCL 战斗记录（2026-07-23）

战斗记录文件名包含开始时间、地图 ID 与 Boss 模板 ID，正文使用 GBK。当前解析器读取事件类型
`1/5/7/8/9`，综合以下证据判断击杀：配置 Boss 的直接事件、宝箱生成、战斗状态结束、血量归零、
分身离场时间，以及真实 Boss 实体路径/复活事件。单纯进入战斗或日志结束不会被当作击杀。

茗伊新版开关为 `MY_CombatLogs.bEnable`，旧版为 `MY_CombatLogs.bEnableInDungeon`。此开关只影响之后是否生成 JCL，不能补写旧副本。
待确认记录按同地图两小时内聚合，再与聊天结算按账号、角色和时间窗合并；因此 JCL 负责 Boss/CD，
聊天负责确定金额和本人获得物品。纯 JCL 可以生成金额为 0 的可编辑候选，纯聊天则不会补造 Boss。

## 6. 六个目标角色的现状

用户提出：戍月、衍天、断宿、甜甜小草莓酱、恰一口策策、日天帝。

- 本地没有字面角色名“衍天”；对应衍天宗角色是“灾星”。
- 六个实际角色（把衍天映射为灾星）在 `dungeon_stat.v3.db` 都有近期副本数据。
- 五个角色和灾星都能通过聊天记录还原出账目；GKP 只补副本名。2026-07-13 之后的实机复扫可识别
  戍月、灾星、断宿、甜甜小草莓酱、恰一口策策、日天帝的工资记录。
- 连续多本共用一次结算时，聊天时间窗可能把同一结算关联给多个 GKP 文件。直接解密是消除该歧义的
  最终方案；在此之前 UI 应标记“聊天还原/可能多本合并”。

## 7. 建议的备份选项调整

建议保留现有大模块保证兼容，同时增加可展开的细项：

1. 游戏设置：界面锚点、快捷键、动作栏、画面、聊天、地图/任务、战斗显示、宏、声音。
2. 角色附加数据：剑心插件开关、商城外观缓存（默认关闭）、键位历史。
3. 茗伊配置：全局/服务器/角色设置，可进一步按 `MY_<Module>` 前缀选择。
4. 其它插件配置：剑心明文 Lua、LM 设置；SG 在取得密钥前可仅做原文件备份。
5. 茗伊用户数据：角色统计、副本 CD、装备/背包、聊天、玩家备注。
6. 历史与大文件：金团、战斗日志、邮件、普通日志、团队监控缓存，默认不随“配置备份”勾选。

恢复时应区分“设置”和“历史数据库”。设置适合跨角色同步；聊天、金团、统计和备注应默认按账号或
角色原位恢复，避免把历史归到错误角色。

### 7.1 已部署到 standalone（2026-07-16）

- 新增“鹿鸣插件配置”，仅备份每个数据目录下的 `config`，明确排除 `mail_log.db`。
- 新增“SG 插件数据”，密钥未知时仍可对 `SG#data` 做原文件往返。
- 新增“客户端画面/声音”，收集脱敏 `config.ini`、`engineoptionsnap.ini` 和全局
  `userdata/custom.dat`。恢复 `config.ini` 时保留目标客户端自己的 `[Login]`。
- 茗伊/鹿鸣 `settings.db` 解码器保留给内部自动扫描与后续规则使用，不在设置页展示原始键值表。
- 金团、聊天、邮件、角色统计等历史数据没有并入默认配置备份，避免体积和隐私风险；账本页仍可独立扫描。

### 7.2 账本扫描修正（2026-07-16）

- 金团记录以聊天结算扫描为准：以“拍团目前总收入”为结算锚点，工资严格读取“每人底薪”，向前
  关联本人购买和分配。`MSG_MONEY` 到账可能包含补贴、邮寄工资或普通出售所得，不能覆盖底薪。
- 实机只读验证识别到超过 60 场候选，覆盖甜甜小草莓酱、恰一口策策、日天帝、戍月、断宿和灾星
  （衍天角色）。没有收入或支出的纯拍卖片段不会生成账本候选。
- `dungeon_stat.v3.db` 实机共有 8 个角色、40 条角色×地图记录；Boss CD 导入会遍历所有检测到的
  游戏根，并区分“没找到数据库”与“数据库存在但读取失败”。
- 快速记账副本使用全称：25人普通阆风悬城、25人英雄阆风悬城、25人挑战阆风悬城·元心殿、
  百战异闻录、试炼之地、其他。Boss CD 完整目录不受影响。
- 待确认记录可编辑副本、收入、支出和特殊掉落；本人装备读取“本人购买了”或“分配给你/本角色”
  的物品名并保留购买价，不再展示全团掉落数。
- 游戏运行时聊天库的最新记录可能位于 SQLite `-wal`；扫描器会把主库、WAL、SHM 一起复制到
  临时目录后只读查询，避免“离线能读、游戏开着显示 0 条”。
- 账本页签拆分为 `Boss CD | 自动记账 | 手动记账 | 概览`。扫描、编辑和待确认导入只出现在
  自动记账页，手动记账不再混入扫描结果。
- 实测纯聊天得到 34 条、其中 1 组金额与时间重复；原混合模式得到 50 条，但 16 条 GKP-only
  候选存在同一金额被多个旧副本名重复认领。最终只保留“聊天结算定账、GKP 只补副本名”的模式，
  并按账号、分钟、收入和支出再次去重；GKP 文件不得单独生成账目。
- 账本数据库保留兼容字段 `drop_count`，新增 `drop_details`、`income_source`、`scan_source`。
  `rare_drop` 只表示用户选择的特殊掉落；收入分类为“工资/其他”，扫描来源为“聊天/插件/手动”。
  当前 GKP 未解密，因此自动扫描记录均如实标为“聊天”。
- 非结算 `MSG_MONEY` 按角色和日期汇总为“其他收入”。结算摘要后 5 分钟内的到账，以及金额等于
  已知底薪的消息会排除，防止工资、补贴重复计入；出售装备产生的带铜位金额会保留为其他收入。
- 概览默认本周并支持日期范围，按日期展开角色账目；收入使用红色 `+`，支出使用绿色 `-`，
  双击账目可查看本人装备与特殊掉落。旧版无意义的逐行“保存”入口和原始扫描备注不再展示。
- 自动导入只接受当前 Profile 的未归档账号；旧版 `profile_id` 为空的聊天导入会在启动时按来源账号修复。
- `my#data` 目录名使用数值全局 ID，而 Profile 归属使用登录账号；扫描器必须从 `userdata.db` 把
  全局 ID 映射回登录账号后再做 Profile 过滤。否则原始 33 条会被错误过滤为 0 条。
- 游戏根目录必须同时包含 `bin/zhcn_hd` 和 `userdata`。首次运行停留设置页，用户采用有效路径后才回首页；
  已采用路径后隐藏其他自动搜索候选。

### 7.3 筛选、批量操作与撤销（2026-07-20）

- 自动记账支持按日期范围、角色、副本、收入来源、扫描来源、收支类型和掉落类型筛选。全选、导入、
  删除只作用于当前筛选结果，避免只想导入副本工资时误选“其他收入”。
- 概览中的账目组支持勾选、全选和批量删除；同一来源的收入、支出作为一组处理，不会只删一半。
- 手动记账、自动导入、待确认删除和已入账删除都保存操作前后快照，提供最多 5 步撤销/恢复。
  快照只替换当前 Profile 的账本，不影响其它 Profile。
- 待确认删除写入 `ignored_ledger_sources`，重新扫描和重启后不会再次出现；撤销会同时恢复记录和
  忽略状态。

## 8. 外部资料

- 剑网3客服对当前目录的说明：`userdata` 保存面板、快捷键、画质、窗口、宏等，`interface` 保存插件。
  <https://kefu.xoyo.com/index.php?id=97&r=article>
- 旧版开源金团插件可用于理解账目模型，但不能代表当前 `MY_GKP` 存储格式：
  <https://github.com/herosf2006/GKP>
- 茗伊旧开源仓库/镜像只能作为模块命名参考，当前客户端模块已重做：
  <https://gitee.com/ranossy/MY>

## 9. 囊中账本调研与下一阶段取舍（2026-07-20）

实际网页 <https://www.idcombat.icu/nang/> 可完整读取。JX3BOX 介绍页
<https://www.jx3box.com/tool/109148> 当时正文接口异常，但实际网页的功能说明、各页面和更新记录可用。

参考产品最值得采用的是“一场副本一条主记录”：工资、拍装、小药、罚款、本人装备、特殊掉落、
团牌和黑本人都属于同一场次。当前实现仍以收入/支出流水保存，下一阶段必须先做兼容数据库迁移，
不能继续把结构化字段堆进备注。

已确定范围：

- 导航重组为 `Boss CD | 自动记账 | 详尽 | 概览 | 月报`，取消独立手动记账页；详尽页保留低优先级
  “补记一车”入口，应对聊天丢失和闪退。
- 自动扫描优先。导入前允许修正副本、金额、消费分类、本人装备、特殊掉落、团牌和黑本人。
- 团牌不做插件扫描和独立资料页，只提供手动文本及历史值建议。
- 支出自动分成“购买装备/物品”和“其他”；用户可把“其他”改成罚款、小药/消耗品等类别。
- 不显示或筛选扫描来源；内部仍保存来源和聊天证据用于去重、审计和重新扫描。
- 概览保留本周默认日期范围；活跃日历只展示当前月。加入收支趋势、消费构成、副本/角色收益、
  出场频次和单场盈亏分布，不做心法分布。
- Boss CD 保留现有 Boss 级解析，并增加固定周常目标、本周待打、最近六周矩阵和明确的手动编辑模式。
- 不做连续录入、复制单条、复制上周、开荒记录、NZ1、账本 JSON/CSV 迁移和合并/替换导入。
- 设置页后续增加总数据备份：导出标准 ZIP 容器的 `.jx3backup`，包含程序数据库、设置、Profile、
  宏预设、备份和快照；导入时校验清单与哈希，并重新验证游戏路径。
- 账本编辑继续使用当前 Profile 最近 5 步撤销/恢复，不另建账本恢复点系统。

完整页面、交互和视觉交付要求见仓库根目录 `claude design.md`。
