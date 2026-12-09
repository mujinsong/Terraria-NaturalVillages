# Natural Villages（自然村落）开发文档

> 内部 Mod 名：`NaturalVillages` ｜ 当前版本：`0.4.2` ｜ 目标平台：Terraria / tModLoader `1.4.4`（.NET 8）  
> 相关文档：[设计规格与实现进度](VILLAGE_DESIGN.md) · [问题跟踪与修复记录](KNOWN_ISSUES.md) · [项目说明](../README.md) · [仓库规范](../AGENTS.md)

本文档面向本项目的开发者与二次创作者，完整梳理模组的架构划分、全部道具/图块/NPC/弹幕清单、20 种生态村落与混合风格、野生居民与升镇要塞、两村敌对与复仇日出征、联机同步协议、存档数据结构以及构建测试规范。

---

## 1. 架构与目录结构

### 1.1 源码布局

```text
NaturalVillages/
├── NaturalVillages.cs                  # Mod 主入口：转发自定义网络包（HandlePacket）
├── NaturalVillages.csproj              # MSBuild 项目：支持 TModLoaderPath / TAILA_TMODLOADER_PATH
├── build.txt                           # 版本（0.4.2）、作者、源码打包与 buildIgnore 配置
├── Common/
│   ├── Players/
│   │   └── VillagePlayer.cs            # 玩家级状态：掠村令/臭虫剑权限、提示冷却、入服同步请求
│   └── Systems/
│       ├── VillageBiome.cs             # 20 种生态枚举、蓝图建材、武器/护甲升级、猎户掉落、受保护结构检测
│       ├── ForestHouse.cs              # 20 生态紧凑聚落选址、双侧木门与双光源、自动修屋（TryRepairHouse）、混合风格与遗迹重建
│       ├── VillageFortification.cs     # 全生态跨屋连桥/斜坡与无重叠折返楼梯井、海洋栈桥及十户升镇城防
│       ├── ResidentPhysics.cs          # 斜坡/半砖/平台站立高度与碰撞箱净空物理
│       ├── ResidentRole.cs             # 居民 7 种职业枚举
│       ├── VillageLivelihood.cs        # 农夫（南瓜+7草药）/矿工/养殖户（3笼+产物入箱）/猎户掉落 + VillageOreHistory
│       ├── VillageMapLayer.cs          # ModMapLayer：大地图/小地图村落旗帜、全图定居居民与附近野生居民绘制
│       ├── VillageRaidGlobalNPC.cs     # GlobalNPC（InstancePerEntity）：按实体缓存袭村目标 + 活跃居民门控加速
│       └── VillageSystem.cs            # 单生态开局生村、3日黎明队列扩建、3日复活、1.5×A* 寻路、外交与持久化
├── Content/
│   ├── Items/
│   │   ├── RaiderMark.cs / .png        # 掠村令（背包拆旗与攻击居民权限）
│   │   ├── RevengeHorn.cs / .png       # 复仇号角（一次性消耗品，定次日黎明为复仇日）
│   │   └── WarDeclaration.cs / .png    # 战书（两村交互触发互相永久敌对）
│   ├── NPCs/
│   │   ├── VillageResident.cs / .png   # 居民 AI（智能战斗 A*/楼梯走位/防死胡同/防误跳）、衣装配饰与跨村战斗
│   │   └── WildResident.cs / .png      # 独立野生居民 ModNPC（保留图鉴兼容、复用楼梯走位并仅归入本生态存活村）
│   ├── Projectiles/
│   │   └── ResidentArrow.cs            # 三模式居民弹幕（打怪 / 敌对玩家 / 跨村居民，含弓/弩/火器风格）
│   └── Tiles/
│       ├── VillageBanner.cs / .png     # 20 种样式部落旗 1×3 图块与天花板锚点保护（GlobalTile）
└── Localization/                       # 9 种语言 HJSON 本地化（每种语言 54 个键值）
```

### 1.2 系统交互总览

```mermaid
flowchart TD
    Mod["NaturalVillages (Mod)"] -->|HandlePacket| VS["VillageSystem (ModSystem)"]
    VP["VillagePlayer (ModPlayer)"] -->|同步请求 / 拆旗与攻击权限| VS
    VBC["VillageBiomeCatalog"] -->|20 生态规格 / 群系检测 / 保护结构过滤| FH["ForestHouse"]
    VBC -->|城防风格| VF["VillageFortification"]
    VBC -->|草药/战利品/衣装/武器| VL["VillageLivelihood"]
    VBC -->|衣装与武器护甲升级| VR["VillageResident"]
    VS -->|选址/分阶段与混合风格建房/修屋/遗迹重建| FH
    VS -->|栈桥/地下通道/十户升镇城防| VF
    VS -->|白天生产与猎户战利品入箱| VL
    VL -->|排除玩家放置矿石| VOH["VillageOreHistory (ModSystem)"]
    VS -->|刷出村落居民/复仇日行军/夜间归位| VR
    VS -->|生成与收编野生流浪居民| WR["WildResident (ModNPC)"]
    VS -->|GetMapSnapshot / SyncMapSnapshot| VML["VillageMapLayer (ModMapLayer)"]
    VRG["VillageRaidGlobalNPC (GlobalNPC)"] -->|非Boss怪物主动袭村与接触伤害| VR
    VRG -->|非Boss怪物接触伤害| WR
    VR -->|斜坡半砖平台物理| RP["ResidentPhysics"]
    VR -->|弓/弩/火器弹幕| RA["ResidentArrow (ModProjectile)"]
    VB["VillageBanner & AnchorGuard"] -->|防拆校验/解除归属/触发敌对| VS
    RM["RaiderMark"] -->|UpdateInventory| VP
    RH["RevengeHorn"] -->|ScheduleRevengeDay| VS
    WD["WarDeclaration"] -->|DeclareVillageWar| VS
```

---

## 2. 已有内容清单（道具、图块、NPC、弹幕）

### 2.1 自定义道具（`Content/Items/`）

| 类名 | 内部路径 / 贴图 | 中文名 / 英文名 | 关键属性 | 合成配方 | 功能说明 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `RaiderMark` | `NaturalVillages/Content/Items/RaiderMark` (`32×32`) | 掠村令 / Raider's Mark | `maxStack = 1`<br>`rare = Orange`<br>`value = 5 银` | **工作台（Work Bench）**：<br>• `10 × 任意木材`（`RecipeGroupID.Wood`）<br>• `10 × 石块`（`ItemID.StoneBlock`）<br>• `3 × 火把`（`ItemID.Torch`） | 携带在背包中时（`VillagePlayer.CanHostileVillagers`，亦兼容原版**臭虫剑 `ItemID.Flymeal`**）：<br>1. 允许拆毁村屋内的**部落旗**（及旗帜正上方天花板木块）；<br>2. 允许对和平的**村落居民**造成近战与弹幕伤害。 |
| `RevengeHorn` | `NaturalVillages/Content/Items/RevengeHorn` (`32×32`) | 复仇号角 / Revenge Horn | `maxStack = 99`<br>`consumable = true`<br>`rare = LightRed`<br>`value = 25 银` | **铁砧/铅砧（Anvils）**：<br>• `8 × 任意木材`（`RecipeGroupID.Wood`）<br>• `6 × 铁锭/铅锭`（`RecipeGroupID.IronBar`）<br>• `3 × 火把`（`ItemID.Torch`） | 一次性消耗品。使用后安排**下一个游戏日黎明为复仇日**（写入世界存档 `RevengeDayScheduled` 并全服广播）；联机下 `ConsumeItem => false`，仅在服务端成功预约后向对应客户端回发 `ConsumeDiplomacyItem` 扣减一只，避免并发使用重复消耗。 |
| `WarDeclaration` | `NaturalVillages/Content/Items/WarDeclaration` (`32×32`) | 战书 / War Declaration | `maxStack = 1`<br>`rare = Orange`<br>`value = 10 银` | **工作台（Work Bench）**：<br>• `5 × 任意木材`（`RecipeGroupID.Wood`）<br>• `10 × 蛛网`（`ItemID.Cobweb`）<br>• `3 × 火把`（`ItemID.Torch`） | 1. 靠近第一座村落居民（`12` 格内）使用，在物品上记录该村落及当前世界标识（`RecordedWorldId` / `RecordedWorldUid`，经 `SaveData`/`LoadData` 与 `NetSend`/`NetReceive` 持久化同步；`v0.3.1` 缺世界标识旧战书可在原世界匹配的活跃源村重用时自动补录）；<br>2. 再靠近同世界另一座存活且未敌对的村落居民使用，校验通过后触发**两村互相永久敌对**并消耗战书（跨世界、源村已覆灭或已敌对均拒绝且保留战书）。 |

### 2.2 自定义图块（`Content/Tiles/`）

| 类名 | 类型 | 尺寸与样式 | 放置位置 | 掉落规则 | 特性说明 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `VillageBanner` | `ModTile` | `1×3` 顶部悬挂图块（图集 `360×54`，横向共 **20 种**生态样式，Style `0..19` 与 `VillageBiome` 枚举一一对应；保留 `0=森林`、`1=洞穴` 向下兼容） | 村屋天花板中央：<br>`(origin.X + 6, origin.Y + 1..3)` | **不掉落任何物品**（`CanDrop => false`，拆掉即销毁） | 1. `tileLavaDeath = false`，免疫岩浆烧毁；<br>2. 房间内存在该图块时，彻底阻止原版城镇 NPC 自动入住、邻房损毁滑入与手动挂旗入住；<br>3. 未持有掠村令/臭虫剑时免疫挖掘、爆炸与方块替换。 |
| `VillageBannerAnchorGuard` | `GlobalTile` | 保护 `VillageBanner` 顶部帧（`TileFrameY == 0`）正上方天花板方块 `(i, j)` | 任意部落旗正上方锚点块 | — | 阻止无掠村令玩家挖除天花板锚点块，无条件禁止爆炸、锤子斜坡化（`Slope`）及方块替换（`CanReplace`），配合 `On_Wiring.DeActive` 与 `On_WorldGen.KillTile` 封堵一切绕过拆旗漏洞。 |

### 2.3 自定义 NPC（`Content/NPCs/`）

| 类名 | 尺寸与帧数 | 基础与升镇数值 | 免疫与受击规则 | 衣装、配饰与职业 |
| :--- | :--- | :--- | :--- | :--- |
| `VillageResident` | 碰撞箱 `18×38`<br>4 帧（1 静立 + 3 行走） | **基础**：`lifeMax = 120`，`defense = 6`<br>**升镇护甲升级**（仅士兵/猎户且该风格含进阶护甲）：`lifeMax = 175`，`defense = 12`<br>`friendly = true`，`knockBackResist = 0.4f`，`JumpSpeed = -7.4f` | • `lavaImmune = true`<br>• `trapImmune = true`<br>• 放行敌对村落 `VillageResident`，同时放行非 Boss 敌对怪物（`VillageRaidGlobalNPC.CanMonsterDamageResident`）与敌对弹幕（排除 Boss 附近及小动物）<br>• 玩家持掠村令/臭虫剑或已与该村落敌对时可造成伤害 | • **7 种村落职业**（普通/农夫/矿工/养殖户/近战/远程/猎户）；<br>• 跳跃提升且可爬 4 格台阶，配备斜坡楼梯稳健行走与 `PlanCombatRoute` 智能战斗寻路（隔墙近距备选 + 不可达目标暂忽略 + 开门当帧不误跳）；<br>• 入籍锁定 `ResidentStyle` 与 `VisualSeed`，`GetMapTint` 提供大地图角色着色。 |
| `WildResident` | 碰撞箱 `18×38`<br>4 帧（1 静立 + 3 行走） | **基础**：`lifeMax = 120`，`defense = 6`<br>`friendly = true`，`knockBackResist = 0.4f`，`JumpSpeed = -7.4f` | • `lavaImmune = true`<br>• `trapImmune = true`<br>• 放行非 Boss 敌对怪物及敌对弹幕；允许持掠村令/臭虫剑的玩家攻击 | • 独立居民 ModNPC（在 Mod NPC 浏览器保留兼容，不再自动刷出；支持 `SendExtraAI` 同步 `residentStyle`、`visualSeed` 与 `moveTarget`）；<br>• 复用 `VillageResident.WalkNpcTowards` 楼梯行走与开门逻辑，手动/遗留个体仅纳入 `FindLivingVillageForBiome` 不拓荒建村。 |

### 2.4 自定义弹幕（`Content/Projectiles/`）

| 类名 | 贴图与碰撞箱 | 生命周期 | 三模式与三武器风格 |
| :--- | :--- | :--- | :--- |
| `ResidentArrow` | 复用原版木箭 `ProjectileID.WoodenArrowFriendly`<br>`10×10`，`penetrate = 1` | `timeLeft = 65` | 由 `ai[1]` 决定目标模式，`ai[2]` 决定武器风格（`0=弓`，`1=弩`，`2=火器`，火器带火焰粒子曳光，升镇进阶火器发射双发散射）：<br>• `ai[1] == 0`（打怪模式）：`friendly = true`，只伤可追击敌怪，排除所有小动物；<br>• `ai[1] == 1`（敌对玩家模式）：`hostile = true, friendly = false`，仅命中对 `ai[0]` 村落敌对的玩家，绝不误伤队友；<br>• `ai[1] == 2`（跨村作战模式）：`friendly = true`，`CanHitNPC` 仅对敌对村落的 `VillageResident` 返回 `true`，绝不伤友军、中立村或小动物。 |

### 2.5 20 种生态村落规格一览（`VillageBiomeCatalog`）

| 枚举值 | 生态名称 | 层次 | 主建材 / 装饰块 | 背景墙 | 远程武器 | 进阶武器 / 进阶护甲 | 升镇城防类型 | 猎户战利品池 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `0` | `Forest`（森林） | 地表 | 木块 / 灰砖 | 木墙 | 弓 | ✓ / ✓ | 地表城防 | 凝胶、晶状体 |
| `1` | `Cave`（普通洞穴） | 地下 | 木块 / 灰砖 | 木墙 | 弩 | ✓ / ✓ | 分层要塞 | 凝胶、蛛网、骨头 |
| `2` | `Desert`（沙漠） | 地表 | 光滑砂岩 / 砂岩砖 | 光滑砂岩墙 | 火器 | ✓ / ✓ | 地表城防 | 蚁狮上颚、沙块 |
| `3` | `Oasis`（绿洲） | 地表 | 棕榈木 / 光滑砂岩 | 棕榈木墙 | 火器 | — / ✓ | 地表城防 | 蚁狮上颚、珊瑚 |
| `4` | `Snow`（雪原） | 地表 | 针叶木 / 雪砖 | 针叶木墙 | 弓 | ✓ / ✓ | 地表城防 | 小雪怪皮毛、冰雪块 |
| `5` | `Jungle`（地表丛林） | 地表 | 红木 / 红木 | 红木墙 | 弓 | ✓ / ✓ | 地表城防 | 毒刺、丛林孢子 |
| `6` | `Ocean`（海洋） | 地表 | 棕榈木 / 砂岩砖 | 棕榈木墙 | 火器 | ✓ / ✓ | 海洋港堡 | 鲨鱼鳍、珊瑚 |
| `7` | `Corruption`（腐化） | 地表 | 乌木 / 黑檀石砖 | 乌木墙 | 火器 | ✓ / ✓ | 地表城防 | 腐肉 |
| `8` | `Crimson`（猩红） | 地表 | 暗影木 / 红砖 | 暗影木墙 | 火器 | ✓ / ✓ | 地表城防 | 椎骨 |
| `9` | `Hallow`（神圣） | 地表 | 珍珠木 / 珍珠石砖 | 珍珠木墙 | 弓 | ✓ / ✓ | 地表城防 | 妖精尘 |
| `10` | `Graveyard`（墓地） | 地表 | 阴森木 / 灰砖 | 灰砖墙 | 弩 | ✓ / — | 地表城防 | 蛛网、骨头 |
| `11` | `UndergroundJungle`（地下丛林） | 地下 | 红木 / 红木 | 红木墙 | 弓 | ✓ / ✓ | 分层要塞 | 毒刺、丛林孢子 |
| `12` | `UndergroundSnow`（地下雪原） | 地下 | 雪砖 / 针叶木 | 雪砖墙 | 弩 | ✓ / ✓ | 分层要塞 | 小雪怪皮毛、冰雪块 |
| `13` | `UndergroundCorruption`（地下腐化） | 地下 | 黑檀石砖 / 乌木 | 黑檀石砖墙 | 火器 | ✓ / ✓ | 分层要塞 | 腐肉 |
| `14` | `UndergroundCrimson`（地下猩红） | 地下 | 猩红石砖 / 红砖 | 猩红石砖墙 | 火器 | ✓ / ✓ | 分层要塞 | 椎骨 |
| `15` | `UndergroundHallow`（地下神圣） | 地下 | 珍珠石砖 / 珍珠木 | 珍珠石砖墙 | 弩 | ✓ / ✓ | 分层要塞 | 妖精尘 |
| `16` | `GlowingMushroom`（发光蘑菇） | 地下 | 蘑菇块 / 蘑菇块 | 蘑菇墙 | 弓 | ✓ / — | 分层要塞 | 发光蘑菇 |
| `17` | `Granite`（花岗岩洞） | 地下 | 光滑花岗岩块 | 花岗岩块墙 | 弩 | ✓ / ✓ | 分层要塞 | 花岗岩块 |
| `18` | `Marble`（大理石洞） | 地下 | 光滑大理石块 | 大理石块墙 | 弩 | ✓ / ✓ | 分层要塞 | 大理石块 |
| `19` | `Underworld`（地狱） | 地狱 | 黑曜石砖 / 狱石砖 | 黑曜石砖墙 | 火器 | ✓ / ✓ | 分层要塞 | 黑曜石、狱石 |

---

## 3. 核心游戏逻辑详解

### 3.1 20 生态定居、混合风格与特殊地形连接

1. **初始定居与生态保护（`ForestHouse` & `VillageBiomeCatalog`）**
   - 开图时调用 `SurveyWorldBiomes` 遍历全生态：先为世界中实际存在且具备合适空地的每种**地表群系**创建 **1** 座对应生态村落（`100%` 概率，优先保底森林村落 `Id = 1`）；再为每种**地下及地狱群系**以 **30%** 概率决定是否创建其唯一的村落（普通洞穴命中时优先分配 `Id = 2`）。开图完成后游戏运行期不再新创其他村落，且不再生成初始野生居民（`SeedInitialWildResidents` 为空操作）。
   - **受保护结构避让**：所有选址、施工各阶段（`CanAdvanceBlueprint`/`BuildWalls`/`BuildFurnishings`，遇新增保护区立即暂停，未动工 `Frame` 在 `UpdateConstruction` 自动重选址）、矿工采矿（`CanMine`/`TryHarvest`）与地下施工路径均通过 `IsProtectedStructureNear` 与 `CanPlaceInStructures` 严格避开**地牢**（蓝/绿/粉地牢砖及墙）、**蜂巢**（蜂巢/松脆蜂蜜块）、**丛林神庙**（丛林蜥蜴砖）、**沙漠金字塔**（天然砂岩砖+砂岩砖墙）及外部持久化保护区记录（`ProtectedStructures` 与 `OwnVillageStructures` 分开持久化，避免建村初期地块被误识别为外部保护区）。
   - **跨屋连桥、斜坡楼梯与折返平台井（`VillageFortification.TryConnectHouses`）**：全生态新屋落成后 `TryConnectHousehold` 会同时尝试连接左右最近可达邻屋（`|dx| <= 72, |dy| <= 38`）；海洋平稳水面沿用带木桩与护栏的棕榈木栈桥（`TryBuildOceanPier`），其余跨距使用带斜坡阶梯平台（`WorldGen.SlopeTile` + `SlopeDownLeft`/`SlopeDownRight`）、护栏（`FenceWall`）、支撑柱与桥面火把（仅地表）的 `TryBuildSpanConnector`；当垂直高差大于水平间距（或陡坡近邻层叠，最多支持 `36` 格高差）时自动搭建多段折返 `TileID.Platforms` 楼梯井（`TryBuildSwitchbackConnector`），并允许新建村屋在施工框架阶段安全覆写无玩家归属的跨屋平台连桥。
   - **保护区与既有通道兼容**：所有选址、修剪清理、连桥与楼梯施工轮廓均全量预检持久保护区 `CanPlaceInStructures`、玩家放置或标记图块/墙体、液体、电路与箱子，同时对已可通行的现有路线保留原样不重复改动。

2. **群系蔓延与混合风格（`HouseBlueprint`）**
   - 每户房屋在开工时锁定 `(PrimaryBiome, AccentBiome)`，居民入籍时锁定 `ResidentStyle` 与 `VisualSeed`：
     - 原有街区与原有居民永远保留开工/入籍时的风貌；
     - 若村落周边发生群系蔓延（例如沙漠村被猩红蔓延），新一轮扩建的房屋会沿用原村落 `PrimaryBiome` 的平顶与地板（如光滑砂岩），同时以蔓延群系 `AccentBiome` 的装饰块和墙体（如红砖拱门与边框）形成**混合建筑风格**，并继续沿用同一个村落 ID。

3. **分阶段施工与遗迹重建**
   - 房屋按 `Frame` → `Walls` → `Furnishings`（自动挂对应样式部落旗）→ `Complete` 施工。施工期通过 `IsConstructionGroundForBlueprint` / `IsConstructionBackgroundForBlueprint` 接纳主辅风格与群系蔓延变体地层（如沙漠+猩红沙、施工前转为神圣草的草地）；村屋宜居评分在 `CheckingVillageHouse == true` 时忽略邪恶环境扣分，确保腐化与猩红村屋可正常入住与扩建。
   - 当某村落覆灭沦为废弃遗迹后（废村仍在 `PostUpdateWorld` 驱动 `UpdateResident`，令已撤户居民在玩家远离 `> 96` 格后自动退场），其旧屋通过结构化 `GetRuinedHouses()`（含旧坐标与蓝图）开放给其他存活村落扩建；`FindSurface` 扫描地表时可穿透可证实属于遗迹的木框架等构件直达地面，同时新工地通过 `VillageOreHistory` 持久化图块/墙体归属记录仅允许拆除可证实属于旧村屋的构件与墙体（不对 `v0.3.1` 无墙归属记录的旧墙作推定归村），即使玩家使用同材质方块或墙体修补遗迹也不会误拆，遇阻时暂停或另选址；废村原址由他村重建后，拆新旗通过 `TryFindHouseholdForBanner` 优先级优先命中现存活跃村户。

### 3.2 三日黎明扩建、紧凑选址、性能优化与智能寻路

1. **三日黎明队列扩建 & 野生居民收编（`OnDawn` & `ProcessPendingVillageGrowth`）**
   - **取消自动野生流浪居民与拓荒建村**：系统不再每日定时刷出 `WildMigrant`，黎明也不再执行 85%/15% 拓荒重掷（强制 `isPioneer = false`）；为兼容旧存档与手动生成的 `WildResident`，其只会通过 `FindLivingVillageForBiome` 向所属生态的已有存活村落靠拢入籍。
   - **每 3 个游戏日黎明自动新增居民建屋**：当 `gameDay > 0 && gameDay % GrowthIntervalDays == 0`（`GrowthIntervalDays = 3`），`OnDawn()` 将所有活跃未毁村落加入持久化队列 `pendingGrowthVillageIds`；`PostUpdateWorld` 每帧调用 `ProcessPendingVillageGrowth(maxCount: 1)` 错帧推进，过滤存在未完工或未入驻房屋（`HasIncompleteHousehold`）的村落后，**地表村落 100%**、**地下/地狱村落 30%** 在本村周边预定并自动建造一户新屋（即该群系的新居民归属同一个村落）。
   - **紧凑聚落扩建、双侧开门、双光源与房屋修补**：
     - `ForestHouse.FindNewSiteForBiomeWithPreparation` 放宽地基深柱（`FoundationDepth = 12`、`OceanStiltDepth = 14`）与地形高差（`MaximumRelief = 10`）并按近及远排序锚点：Pass 1 先在紧致核心圈层（地表 `(28,42)->(48,68)`、地下 `(32,16,56,26)->(60,28,92,42)`）搜索免清理空地；受树木或岩壁阻挡时触发 Pass 2 紧凑整理模式（`AllowCompactClear = true`），地表上限收紧为 `CoreLimitX <= 220`（允许 `IsTrimmableNaturalVegetation` 安全修剪无玩家归属自然植被），地下上限收紧为 `260×110`（允许 `VillageFortification.IsCarvableNaturalTile` 安全雕琢自然岩层平台），并由 `CanAdvanceBlueprintCompact`/`BuildBlueprintStageCompact` 完成施工；同时修复 `TryBuildSwitchbackShaft` 转角着陆垂直落差，彻底避免反向斜坡台阶重叠。
     - `ForestHouse` 每户同时安装左门（`LeftDoorX = 0`）与右门（`RightDoorX = Width - 1`）并保留 `RightDoorClearance = 2`（农夫默认黏土盆移至 `x + 4`，保持右门内侧 `x + 11` 畅通）；屋内分别在左墙 `(3, 4)` 与右地板 `(10, 6)`（或备用箱抬高点 `(10, 4)`）配置双光源，`TryRepairHouse` 以交错周期（`HouseRepairIntervalTicks = 1800`）检测左右区域与结构缺损并自动修补；`VillageResident.WalkNpcTowards` 与室外 `Patrol` 均支持在外出态（`ai[3] == 0` / 行军态）主动开启阻挡的 `ClosedDoor`/`TallGateClosed`，且开门当帧不再误跳。

2. **职业分配、死亡 3 日补充与空缺补位（`ChooseRole` & `RefillVacantRoles`）**
   - 非复仇日阵亡（且部落旗仍完整保留）的居民记下 `RespawnDay = gameDay + 3`（及冷却计数）；满 `3` 个游戏日于黎明 `OnDawn()` 自动修补房屋、分配全新外观种子 `VisualSeed`、清空冷却并触发 `RefillVacantRoles` 迎来新成员。
   - `ChooseRole(village, incoming)` 按 `GetCareerTrack(1..village.Occupied)` 计算各轨道目标配额并与现存活跃户实际占比比对；当岗位出现空缺时，`RefillVacantRoles` 自动补位。

3. **扩展生产、夜归与巡猎战斗（`VillageLivelihood` & `VillageResident`）**
   - **农夫**：室内黏土盆优先结合本生态偏好种植全部 7 种草药，并在地表草地上开辟 2×2 **南瓜田（`TileID.Pumpkins`）**；通过 `VillageOreHistory` 严格区分村民南瓜与玩家补种作物。
   - **矿工**：适用于所有地下/地狱层村落，保留受限 BFS（40 格半径、600 落脚点、5×5 纯天然围框、`VillageOreHistory.PlayerOre` 玩家矿石排除）并安全开采露顶矿脉。
   - **养殖户**：每户笼具上限提升至 `3` 座（地表依次补充兔笼/松鼠笼/鸟笼，地下补充蜗牛笼/发光蜗牛笼），放宽领地内 `1..34` 格平实非斜坡且无建筑占用的落地判定，并每日从已建成笼具向产出箱存入对应小动物（含 4% 金色稀有变种，优先防重叠玩家箱）。
   - **猎户**：白天路线可延伸出村外警戒边界至少 `56` 格（总寻路步长加长），抵达目标点后开启室外漫游巡猎（`huntRoamActive`）；回家后一次性将对应生态怪物战利品入箱。
   - **入夜归位、智能楼梯行走与性能优化**：
     - 黄昏入夜时 `OnNightfall()` 触发全体非出征居民统一度归屋内（猎户同步清除外出并立刻在屋内安顿），夜间若 `HasNightThreatInTerritory` 检测到村落领地内有敌怪威胁则仅派遣士兵出屋拦截；普通与战斗居民跳跃提升至 `-7.4f`，`WalkNpcTowards` 新增 `ShouldDropThroughPlatform` 与 `IsAscendingSlopedStair`（走斜坡楼梯上/下行不会误触 `stairFall` 下坠与误起跳，仅在平铺平台正下方垂直下落），攻击冷却保持近战 `56/70`、远程/猎户 `76/96`、平民反击 `72`。
     - 战斗寻路全面接入 `PlanCombatRoute` / `MoveToCombatTarget`（支持 `1.5×` 加权 A* 启发式、开放前沿 `openNodes` 绕开 U 形死胡同、斜坡平台低成本 `1` 优先、`4` 格垂直平台攀越、近距隔墙敌对备选、`avoidNearTile +40` 绕障与彻底不可达目标 `180` 帧忽略）；行军 A* 限制每帧最多 `MaxMarchPathfindsPerTick = 2` 次寻路。
     - 运行期性能大幅优化：房屋修补间隔提升至 `HouseRepairIntervalTicks = 1800` 且按 `(household.Id * 53 + village.Id * 131)` 错峰；`UpdateResident` 先校验玩家近邻再检查宜居与寻路，宜居结果按户缓存 `180` 帧；`PostUpdateWorld` 单帧缓存 `activePlots` 与活跃实体标记 `HasAnyActiveResidentNpc`；`VillageRaidGlobalNPC` 改为 `InstancePerEntity => true`，每实体缓存 `FindRaidTarget` `10+(whoAmI & 3)` 帧并在无活跃居民时跳过扫描。
   - **地图绘制与怪物袭村（`VillageMapLayer` & `VillageRaidGlobalNPC`）**：世界大地图与小地图渲染全图活村旗帜、全部定居居民（自动叠加活跃实体实时坐标）及加载范围内的野生居民；同时非 Boss 敌对怪物会主动转向村落或居民（优先退让 `< 14` 格内更近的存活玩家），并按 `Math.Clamp(npc.damage / 2, 6, 35)`（45 帧受击无敌）造成袭村接触伤害。

### 3.3 十户升镇：城防建设与装备升级

- **升镇里程碑**：村落已入住户数首次达到 `10` 户时，`village.IsTown = true` 并全服广播。
- **城防建设（`VillageFortification`）**：升镇后只要村内仍有普通居民，每 ~20 秒推进 1 阶段城防建设（共 3 阶段）：
  - **地表城防（`SurfaceFort`）**：西侧城墙+高门（`TileID.TallGateClosed`） → 东侧箭楼（多层平台+护栏+火把） → 核心主堡冠楼；
  - **海洋港堡（`OceanHarborFort`）**：海港箭楼堡垒 → 港口城门 → 核心灯塔主堡；
  - **地下分层要塞（`UndergroundFortress`）**：西侧多层平台要塞堡垒 → 东侧闸门 → 顶层要塞大厅。
- **士兵与猎户装备升级**：升镇后，战斗岗位与猎户分别独立检查本生态的 `HasUpgradedWeapon`（提升伤害、攻速，火器升镇后双发散射）与 `HasUpgradedArmor`（血量 `120 -> 175`、防御 `6 -> 12`、绘制金色肩章）；缺少进阶版本的部位（如绿洲缺进阶武器、墓地/蘑菇缺进阶护甲）自动沿用原装备。

### 3.4 部落旗、两村敌对、复仇日与废弃遗迹

1. **部落旗互斥居住与防护**
   - 保留 `On_WorldGen.MoveTownNPC` + `On_WorldGen.ScoreRoom` 互斥拦截，以及客户端 `CanKillTile` + 服务端 `On_WorldGen.KillTile` + `CanExplode`/`Slope`/`CanReplace`/`On_Wiring.DeActive` 全套防护。
   - 拆旗需随身携带掠村令或臭虫剑，拆掉即销毁不掉落，解除该屋村落归属并令该村对破坏者永久敌对。

2. **两村互相敌对**
   - 三种触发途径：
     1. 扩建工地侵入另一存活村落警戒范围（`Territory`）；
     2. 跨村攻击致死（未致死误伤先在居民身上记录 `personalHostileVillageId`，致命一击在 `OnKill` 中升级为两村双向永久敌对）；
     3. 玩家使用**战书（`WarDeclaration`）**先后与两村居民交互。
   - 平时双方守军会攻击闯入本村警戒范围的敌村成员。

3. **复仇日（`RevengeDay`）**
   - 可通过**复仇号角（`RevengeHorn`）**预约次日黎明，也会在存在敌对村落对时按自然周期（每 `7` 个游戏日）于黎明自动触发。
   - 复仇日行为分工：
     - **近战/远程士兵**：集结出征，通过二维 A* 可通行寻路（`PlanWalkableRoute`，支持台阶、斜坡、垂直平台梯井与绕障路径）向敌村门前推进，半路遭遇敌军即刻交战；玩家远离路线或存档重载时通过持久化 `MarchPosition` 持续离线推进，进入任意玩家视野后在当前行军坐标生成唯一实例（查重防重复生成）；
     - **猎户**：仅当本村实际参战（`IsVillageInRevengeWar(villageId)`）时取消外出狩猎并留守防守，中立村落无论有无玩家观战均照常日常巡猎；
     - **普通与生产居民**：停止室外劳作，退回屋内避险。
   - **跨日持续与村落覆灭**：复仇日可跨多个游戏日持续，直到交战一方失去最后一名居民；复仇日期间仅由敌村士兵或 `ModeHostileVillage` 弹幕造成的致命一击（`OnResidentKilledInCombat`）才会拆旗并解除该户，玩家造成致命一击仍按普通重生冷却处理。当村落所有户均覆灭时，标记 `IsRuined = true` 沦为**废弃遗迹**，解除警戒范围、清空外交仇恨并开放旧址供他村拆除重建。

---

## 4. Hook、联机同步与存档结构

### 4.1 注册的 On-Hook 清单

| 所属系统 | Hook 目标 | 用途 |
| :--- | :--- | :--- |
| `VillageSystem` | `On_WorldGen.MoveTownNPC` | 拦截挂有部落旗房间的 `?` 查询与手动分配 NPC |
| `VillageSystem` | `On_WorldGen.ScoreRoom` | 拦截部落旗房间的自动入住与 `QuickFindHome` 评分 |
| `VillageSystem` | `On_WorldGen.GetTileTypeCountByCategory` | 村屋入住检查期间忽略邪恶环境扣分，支持腐化/猩红村落入住 |
| `VillageSystem` | `On_WorldGen.KillTile` | 服务端防拆部落旗与天花板锚点块，并在联机下回同步 |
| `VillageSystem` | `On_MessageBuffer.GetData` | 服务端在 `MessageID.TileManipulation` 期间记录操作玩家 `whoAmI` |
| `VillageSystem` | `On_Wiring.DeActive` | 禁止致动器虚化部落旗正上方天花板锚点块 |
| `VillageSystem` | `On_StructureMap.AddProtectedStructure` / `Reset` | 捕获外部世界生成与运行时保护区记录并跨存档持久化 |
| `VillageOreHistory` | `On_WorldGen.PlaceTile` / `PlaceObject` / `PlacePumpkin` / `PlaceAlch` / `ReplaceTile` / `KillTile` | 追踪并清理玩家与村落图块、矿石与作物（含南瓜）归属坐标 |
| `VillageOreHistory` | `On_WorldGen.PlaceWall` / `ReplaceWall` / `KillWall` | 追踪玩家放置墙体与村落自建墙体归属，防止遗迹重建误拆同材质玩家墙 |
| `VillageOreHistory` | `On_Chest.CreateChest` / `DestroyChest` / `DestroyChestDirect` | 追踪玩家放置箱子坐标，确保改名可认回、替换不误占 |

### 4.2 多人联机同步协议

- **自定义 `ModPacket`（[NaturalVillages.cs](../NaturalVillages/NaturalVillages.cs) → [VillageSystem.cs](../NaturalVillages/Common/Systems/VillageSystem.cs)）**：
  - `RequestHostilitySync (1)`：客户端 `VillagePlayer.OnEnterWorld` 请求同步全服敌对与复仇日状态。
  - `SyncHostility (2)`：服务端同步 `WorldUid`、`revengeDayActive`、`revengeDayScheduled`、`gameDay` 以及每个村落的生态、遗迹状态、`HostilePlayers` 与 `HostileVillages`（单客户端定向同步带活跃连接防护）。
  - `RequestScheduleRevengeDay (3)`：客户端使用 `RevengeHorn` 时携带物品栏槽位通知服务端安排次日复仇日。
  - `RequestDeclareWar (4)`：客户端交付 `WarDeclaration` 时携带物品栏槽位、双方村落 ID 与 `RecordedWorldId`/`RecordedWorldUid` 通知服务端校验宣战。
  - `ConsumeDiplomacyItem (5)`：服务端在 `ScheduleRevengeDay` 或 `DeclareVillageWar` 校验成功后，仅向发起请求的客户端回发该包扣减对应槽位外交道具并同步装备栏。
  - `ReportPlayerAggression (6)`：客户端 `OnHitByItem` 与己方玩家弹幕 `OnHitByProjectile` 命中居民时上行上报攻击目标索引与村落 ID；服务端校验 `CanHostileVillagers` 或已有敌意记录后登记该攻击者个人敌意并全服同步。
  - `SyncMapSnapshot (7)`：服务端定时或在村落变动/玩家入服后下发全部存活村落图标及全图定居居民快照，供客户端 `VillageMapLayer` 实时绘制大地图与小地图。
- **居民与野生居民 `SendExtraAI` / `ReceiveExtraAI`**：`VillageResident` 独立同步 `marchTarget`、`workTarget`/`huntTarget`、`villageId`、`householdId`、`residentStyle`、`visualSeed`、`isTownUpgraded`、`isWild`、`role`、`attackTarget`、`attackPlayer`、`personalHostileVillageId` 与 `territory`；`WildResident` 独立同步 `residentStyle`、`visualSeed` 与 `moveTarget`。
- **物品联机同步**：`WarDeclaration` 通过 `NetSend`/`NetReceive` 同步 `RecordedVillageId`、`RecordedVillageBiome`、`RecordedWorldId` 与 `RecordedWorldUid`。

### 4.3 世界存档结构（`TagCompound`）

#### `VillageSystem` 根节点
- `WorldUid` (`string`)：世界唯一识别码（供战书防跨世界误认与联机校验）
- `SurveyedDuringGeneration` (`bool`)、`SurveyedCave` (`bool`)、`SurveyedWorldBiomes` (`bool`)、`SeededWildBiomes` (`bool`)
- `NextVillageId` (`int`)、`GameDay` (`int`)、`PendingGrowth` (`int[]`)
- `RevengeDayScheduled` (`int`)、`RevengeDayActive` (`bool`)、`RevengeStartDay` (`int`)
- `Villages` (`List<TagCompound>`)：
  - `Id` (`int`)、`Biome` (`int`)、`Underground` (`bool`)
  - `IsTown` (`bool`)、`TownFortStage` (`int`)、`IsRuined` (`bool`)
  - `HostilePlayers` (`List<string>`)、`HostileVillages` (`List<int>`)
  - `Households` (`List<TagCompound>`)：
    - `Id`、`HouseX`、`HouseY`、`PrimaryBiome`、`AccentBiome`、`ResidentStyle`、`VisualSeed`
    - `Stage`、`Occupied`、`Revoked`、`ConnectorBuilt`、`CompactClear`、`RespawnTicks`、`RespawnDay`、`TimeRemaining`、`Role`、`LastWorkDay`、`WorkX`/`WorkY`、`MarchX`/`MarchY`、`Work`（含 `PotPlaced`、`Herb`、`PumpkinX`/`Y`/`Stage`、`ChestPlaced`/`X`/`Name`、`PendingHuntDay`/`Biome`、`StarterAnimals`、`Cages`）
- `WildMigrants` (`List<TagCompound>`)：`X`、`Y`、`Biome`、`Seed`、`Pioneer`、`Dir`、`LastRollDay`
- `ProtectedStructures` (`List<TagCompound>`)：外部受保护区域矩形 `X`、`Y`、`W`、`H`
- `OwnVillageStructures` (`List<TagCompound>`)：模组自身建村注册进 `StructureMap` 的初始地块矩形（重载后不纳入外部 `ProtectedStructures` 误判）

> 向下兼容：v0.1 单村存档、v0.2.1 无旗存档、v0.2.2 双村存档、v0.3.x 存档均可无损平滑升级载入（载入 `v0.3.1` 及更早旧存档时按 `HasOwnershipV2 == false` 补种南瓜归属、按缺 `ConnectorBuilt` 自动排队补建通道，并对旧墙保持非破坏保留与旧战书同世界重认）。

#### `VillageOreHistory` 根节点
- `HasOwnershipV2` (`bool`)：归属追踪 v2 迁移标记。
- `PlayerOre` (`int[]`)：压缩后的玩家放置矿石坐标 `y * Main.maxTilesX + x`。
- `PlayerCrops` (`int[]`)：压缩后的玩家种植作物（草药/南瓜）坐标 `y * Main.maxTilesX + x`。
- `PlayerChests` (`int[]`)：压缩后的玩家放置箱子左上角坐标 `y * Main.maxTilesX + x`。
- `PlayerTiles` / `PlayerWalls` (`int[]`)：玩家放置或替换的普通图块与背景墙坐标。
- `VillageTiles` / `VillageWalls` (`int[]`)：村落自建构件、家具、作物与背景墙坐标。

---

## 5. 本地化、构建与测试规范

### 5.1 本地化（9 种语言，54 键）

位于 [Localization/](../NaturalVillages/Localization)，覆盖 tModLoader 支持的全部 9 种语言：`en-US`、`zh-Hans`、`fr-FR`、`de-DE`、`it-IT`、`ru-RU`、`es-ES`、`pt-BR`、`pl-PL`。

当前共 **54** 个标准键值：
- `NPCs.VillageResident`: `DisplayName`、`Wild`、6 个 `Roles.*`；`NPCs.WildResident.DisplayName`
- `Items`: `RaiderMark`（2 键）、`RevengeHorn`（2 键）、`WarDeclaration`（3 键）
- `Tiles.VillageBanner.MapEntry`
- `Biomes.*`: 全部 20 种生态村落名
- `Messages.*`: 15 条系统提示与全服公告（含 `WarDeclarationInvalid`）
- `Projectiles.ResidentArrow.DisplayName`、`Containers.OutputChest`

> **HJSON 注意事项**：以 `{0}` 开头的字符串必须加双引号包裹，否则会被 HJSON 解析为嵌套对象。

### 5.2 代码风格与构建

- **编码规范**（参见 [AGENTS.md](../AGENTS.md)）：C# 使用 4 列宽 Tab 缩进；类型与方法使用 `PascalCase`，局部变量与参数使用 `camelCase`；禁止魔数 ID（需通过 `tModCodeAssist` 零警告检查）。
- **Release 构建命令**：
  ```bash
  dotnet build NaturalVillages/NaturalVillages.csproj -c Release -t:Rebuild
  ```
- **打包排除项**：[build.txt](../NaturalVillages/build.txt) 配置 `buildIgnore = bin/*, obj/*, icon_workshop.png`。

### 5.3 回归测试清单

每次修改核心系统后，通过无头服务端双阶段测试（`build` + `reload`）验证：
1. 开图全生态单村策略（地表 `100%`、地下/地狱 `30%`，无自动野生居民且运行期不新增他村）、三日黎明队列扩建、`TryBuildSwitchbackShaft` 无重叠楼梯井与混合风格；
2. 部落旗互斥原版城镇 NPC、多层防拆、掠村令/臭虫剑拆旗零掉落、解除归属与个人永久敌对；
3. 手动/遗留 `WildResident` 仅就近归属同生态存活村落（不拓荒建村）、紧致树木/岩壁整理扩建及空缺角色补位；
4. 农夫南瓜与全 7 种草药产出（工作盆 `x + 4` 防堵右门）、矿工自然矿石过滤、养殖户 3 笼具及小动物产物入箱、猎户双门出村远巡 `56+` 格与生态怪物掉落入箱；
5. 敌对怪物 `InstancePerEntity` 缓存袭村导航与按比例伤害、`VillageMapLayer` 大地图/小地图同步显示、居民 `-7.4f` 跳跃与斜坡楼梯上下行走（`stairFall` 防误掉/爬坡防误跳）、`PlanCombatRoute` 反死胡同寻路与不可达忽略、黄昏归屋与夜间威胁出警以及 3 天黎明补充与性能缓存（`HouseRepairIntervalTicks = 1800`）；
6. 十户升镇城防施工及按风格独立检查武器/护甲升级；
7. 战书促成两村互敌、跨村误伤与致死升级、复仇号角预约次日复仇日、复仇日出征/留守/避险、村落覆灭转遗迹及他村拆除重建；
8. 全部状态跨 `SaveWorldData` / `LoadWorldData` 无损持久化与旧存档自动迁移挂旗。
