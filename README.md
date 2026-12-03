# Natural Villages（自然村落）

![Natural Villages](docs/images/banner.jpg)

> 内部 Mod 名为 `NaturalVillages`。配图为宣传插画，并非游戏内截图。

一款面向 Terraria（tModLoader 1.4.4）的开源模组：在地表森林与地下洞穴中自然定居并逐户扩建的村落。居民在房屋落成后按人口比例分化为不同职业，自主进行农耕、采矿、圈养小动物、防卫与野外狩猎，村落与生产进度随世界持久化保存。

An open-source Terraria (tModLoader 1.4.4) mod that adds organic surface and underground villages which expand household by household. Villagers take on specialized roles as the settlement grows—farming, mining, ranching, defending the village, and hunting beyond its borders—with full world-save persistence.

---

## 核心特性 / Features

- **自然选址与分阶段建房 / Organic Site Selection & Staged Construction**
  - 世界生成或首次载入时自动寻找安全的地表森林与地下洞穴定居点，避开受保护结构、液体、电路与玩家建筑。
  - 房屋按「框架 → 墙壁 → 家具」分阶段建造，受阻时自动暂停并等待清理后继续；满 10 户后升级为城镇，支持多锚点向周边安全地形持续扩建。
- **职业分化与日常运作 / Careers & Daily Livelihoods**
  - **农夫（Farmer）**：在屋内放置黏土盆种植并催熟太阳花、闪耀根、月光草，成熟后自动收获并存入产出箱。
  - **矿工（Miner，地下村落专属）**：沿可通行路径在领地内开采自然生成的矿石并入箱，自动避开玩家手动放置或方块替换过的矿石。
  - **养殖户（Rancher）**：在屋旁安全空地布置并照看小动物笼（地表兔子/松鼠，地下蜗牛），修剪杂草并支持捕获领地内自然生成的小动物补齐笼位。
  - **近战/远程士兵（Melee Guard / Archer）**：巡逻并反击侵入村落领地的敌对生物，使用精确碰撞箱测距且不误伤和平小动物。
  - **猎户（Hunter）**：白天沿可行路径走出村落边界，在外围清剿敌对生物，夜晚返回居所。
- **部落旗、掠村令与永久敌对 / Village Banners, Raider's Mark & Permanent Hostility**
  - 每座村屋在「家具」阶段会自动在天花板中央挂上对应的**部落旗（Village Banner）**（森林绿金纹章 / 洞穴蓝晶纹章），使该房屋仅限村落居民居住，彻底禁止原版城镇 NPC 自动或手动入住（紧邻的玩家自建房不受影响）。
  - 部落旗平时受到保护，无法被镐子、爆炸物、致动器、锤子或方块替换破坏；在工作台合成并背包携带**掠村令（Raider's Mark）**（10 木材 + 10 石块 + 3 火把，亦兼容原版臭虫剑）后，可拆毁部落旗（拆掉即销毁，不掉落物品）并攻击村落居民。
  - 拆毁部落旗会永久解除该房屋的村落归属权（原版城镇 NPC 随后可入住），并令该村落对破坏者永久敌对（随世界持久化保存且联机同步）：士兵与猎户会主动追击/射击敌对玩家，普通与生产居民会在近距离近战反击。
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
│       ├── ForestHouse.cs       # 选址、分阶段建房、部落旗挂设与宜居检测
│       ├── ResidentPhysics.cs   # 斜坡、半砖、平台站立与净空物理
│       ├── ResidentRole.cs      # 居民职业枚举
│       ├── VillageLivelihood.cs # 农夫/矿工/养殖户逻辑与玩家矿石追踪
│       └── VillageSystem.cs     # 村落生命周期、部落旗保护、永久敌对存档与联机同步
├── Content/
│   ├── Items/
│   │   ├── RaiderMark.cs        # 掠村令物品与合成配方
│   │   └── RaiderMark.png
│   ├── NPCs/
│   │   ├── VillageResident.cs   # 居民 AI、巡逻、寻路、敌对反击与联机同步
│   │   └── VillageResident.png  # 居民贴图
│   ├── Projectiles/
│   │   └── ResidentArrow.cs     # 居民箭（支持对怪友善与对敌对玩家精准敌对）
│   └── Tiles/
│       ├── VillageBanner.cs     # 部落旗图块与天花板防拆/防爆/防斜坡保护
│       └── VillageBanner.png    # 森林与洞穴双样式部落旗贴图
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
