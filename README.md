# Natural Villages（自然村落）

![Natural Villages](docs/images/banner.jpg)

> 内部 Mod 名为 `NaturalVillages`（当前版本 `0.3.3`）。配图为宣传插画，并非游戏内截图。  
> 详细机制与架构文档：[开发文档](docs/DEVELOPMENT.md) · [设计规格与进度](docs/VILLAGE_DESIGN.md)

一款面向 Terraria（tModLoader 1.4.4）的开源模组：在地表森林与地下洞穴中自然定居并逐户扩建的村落。居民在房屋落成后按人口比例分化为不同职业，自主进行农耕、采矿、圈养小动物、防卫与野外狩猎，村落与生产进度随世界持久化保存。

An open-source Terraria (tModLoader 1.4.4) mod that adds organic surface and underground villages which expand household by household. Villagers take on specialized roles as the settlement grows—farming, mining, ranching, defending the village, and hunting beyond its borders—with full world-save persistence.

---

## 核心特性 / Features

- **20 种生态村落、混合风格与特殊地形 / 20 Biome Villages, Mixed Styles & Terrain Connectors**
  - 覆盖地表 10 种（森林、沙漠、绿洲、雪原、丛林、海洋、腐化、猩红、神圣、墓地）、地下 9 种（洞穴、地下丛林/雪原/腐化/猩红/神圣、发光蘑菇、花岗岩、大理石）及地狱共 20 种生态蓝图与部落旗样式；严格避开地牢、蜂巢、丛林神庙与金字塔。
  - 群系蔓延后，原有街区与居民保留原貌，新一轮扩建自动采用混合建筑风格；海洋村以栈桥连接高脚屋，地下村在相通洞室间自动修建平台桥与短隧道。
- **野生居民、职业生产与十户升镇 / Wild Residents, Livelihoods & Fortified Towns**
  - 世界内自动生成并每日刷新野生流浪居民（90% 游荡入籍已有村落，10% 拓荒建立新村落）；空缺岗位自动由新成员或普通居民补位。
  - **农夫（Farmer）**：种植南瓜田与全 7 种草药，收获存入产出箱；**矿工（Miner）**：地下/地狱层村落专属，安全开采自然矿石并排除玩家放置矿石；**养殖户（Rancher）**：照看并补位兔子/松鼠/蜗牛笼；**士兵与猎户**：按生态配备弓、弩或火器，猎户白天巡猎并将生态怪物战利品存入产出箱。
  - 满 10 户晋升城镇，普通居民分阶段建设主堡、城门、城墙与箭楼（地下为分层要塞，海洋为港堡），士兵与猎户按风格检查武器与护甲升级。
- **部落旗、三款外交道具、复仇日与遗迹重建 / Banners, Diplomacy Items, Revenge Day & Ruins**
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
│       ├── ForestHouse.cs       # 20 生态选址、混合风格建房、海洋高脚屋与遗迹重建
│       ├── VillageFortification.cs # 海洋栈桥、地下通道与十户升镇城防要塞
│       ├── ResidentPhysics.cs   # 斜坡、半砖、平台站立与净空物理
│       ├── ResidentRole.cs      # 居民职业枚举
│       ├── VillageLivelihood.cs # 农夫(南瓜/草药)、矿工、养殖户、猎户掉落与矿石追踪
│       └── VillageSystem.cs     # 村落生命周期、野生居民、外交战争、复仇日与存档同步
├── Content/
│   ├── Items/
│   │   ├── RaiderMark.cs / .png # 掠村令物品与配方
│   │   ├── RevengeHorn.cs / .png # 复仇号角物品与配方
│   │   └── WarDeclaration.cs / .png # 战书物品与配方
│   ├── NPCs/
│   │   ├── VillageResident.cs / .png # 居民与流浪居民 AI、衣装配饰、升镇装备与跨村战斗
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
