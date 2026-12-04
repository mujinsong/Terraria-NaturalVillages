# 自然村落待修复问题

> **修复状态总览**：本文档全部 **10** 项问题（核对基线 v0.3.0 `66be8da`）均已在 **v0.3.1** 完成修复，并通过无头服务端双阶段回归测试（`build` + `reload`）。

核对版本为 v0.3.0（`66be8da`）。以下三个建造问题曾在该版本的 tModLoader 服务端测试世界中复现。遗迹拆除优先级最高，因为它会直接改动玩家的建筑。功能预期见[村落设计稿](VILLAGE_DESIGN.md)和[开发文档](DEVELOPMENT.md)。

## 在 v0.3.0 已复现

### 1. ✅ [已修复] 遗迹重建会拆掉玩家方块和新屋地基

- **触发与结果**　在旧地块与新屋占地重叠处放置玻璃。新屋搭框架时会将玻璃和支撑柱下的泥土一并清除。测试中框架阶段返回成功，紧接着的铺墙阶段因缺少地基被拒绝。
- **修复验收**　在同一地块放置旧村屋构件、玩家玻璃和箱子。只有可确认归属的旧构件可以拆除。遇到阻挡时应暂停或另选址。腾出施工空间后，原有地基能支撑新屋完成铺墙、挂旗和入住。[遗迹拆除与范围判断](../NaturalVillages/Common/Systems/ForestHouse.cs#L854)
- **修复说明**　将遗迹传入改为结构化 `RuinedHouse(Origin, Blueprint)`，新增 `IsRemovableRuinTile` / `IsRemovableRuinWall` 严格核对旧村屋框架、木桩、门、家具、旗帜、黏土盆、非玩家草药与规划墙体；玩家玻璃、箱子与天然地基一律禁止拆除并在遇阻时暂停施工或另选址，`DemolishRuinsInFootprint` 仅清理新屋地基以上的已确认旧构件。

### 2. ✅ [已修复] 腐化深处的村屋完工后可能无人入住

- **触发与结果**　同一间门、家具和部落旗齐全的房屋，在普通地面通过入住检查。把周围地层换成大片黑檀石后，原版向导住房评分拒绝该房屋。首户未入住还会卡住村落的常规扩建。
- **修复验收**　在腐化和猩红环境分别建成一间完整村屋，确认首户能入住并继续扩建。拆掉必需家具后仍应判为不宜居。现有测试实际覆盖了腐化环境，猩红是回归时要补测的场景。[村屋评分](../NaturalVillages/Common/Systems/ForestHouse.cs#L1170) · [邪恶评分钩子](../NaturalVillages/Common/Systems/VillageSystem.cs#L2762)
- **修复说明**　在 `VillageSystem` 挂钩 `On_WorldGen.GetTileTypeCountByCategory`，仅在 `CheckingVillageHouse == true` 且查询 `TileScanGroup.TotalGoodEvil` 时返回 `0`，使腐化/猩红村屋可正常通过 `ScoreRoom` 入住并继续扩建，同时完整保留家具、门、墙体与旗帜校验，且不影响原版城镇 NPC。

### 3. ✅ [已修复] 混合风格村屋选中了猩红沙地，却无法开工

- **触发与结果**　让沙漠村向一片足够深的猩红沙扩建。选址接受当地地形，但施工只用原村的沙漠类型检查地基。测试中，同一地块的纯猩红蓝图通过，沙漠与猩红混合蓝图卡在框架阶段。
- **修复验收**　在同一片猩红沙上走完选址、搭框架、铺墙和入住流程。新屋保留沙漠主材与猩红装饰，仍归原村。另测森林村预定地块的支撑草地在施工前变成神圣草的情况。[混合地块选址](../NaturalVillages/Common/Systems/ForestHouse.cs#L199) · [施工地基检查](../NaturalVillages/Common/Systems/ForestHouse.cs#L727)
- **修复说明**　在 `VillageBiomeCatalog` 新增 `IsConstructionGroundForBlueprint`、`IsConstructionBackgroundForBlueprint` 与 `DetectPlotAccentBiome`，施工阶段同时接纳主风格、辅风格及对应蔓延变体地层/墙体（含猩红沙与施工前转为神圣草的草地）。

## 从源码定位，待游戏内复测

### 4. ✅ [已修复] 猎户按住所生态发放战利品

- **触发与结果**　猎户住在森林、实际到邻近雪原巡猎时，系统仍取房屋坐标判定生态，白天直接从该生态的掉落池抽物品入箱。发放流程没有读取本次巡猎的位置或结果。
- **修复验收**　让同一名猎户完成一次跨群系巡猎，确认回家后按实际狩猎地点结算一次。再让猎户全天无法出村，确认当天没有凭空增加巡猎收益。[跨群系巡猎记录](../NaturalVillages/Common/Systems/VillageSystem.cs#L2147) · [回家结算入箱](../NaturalVillages/Common/Systems/VillageSystem.cs#L2225)
- **修复说明**　移除白天直接按房屋坐标结算猎户战利品的逻辑；改为在猎户实际离开村落警戒范围时（或离线寻路验证真实可出村时）于 `WorkData` 记录 `PendingHuntDay` 与实际外部生态 `PendingHuntBiome`，待猎户回到屋内后按实际巡猎生态一次性结算；全天受阻无法出村时不产生收益。

### 5. ✅ [已修复] 玩家远离会中断复仇日远征

- **触发与结果**　让两个相距较远的村落宣战，在次日黎明前离开出发村，只在防守村等待。士兵生成需要玩家靠近，已生成的士兵在玩家远离后也会被移除。此检查发生在分配行军目标之前。
- **修复验收**　在道路可通行的测试世界里，只在防守村等待也能遇到来袭士兵。再让两名联机玩家中途离开行军路线，存档重进后检查部队能继续推进，同一户士兵只出现一次。[离线推进与远征生成](../NaturalVillages/Common/Systems/VillageSystem.cs#L2268)
- **修复说明**　为每户新增持久化 `MarchPosition`（`MarchX`/`MarchY`），在 `UpdateResident` 范围判定前识别复仇日出征士兵；无玩家靠近当前行军坐标时保存坐标并沿可通行地形离线推进，进入防守村或沿途玩家视野后在当前行军坐标刷出唯一实例并查重防复制。

## 早期版本发现、在 v0.3.0 源码中仍可见的问题

下列条目均已完成修复，并在 v0.3.1 逐项通过服务端与重载回归验证。

| 状态 | 问题 | 修复验收 | 修复说明 |
| --- | --- | --- | --- |
| ✅ 已修复 | 扩建时没有传入世界生成的保护区记录。仅通过地形方块识别特殊建筑时，其他模组预留的空地可能被选中。 | 在有效空地登记保护区并触发扩建，确认村落选择另一块地。重进世界后再测一次。[保护区校验](../NaturalVillages/Common/Systems/VillageSystem.cs#L1641) | 挂钩 `On_StructureMap.AddProtectedStructure` / `Reset` 并同步外部 `_protectedStructures`，持久化至 `ProtectedStructures`，全部选址与扩建路径均纳入校验。 |
| ✅ 已修复 | 默认位置的产出箱改名后，居民无法认回箱子，旧箱还会挡住备用位置。 | 给原箱改名并重进世界，农夫仍能往同一箱子存放收成，原有物品完好。拆除后换上的玩家箱子应单独验证归属。[产出箱识别](../NaturalVillages/Common/Systems/VillageLivelihood.cs#L784) | 通过 `VillageOreHistory.PlayerChests`（挂钩 `On_Chest.CreateChest`/`DestroyChest` 并存档）区分玩家箱与村民箱，改名仍可认回；若被替换为玩家箱则不占用并自动启用 `house.X + 9` 无重叠备用箱位（必要时上移屋内火把）。 |
| ✅ 已修复 | 农夫可能接管玩家补种的同种草药。作物归属只核对原先记录的品种和当前图块。 | 收掉农夫的草药并立刻补种同品种。等作物成熟后，农夫应留给玩家自行采收。[作物识别](../NaturalVillages/Common/Systems/VillageLivelihood.cs#L323) | 通过 `VillageOreHistory.PlayerCrops`（挂钩 `PlaceAlch`/`PlaceTile`/`ReplaceTile`/`KillTile` 并存档）追踪玩家种植草药，`IsOwnCrop` 严格排除玩家补种作物。 |
| ✅ 已修复 | 矿工忽略与平坦洞穴地板齐平、顶部裸露的矿石。搜索范围仅覆盖落脚点上方两行。 | 在矿工旁边的地板嵌入天然铜矿，确认能从邻格安全开采并入箱，矿工脚下的支撑保持完整。[采矿搜索](../NaturalVillages/Common/Systems/VillageLivelihood.cs#L367) | `Mine` 搜索范围扩展至邻格 `y == stand.Y` 且正上方无图块/液体的裸露矿石，不挖矿工脚下支撑块 `(stand.X, stand.Y)`。 |
| ✅ 已修复 | 客户端可以自行把工作目标标记为受阻，再次收到相同服务端目标时不会恢复。 | 在联机客户端制造短暂阻挡，清除后由服务端继续指向原工作地点，确认两端居民恢复前往同一目标。[目标同步](../NaturalVillages/Content/NPCs/VillageResident.cs#L342) · [停滞判定](../NaturalVillages/Content/NPCs/VillageResident.cs#L772) | `UpdateWorkProgress` 仅由服务端/单机权威判定 `workBlocked`（含定期重试恢复），`ReceiveExtraAI` 收到服务端非空目标时即使坐标相同亦清除 `workBlocked` 恢复移动。 |
