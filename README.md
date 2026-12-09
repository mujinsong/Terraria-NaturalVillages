# Natural Villages（自然村落）

![Natural Villages](docs/images/banner.jpg)

> 内部 Mod 名为 `NaturalVillages`（当前版本 `0.4.2`）。配图为宣传插画，并非游戏内截图。  
> 详细机制与架构文档：[开发文档](docs/DEVELOPMENT.md) · [设计规格与进度](docs/VILLAGE_DESIGN.md)

一款面向 Terraria（tModLoader 1.4.4）的开源模组：在地表森林与地下洞穴中自然定居并逐户扩建的村落。居民在房屋落成后按人口比例分化为不同职业，自主进行农耕、采矿、圈养小动物、防卫与野外狩猎，村落与生产进度随世界持久化保存。

An open-source Terraria (tModLoader 1.4.4) mod that adds organic surface and underground villages which expand household by household. Villagers take on specialized roles as the settlement grows—farming, mining, ranching, defending the village, and hunting beyond its borders—with full world-save persistence.

---

## 核心特性 / Features

- **20 种生态村落、混合风格与特殊地形 / 20 Biome Villages, Mixed Styles & Terrain Connectors**
  - 覆盖地表 10 种（森林、沙漠、绿洲、雪原、丛林、海洋、腐化、猩红、神圣、墓地）、地下 9 种（洞穴、地下丛林/雪原/腐化/猩红/神圣、发光蘑菇、花岗岩、大理石）及地狱共 20 种生态蓝图与部落旗样式；严格避开地牢、蜂巢、丛林神庙与金字塔。
  - 群系蔓延后，原有街区与居民保留原貌，新一轮扩建自动采用混合建筑风格；全生态支持相邻房屋自动架设连桥与木平台楼梯（地表斜坡栈桥、海洋带木桩栈桥、地下洞室短隧道，高差较大时自动搭建多层折返平台楼梯井）。
- **单生态单村开局、三日黎明扩建与性能优化 / Per-Biome Settlement, 3-Day Dawn Growth & Performance**
  - 开图时为世界中真实存在且具备合适建筑空地的每个地表群系创建 **1** 座对应生态村落（`100%` 概率），并为地下及地狱群系按每种 **30%** 概率创建最多 **1** 座对应村落；之后游戏运行期不再新创其他村落，取消自动刷出野生流浪居民（保留 `WildResident` `ModNPC` 类与模组图鉴兼容，手动或旧存档中的野生居民亦不再拓荒建村，仅就近加入对应生态的已有存活村落）。
  - 每经过 **3 个游戏日** 的黎明，已入驻完成的存活村落按交错队列逐帧（每帧最多 1 村）扩建新户并自建新屋（地表村落 **100%**、地下/地狱村落 **30%**）。同时加长建筑修补周期（`HouseRepairIntervalTicks = 1800` 并按户/村错峰）、宜居与活跃区域帧缓存，以及按怪物实例缓存 `VillageRaidGlobalNPC` 袭村目标并门控空场景扫描，大幅降低大型世界后期帧耗。
  - **紧密聚落扩建、双侧开门、双光源、楼梯寻路与智能战斗**：扩建优先采用紧凑聚落圈层并在需要时安全修剪自然树木或雕琢岩壁以紧邻已有房屋成村（`MaximumRelief = 10`、`FoundationDepth = 12`）；每户左右两侧均配备木门，屋内左右均配置稳定光源并自动修补；非复仇日阵亡居民将在 **3 个游戏日后的黎明** 自动补充。修复多层折返楼梯井转角台阶重叠问题，升级居民斜坡楼梯行走判定（攀爬斜坡不再乱跳、斜坡台阶不误触发 `stairFall` 下穿，仅在平铺平台正下方垂直下落），并升级战斗与行军加权 `1.5×` 启发式 A* 寻路，遇到U形死胡同自动沿开放前沿绕行，彻底无法抵达时自动避开障碍或暂忽略不可达目标。
  - **职业生产与生态调整**：**农夫（Farmer）**：种植南瓜田与全 7 种草药，收获存入产出箱；**矿工（Miner）**：地下/地狱层村落专属，安全开采自然矿石并排除玩家放置矿石；**养殖户（Rancher）**：最多管理 **3** 座笼具（地表兔/松鼠/鸟笼、地下蜗牛/发光蜗牛笼），并每日向产出箱补充小动物产物（含稀有金色变种）；**士兵与猎户**：全员跳跃能力提升且可攀越 4 格台阶，猎户可深入村外 `56+` 格巡猎并在黄昏统一度归屋内，所有非参战居民夜间一次性位移回屋（士兵在敌怪入侵领地时出击），近/远程及反击攻速更克制自然。
  - 满 10 户晋升城镇，普通居民分阶段建设主堡、城门、城墙与箭楼（地下为分层要塞，海洋为港堡），士兵与猎户按风格检查武器与护甲升级。
- **地图图标、怪物攻村与外交机制 / Map Icons, Monster Raids & Diplomacy**
  - 新增 `VillageMapLayer`：在大地图与小地图实时显示所有存活村落生态旗帜、全图定居居民图标与身份悬停提示及附近野生居民，并支持多人联机同步。
  - 非 Boss 敌对怪物会主动寻找并袭击附近存活村落及居民（若存活玩家位于 `14` 格内且更近则优先针对玩家），造成按比例缩放的接触与敌对弹幕伤害。
  - 每座村屋挂有对应部落旗（20 样式），独占房籍并彻底阻止原版城镇 NPC 入住；受多层防拆/防爆/防致动器/防斜坡保护。
  - **掠村令（Raider's Mark）**：携带后可拆旗（不掉落，解除归属后原版 NPC 可入住）并攻击居民，激怒后该村永久敌对；**战书（War Declaration）**：记录一村并交付另一村引发两村双向永久敌对；**复仇号角（Revenge Horn）**：预约次日黎明为复仇日，敌对村落士兵集结出征、猎户留守、平民避险，覆灭村落沦为遗迹并可被他村拆除重建。
- **多语言本地化与多人同步 / Localization & Multiplayer Sync**
  - 内置简体中文（`zh-Hans`）、英文（`en-US`）、法语（`fr-FR`）、德语（`de-DE`）、意大利语（`it-IT`）、俄语（`ru-RU`）、西班牙语（`es-ES`）、巴西葡萄牙语（`pt-BR`）、波兰语（`pl-PL`）本地化，覆盖泰拉瑞亚支持的全部 9 种语言；建筑、产出箱、矿石追踪与居民状态均具备服务器权威同步。

---

## 项目结构 / Project Structure

```text
NaturalVillages/
├── NaturalVillages.csproj       # tModLoader Mod 项目文件
├── NaturalVillages.cs           # Mod 入口类
├── build.txt                    # Mod 元数据（名称、版本、源码打包与主页）
├── description.txt              # 模组浏览器简介（多语言）
├── description_workshop.txt     # Steam 创意工坊简介（BBCode，多语言，含配图）
├── icon.png                     # 游戏内图标（80×80）
├── icon_workshop.png            # 创意工坊封面（512×512）
├── Common/
│   ├── Players/
│   │   └── VillagePlayer.cs     # 掠村令携带检测、提示冷却与联机敌对同步请求
│   └── Systems/
│       ├── VillageBiome.cs      # 20 种生态配置、群系检测与受保护结构识别
│       ├── ForestHouse.cs          # 20 生态紧密聚落选址(含树木/岩壁紧凑清理)、双侧木门/双光源、修屋与遗迹重建
│       ├── VillageFortification.cs # 全生态跨屋连桥/斜坡与折返平台楼梯、海洋栈桥及十户升镇城防要塞
│       ├── ResidentPhysics.cs      # 斜坡、半砖、平台站立与净空物理
│       ├── ResidentRole.cs         # 居民职业枚举
│       ├── VillageLivelihood.cs    # 农夫(南瓜/草药)、矿工、养殖户(3笼+产物)、猎户掉落与矿石追踪
│       ├── VillageMapLayer.cs      # 大地图与小地图村落旗帜与居民实时图层
│       ├── VillageRaidGlobalNPC.cs # 非 Boss 敌对生物主动袭村缓存目标导航与接触伤害
│       └── VillageSystem.cs        # 单生态开局生村、3 日黎明扩建、3 日复活、加权 A*、外交与同步
├── Content/
│   ├── Items/
│   │   ├── RaiderMark.cs / .png    # 掠村令物品与配方
│   │   ├── RevengeHorn.cs / .png   # 复仇号角物品与配方
│   │   └── WarDeclaration.cs / .png # 战书物品与配方
│   ├── NPCs/
│   │   ├── VillageResident.cs / .png # 村落居民 AI、衣装配饰、升镇装备与跨村战斗
│   │   └── WildResident.cs / .png    # 独立野生流浪居民 Mod NPC 与生物图鉴条目
│   ├── Projectiles/
│   │   └── ResidentArrow.cs     # 三模式居民弹幕（打怪/敌对玩家/跨村作战）
│   └── Tiles/
│       └── VillageBanner.cs / .png # 20 种生态部落旗图块与天花板防护
└── Localization/
    ├── de-DE_Mods.NaturalVillages.hjson
    ├── en-US_Mods.NaturalVillages.hjson
    ├── es-ES_Mods.NaturalVillages.hjson
    ├── fr-FR_Mods.NaturalVillages.hjson
    ├── it-IT_Mods.NaturalVillages.hjson
    ├── pl-PL_Mods.NaturalVillages.hjson
    ├── pt-BR_Mods.NaturalVillages.hjson
    ├── ru-RU_Mods.NaturalVillages.hjson
    └── zh-Hans_Mods.NaturalVillages.hjson
```

---

## 构建与运行 / Build & Run

### 方式一：通过 tModLoader 游戏内构建（推荐）
1. 安装 Terraria、对应版本的 tModLoader（1.4.4）及匹配的 .NET 8 SDK。
2. 将本仓库中的 `NaturalVillages/` 目录复制到本地 tModLoader 的 `ModSources/` 目录（可在游戏内 **Workshop → Develop Mods → Open Sources** 打开）。
3. 在 **Develop Mods** 中点击 **Build + Reload** 即可打包并加载游玩。

### 方式二：命令行构建
将 `NaturalVillages/` 放在 `ModSources/` 下使 `../tModLoader.targets` 可解析（或通过 `-p:TModLoaderPath=<tModLoader目录>` 指定路径），然后在 `NaturalVillages/` 目录运行：

```bash
dotnet build -c Release
```

---

## 开源协议 / License

本项目采用 [MIT License](LICENSE) 开源，欢迎学习、二改、翻译或提交 Issue / Pull Request。
