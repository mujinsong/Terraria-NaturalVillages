# Natural Villages（自然村落）开发文档

> 内部 Mod 名：`NaturalVillages` ｜ 当前版本：`0.3.3` ｜ 目标平台：Terraria / tModLoader `1.4.4`（.NET 8）  
> 相关文档：[设计规格与实现进度](VILLAGE_DESIGN.md) · [问题跟踪与修复记录](KNOWN_ISSUES.md) · [项目说明](../README.md) · [仓库规范](../AGENTS.md)

本文档面向本项目的开发者与二次创作者，完整梳理模组的架构划分、全部道具/图块/NPC/弹幕清单、20 种生态村落与混合风格、野生居民与升镇要塞、两村敌对与复仇日出征、联机同步协议、存档数据结构以及构建测试规范。

---

## 1. 架构与目录结构

### 1.1 源码布局

```text
NaturalVillages/
├── NaturalVillages.cs                  # Mod 主入口：转发自定义网络包（HandlePacket）
├── NaturalVillages.csproj              # MSBuild 项目：支持 TModLoaderPath / TAILA_TMODLOADER_PATH
├── build.txt                           # 版本（0.3.3）、作者、源码打包与 buildIgnore 配置
├── Common/
│   ├── Players/
│   │   └── VillagePlayer.cs            # 玩家级状态：掠村令/臭虫剑权限、提示冷却、入服同步请求
│   └── Systems/
│       ├── VillageBiome.cs             # 20 种生态枚举、蓝图建材、武器/护甲升级、猎户掉落、受保护结构检测
│       ├── ForestHouse.cs              # 20 生态选址、混合风格建房、海洋高脚屋、遗迹拆除重建、挂旗与宜居判定
│       ├── VillageFortification.cs     # 海洋栈桥、地下洞室通道与十户升镇城防（主堡/城门/城墙/箭楼/分层要塞/港堡）
│       ├── ResidentPhysics.cs          # 斜坡/半砖/平台站立高度与碰撞箱净空物理
│       ├── ResidentRole.cs             # 居民 7 种职业枚举
│       ├── VillageLivelihood.cs        # 农夫（南瓜+7草药）/矿工/养殖户/猎户掉落入箱 + VillageOreHistory 矿石追踪
│       └── VillageSystem.cs            # 村落生命周期、野生居民、空缺转职、升镇、两村外交、复仇日、遗迹与持久化
├── Content/
│   ├── Items/
│   │   ├── RaiderMark.cs / .png        # 掠村令（背包拆旗与攻击居民权限）
│   │   ├── RevengeHorn.cs / .png       # 复仇号角（一次性消耗品，定次日黎明为复仇日）
│   │   └── WarDeclaration.cs / .png    # 战书（两村交互触发互相永久敌对）
│   ├── NPCs/
│   │   ├── VillageResident.cs / .png   # 居民与流浪居民 AI、衣装配饰、升镇装备、跨村战斗与 ExtraAI 同步
│   ├── Projectiles/
│   │   └── ResidentArrow.cs            # 三模式居民弹幕（打怪 / 敌对玩家 / 跨村居民，含弓/弩/火器风格）
│   └── Tiles/
│       ├── VillageBanner.cs / .png     # 20 种样式部落旗 1×3 图块与天花板锚点保护（GlobalTile）
└── Localization/                       # 9 种语言 HJSON 本地化（每种语言 53 个键值）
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
    VS -->|选址/分阶段与混合风格建房/遗迹重建| FH
    VS -->|栈桥/地下通道/十户升镇城防| VF
    VS -->|白天生产与猎户战利品入箱| VL
    VL -->|排除玩家放置矿石| VOH["VillageOreHistory (ModSystem)"]
    VS -->|刷出村落居民与野生居民/复仇日行军| VR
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
| `VillageResident` | 碰撞箱 `18×38`<br>4 帧（1 静立 + 3 行走） | **基础**：`lifeMax = 120`，`defense = 6`<br>**升镇护甲升级**（仅士兵/猎户且该风格含进阶护甲）：`lifeMax = 175`，`defense = 12`<br>`friendly = true`，`knockBackResist = 0.4f`，`aiStyle = -1` | • `lavaImmune = true`<br>• `trapImmune = true`<br>• 普通怪物无法伤害居民（`CanBeHitByNPC` 仅放行敌对村落的 `VillageResident`）<br>• 玩家持掠村令/臭虫剑，或已与该村落敌对时，方可对居民造成伤害 | • 支持**流浪居民模式**（`IsWild = true`，显示「流浪居民」）与 **7 种村落职业**；<br>• 入籍时锁定 `ResidentStyle`（生态风格）与 `VisualSeed`（随机种子），`GetAlpha` 结合生态色与职业色，`PostDraw` 绘制帽子/头带、围巾以及升镇金色肩章，同村居民外观自然多样。 |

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
   - 开图时保证先勘探地表森林（`Id = 1`）与普通地下洞穴（`Id = 2`），同时遍历全部 20 种生态，为每种在当前世界实际存在且有安全空地的生态生成 1 名初始野生居民。
   - **受保护结构避让**：所有选址、施工各阶段（`CanAdvanceBlueprint`/`BuildWalls`/`BuildFurnishings`，遇新增保护区立即暂停，未动工 `Frame` 在 `UpdateConstruction` 自动重选址）、矿工采矿（`CanMine`/`TryHarvest`）与地下施工路径均通过 `IsProtectedStructureNear` 与 `CanPlaceInStructures` 严格避开**地牢**（蓝/绿/粉地牢砖及墙）、**蜂巢**（蜂巢/松脆蜂蜜块）、**丛林神庙**（丛林蜥蜴砖）、**沙漠金字塔**（天然砂岩砖+砂岩砖墙）及外部持久化保护区记录（`ProtectedStructures` 与 `OwnVillageStructures` 分开持久化，避免建村初期地块被误识别为外部保护区）。
   - **海洋高脚屋与栈桥**：海洋村落允许在浅海上方抬高建屋，棕榈木桩穿过海水直抵海底；新屋落成后 `VillageFortification.TryConnectHouses` 自动在邻屋之间架设带护栏和木桩的栈桥；若路径临时受阻（如玩家阻挡），通过 `Household.ConnectorBuilt` 与 `ConnectorRetryTicks` 自动冷却重试，并按距离尝试其他可达邻屋；无 `ConnectorBuilt` 字段的旧存档完工海洋/地下户读档后默认加入补建队列，同时对已可通行的现有路线（`IsOceanPierAlreadyPassable` / `IsUndergroundConnectorAlreadyPassable`）保留原样不重复改动。
   - **地下洞室连接**：地下村落新屋落成后，先对多条绕行候选轮廓做全量预检（校验持久化保护区 `CanPlaceInStructures`、玩家放置或标记图块/墙体、液体、电路与箱子），安全时再开凿短隧道或搭平台桥，遇阻则安全绕行、跳过该邻屋或等待后续自动重试。

2. **群系蔓延与混合风格（`HouseBlueprint`）**
   - 每户房屋在开工时锁定 `(PrimaryBiome, AccentBiome)`，居民入籍时锁定 `ResidentStyle` 与 `VisualSeed`：
     - 原有街区与原有居民永远保留开工/入籍时的风貌；
     - 若村落周边发生群系蔓延（例如沙漠村被猩红蔓延），新一轮扩建的房屋会沿用原村落 `PrimaryBiome` 的平顶与地板（如光滑砂岩），同时以蔓延群系 `AccentBiome` 的装饰块和墙体（如红砖拱门与边框）形成**混合建筑风格**，并继续沿用同一个村落 ID。

3. **分阶段施工与遗迹重建**
   - 房屋按 `Frame` → `Walls` → `Furnishings`（自动挂对应样式部落旗）→ `Complete` 施工。施工期通过 `IsConstructionGroundForBlueprint` / `IsConstructionBackgroundForBlueprint` 接纳主辅风格与群系蔓延变体地层（如沙漠+猩红沙、施工前转为神圣草的草地）；村屋宜居评分在 `CheckingVillageHouse == true` 时忽略邪恶环境扣分，确保腐化与猩红村屋可正常入住与扩建。
   - 当某村落覆灭沦为废弃遗迹后（废村仍在 `PostUpdateWorld` 驱动 `UpdateResident`，令已撤户居民在玩家远离 `> 96` 格后自动退场），其旧屋通过结构化 `GetRuinedHouses()`（含旧坐标与蓝图）开放给其他存活村落扩建；`FindSurface` 扫描地表时可穿透可证实属于遗迹的木框架等构件直达地面，同时新工地通过 `VillageOreHistory` 持久化图块/墙体归属记录仅允许拆除可证实属于旧村屋的构件与墙体（不对 `v0.3.1` 无墙归属记录的旧墙作推定归村），即使玩家使用同材质方块或墙体修补遗迹也不会误拆，遇阻时暂停或另选址；废村原址由他村重建后，拆新旗通过 `TryFindHouseholdForBanner` 优先级优先命中现存活跃村户。

### 3.2 野生居民、空缺转职与扩展生产

1. **野生居民机制（`WildMigrant`）**
   - 开图时按世界实际存在的生态各生成 1 名野生居民；此后每个游戏日白天均分 4 次判定（`wildChecksToday * 13_500`），每次 50% 概率在有效生态刷新 1 人（全图上限 `24` 人）。
   - 生成时一次性随机判定行为：
     - **90% 游荡入籍**：生成与实体化时经 `TryResolveWildStandTile` 贴合真实可站立地面，离线与在线均沿可通行地形步进并按最近村屋寻路，须经无阻挡可通行通道抵达目标村门附近方可入籍建屋；
     - **10% 拓荒建村**：在远离所有存活村落警戒范围的安全空地上**建立新村落**（分配递增 `nextVillageId`，按当地群系定型；游戏运行期间 `FoundVillage` 成功后服务端立即调用 `SendHostilitySync()` 广播刷新已在线客户端活村名单）。

2. **职业分配与空缺补位（`ChooseRole` & `RefillVacantRoles`）**
   - `ChooseRole(village, incoming)` 按 `GetCareerTrack(1..village.Occupied)` 计算各轨道目标配额并与现存活跃户实际占比比对，保留前 20 户固定轨迹、21 户起每 10 户循环规则及近战/远程士兵动态平衡权重，防止人口撤除后重回门槛（如回到 6 户）时重复分配特殊职业。
   - 当岗位因拆旗或战损出现空缺时，`RefillVacantRoles` 自动将已有的普通居民（保留原住所与户号）或新入籍居民转入空缺岗位。

3. **扩展生产（`VillageLivelihood`）**
   - **农夫**：室内黏土盆优先结合本生态偏好种植全部 7 种草药（太阳花、闪耀根、月光草、幌菊、寒颤棘、死亡草、火焰花），并在地表草地上额外开辟 2×2 **南瓜田（`TileID.Pumpkins`）**；通过 `VillageOreHistory`（含 `On_WorldGen.PlacePumpkin`/`PlaceObject`）严格区分村民南瓜与玩家补种作物，仅对已确认村落归属且成熟的南瓜（`TileFrameX >= 144`，未成熟仅催熟不入箱）在验证保护区与箱位并实际成功清除图块后再存入 `ItemID.Pumpkin`。
   - **矿工**：适用于所有地下/地狱层村落，保留受限 BFS（40 格半径、600 落脚点、5×5 纯天然围框、`VillageOreHistory.PlayerOre` 玩家矿石排除），并支持安全开采邻格与平坦洞穴地板齐平、顶部裸露的天然矿石（保留脚下支撑块）。
   - **养殖户**：地表兔笼/松鼠笼、地下蜗牛笼，每户上限 2 笼 + 2 初始动物额度，破坏后需捕获领地内自然小动物补位；放置前校验持久化保护区。
   - **猎户**：白天须实际离开村落警戒范围（或在离线模拟中验证真实可出村路径）方可记录本次实际巡猎生态 `PendingHuntBiome`，待回家后按实际巡猎生态一次性将怪物战利品补入村民产出箱；全天无法出村不产生收益，战死或解除房籍时立即清除待结算记录，且 `RespawnTicks > 0` 重生冷却期间禁止在线/离线登记 `PendingHuntDay` 与结算。
   - **产出箱归属**：通过 `VillageOreHistory.PlayerChests` 区分村民箱与玩家箱，改名重载仍可认回原产出箱并保留原有物品；若旧箱被替换为玩家箱则不占用，必要时将室内火把上移以启用 `house.X + 9` 备用箱位，其中 `TryRelocateFloorTorchForFallbackChest` 仅允许上移村屋自带默认火把（`TileFrameY == 0` 且非 `PlayerTiles`），保留玩家彩色火把原位与样式。
   - 室内放置判定 `CanPlaceAt` 已扩展支持全部 20 种生态房屋背景墙。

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
- **居民 `SendExtraAI` / `ReceiveExtraAI`**：独立序列化同步 `marchTarget` 与 `workTarget`/`huntTarget`，同时同步 `villageId`、`householdId`、`residentStyle`、`visualSeed`、`isTownUpgraded`、`isWild`、`role`、`attackTarget`、`attackPlayer`、`personalHostileVillageId` 与 `territory`；`workBlocked` 由服务端权威判定，客户端收到服务端非空目标时即清除受阻状态，远征路点直接驱动 `1.7f` 行军分支而不误入工作目标。
- **物品联机同步**：`WarDeclaration` 通过 `NetSend`/`NetReceive` 同步 `RecordedVillageId`、`RecordedVillageBiome`、`RecordedWorldId` 与 `RecordedWorldUid`。

### 4.3 世界存档结构（`TagCompound`）

#### `VillageSystem` 根节点
- `WorldUid` (`string`)：世界唯一识别码（供战书防跨世界误认与联机校验）
- `SurveyedDuringGeneration` (`bool`)、`SurveyedCave` (`bool`)、`SeededWildBiomes` (`bool`)
- `NextVillageId` (`int`)、`GameDay` (`int`)、`GrowthChecks` (`int`)、`WildChecks` (`int`)
- `RevengeDayScheduled` (`int`)、`RevengeDayActive` (`bool`)、`RevengeStartDay` (`int`)
- `Villages` (`List<TagCompound>`)：
  - `Id` (`int`)、`Biome` (`int`)、`Underground` (`bool`)
  - `IsTown` (`bool`)、`TownFortStage` (`int`)、`IsRuined` (`bool`)
  - `HostilePlayers` (`List<string>`)、`HostileVillages` (`List<int>`)
  - `Households` (`List<TagCompound>`)：
    - `Id`、`HouseX`、`HouseY`、`PrimaryBiome`、`AccentBiome`、`ResidentStyle`、`VisualSeed`
    - `Stage`、`Occupied`、`Revoked`、`ConnectorBuilt`、`RespawnTicks`、`TimeRemaining`、`Role`、`LastWorkDay`、`WorkX`/`WorkY`、`MarchX`/`MarchY`、`Work`（含 `PotPlaced`、`Herb`、`PumpkinX`/`Y`/`Stage`、`ChestPlaced`/`X`/`Name`、`PendingHuntDay`/`Biome`、`StarterAnimals`、`Cages`）
- `WildMigrants` (`List<TagCompound>`)：`X`、`Y`、`Biome`、`Seed`、`Pioneer`、`Dir`
- `ProtectedStructures` (`List<TagCompound>`)：外部受保护区域矩形 `X`、`Y`、`W`、`H`
- `OwnVillageStructures` (`List<TagCompound>`)：模组自身建村注册进 `StructureMap` 的初始地块矩形（重载后不纳入外部 `ProtectedStructures` 误判）

> 向下兼容：v0.1 单村存档、v0.2.1 无旗存档、v0.2.2 双村存档、v0.3.0 / v0.3.1 / v0.3.2 存档均可无损平滑升级载入（载入 `v0.3.1` 及更早旧存档时按 `HasOwnershipV2 == false` 补种南瓜归属、按缺 `ConnectorBuilt` 自动排队补建通道，并对旧墙保持非破坏保留与旧战书同世界重认）。

#### `VillageOreHistory` 根节点
- `HasOwnershipV2` (`bool`)：归属追踪 v2 迁移标记。
- `PlayerOre` (`int[]`)：压缩后的玩家放置矿石坐标 `y * Main.maxTilesX + x`。
- `PlayerCrops` (`int[]`)：压缩后的玩家种植作物（草药/南瓜）坐标 `y * Main.maxTilesX + x`。
- `PlayerChests` (`int[]`)：压缩后的玩家放置箱子左上角坐标 `y * Main.maxTilesX + x`。
- `PlayerTiles` / `PlayerWalls` (`int[]`)：玩家放置或替换的普通图块与背景墙坐标。
- `VillageTiles` / `VillageWalls` (`int[]`)：村落自建构件、家具、作物与背景墙坐标。

---

## 5. 本地化、构建与测试规范

### 5.1 本地化（9 种语言，53 键）

位于 [Localization/](../NaturalVillages/Localization)，覆盖 tModLoader 支持的全部 9 种语言：`en-US`、`zh-Hans`、`fr-FR`、`de-DE`、`it-IT`、`ru-RU`、`es-ES`、`pt-BR`、`pl-PL`。

当前共 **53** 个标准键值：
- `NPCs.VillageResident`: `DisplayName`、`Wild`、6 个 `Roles.*`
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
1. 20 种生态目录、部落旗样式、受保护结构避让、混合风格蓝图（如沙漠+猩红）与海洋/地下连接器；
2. 部落旗互斥原版城镇 NPC、多层防拆、掠村令/臭虫剑拆旗零掉落、解除归属与个人永久敌对；
3. 野生居民初始分布、90% 游荡入籍与 10% 拓荒建村、空缺角色自动补位；
4. 农夫南瓜与草药产出、矿工自然矿石过滤、养殖户笼具维护、猎户生态怪物掉落入箱；
5. 十户升镇城防施工及按风格独立检查武器/护甲升级；
6. 战书促成两村互敌、跨村误伤与致死升级、复仇号角预约次日复仇日、复仇日出征/留守/避险、村落覆灭转遗迹及他村拆除重建；
7. 全部状态跨 `SaveWorldData` / `LoadWorldData` 无损持久化与旧存档自动迁移挂旗。
