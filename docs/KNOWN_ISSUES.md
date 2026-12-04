# 自然村落待修复问题

复查基线为 v0.3.1（`a5784c9`），以下 10 项问题已于 **v0.3.2** 全部修复，并通过 Release 零警告打包与隔离世界 tModLoader 无头服务端双阶段（`build` + `reload`）回归验收。玩法预期见[村落设计稿](VILLAGE_DESIGN.md)和[开发文档](DEVELOPMENT.md)。

## 服务端已复现

### ✅ [已修复] 高优先级 · 遗迹重建仍会误拆同材质的玩家墙

旧测试中的玻璃和泥土地基已能保住。玩家若用相同木墙补回遗迹原墙的位置，重建仍会拆掉这段新墙。服务端测试确认，手动放置的木墙在搭框架后消失。当前判断依据是旧蓝图的坐标和材质，相同材料的玩家补建会命中同一条件。[旧墙识别](../NaturalVillages/Common/Systems/ForestHouse.cs#L1438) · [拆除流程](../NaturalVillages/Common/Systems/ForestHouse.cs#L865)

**验收**　在遗迹中保留一段原墙，再由玩家用同种木墙补另一段。重建只可清理可证实属于旧村屋的构件。遇到玩家墙时暂停或另选址，并再次验证玻璃、箱子和地基的保护。

**修复说明**　在 `VillageOreHistory` 扩展持久化图块/墙体归属集合（`PlayerTiles`/`PlayerWalls`/`VillageTiles`/`VillageWalls` 与 `HasOwnershipV2` 向下兼容迁移），通过 `On_WorldGen` 钩子与 `ForestHouse` 建造确定性记录区分村屋原构件与玩家补建；`IsRemovableRuinWall`、`IsRemovableRuinAttachment` 与 `IsRemovableRuinStructure` 仅允许拆除已确认归属村落的构件，遇玩家同材质墙、玻璃或箱子时立即暂停或避让另选址。已在无头服务端验证通过。

### ✅ [已修复] 高优先级 · 地下通道仍会挖掉玩家铺过的石块

在两处地下村屋的通道位置放一块染红的石块，触发连接后，测试中的石块被清除。开凿主要按图块类型判断是否可挖。房屋选址已有持久化保护区检查，通道和城防施工仍有各自的检查，其中未使用这份记录。[通道检查与开凿](../NaturalVillages/Common/Systems/VillageFortification.cs#L130) · [城防用地检查](../NaturalVillages/Common/Systems/VillageFortification.cs#L566) · [已登记的保护区](../NaturalVillages/Common/Systems/VillageSystem.cs#L2200)

**验收**　在通道候选线上分别放入玩家石块和只有地图登记的保护区，确认施工绕行或放弃，且原地形保留。用纯天然的短隔墙做对照，确认安全通道仍能建成。对城防占地重复保护区测试。

**修复说明**　`TryBuildUndergroundConnector` 改为先整体校验多条绕行候选轮廓（含玩家放置图块/墙体、油漆/隐形/全亮标记与 `VillageSystem.CanPlaceInStructures` 持久化保护区检查），通过后再施工，遇阻安全绕行或零改动放弃；海洋栈桥与十户城防（`CanPlaceFortificationArea`）同样接入持久化保护区与玩家修改检测。已在无头服务端 `build` 与 `reload` 阶段验证通过。

### ✅ [已修复] 中优先级 · 复仇日离线行军走不了上下通道

v0.3.1 已保存远征位置，并能在玩家离开后继续尝试沿水平方向推进。服务端复测中，目标与士兵横坐标相同、垂直坐标不同时，离线步进直接返回原位。地下两村上下相邻时，即使有楼梯或平台通道，士兵也可能一直到不了对方村。[离线行军步进](../NaturalVillages/Common/Systems/VillageSystem.cs#L2895) · [二维可通行寻路](../NaturalVillages/Common/Systems/VillageSystem.cs#L3038)

**验收**　让两座上下相邻的地下村通过可走的台阶相连。防守村附近只有一名玩家时，远征队应能经过台阶抵达。另测需绕开障碍的路线，以及存档重载后的进度和士兵数量。

**修复说明**　新增二维 A* 可通行寻路 `PlanWalkableRoute`，支持水平/台阶/斜坡、同列上下平台梯井及绕障回路，并统一供给离线 `AdvanceOfflineMarch` 与在线行军路径点；`VillageResident.WalkTowards` 同步支持平台下行（`stairFall`）、台阶踏上与开门通行。已在无头服务端验证同 X 垂直平台阶梯、反向绕障路径及重载后 `MarchY` 进度续行与单实例不重复生成。

## 源码已定位，待游戏内验证

| 状态 | 问题 | 触发条件与验收 | 修复说明 |
| --- | --- | --- | --- |
| ✅ 已修复 | 猎户战死后仍可能结算战利品 | 猎户离村后阵亡，死亡流程清除 NPC 但保留待结算记录。结算把夜间缺少 NPC 视为已归家，有可能在重生冷却期间把战利品放进箱子。用傍晚出村后阵亡的猎户做回归，确认未返回的这次巡猎不会结算。[死亡处理](../NaturalVillages/Common/Systems/VillageSystem.cs#L1188) · [回家判定](../NaturalVillages/Common/Systems/VillageSystem.cs#L2795) | `OnResidentKilled` 与 `RevokeHousehold` 立即清除 `PendingHuntDay`/`PendingHuntBiome`；持久化保存 `RespawnTicks` 且 `TrySettleHunterAtHome` 在重生冷却期间直接跳过结算。已在无头服务端验证通过。 |
| ✅ 已修复 | 观战会改变中立村猎户的工作 | A 村和 B 村过复仇日时，已有 NPC 的中立 C 村猎户会按全局状态停止巡猎。后台游猎按本村是否参战判断，玩家离开后，同一猎户可能恢复产出。验收时比较有玩家旁观与离开两种情况，中立村都应继续日常巡猎。[按村复仇战判定](../NaturalVillages/Content/NPCs/VillageResident.cs#L482) · [村落参战状态](../NaturalVillages/Common/Systems/VillageSystem.cs#L85) · [后台巡猎](../NaturalVillages/Common/Systems/VillageSystem.cs#L2749) | 新增按村落判定的 `VillageSystem.IsVillageInRevengeWar(villageId)` 替换 `VillageResident.AI` 中的全局复仇日判断，确保中立村无论有玩家观战还是离线均照常巡猎结算。已在无头服务端验证通过。 |
| ✅ 已修复 | 战书交付失败仍被消耗，跨世界可能认错村 | 记录 A 村后，等它成为废墟再交给 B 村，宣战被拒绝后仍会清空物品。战书也只记村落 ID 和生态，带到另一个世界遇到相同 ID 时可能认错村。验收应覆盖失效来源与跨世界交付，并确认只有有效宣战才消耗战书。[战书保存](../NaturalVillages/Content/Items/WarDeclaration.cs#L37) · [交付与消耗](../NaturalVillages/Content/Items/WarDeclaration.cs#L90) · [服务端校验](../NaturalVillages/Common/Systems/VillageSystem.cs#L1137) | 世界存档新增唯一 `WorldUid` 并同步至客户端；战书记录 `RecordedWorldId` 与 `RecordedWorldUid`，仅在同世界、双方存活且尚未敌对时宣战并由服务端确认消耗（联机经 `ConsumeDiplomacyItem` 回执扣减），无效交付提示且保留战书。已在无头服务端验证通过。 |
| ✅ 已修复 | 同时使用号角可能重复扣除 | 两名联机玩家在同一次状态同步前使用号角，各自客户端都可能扣除一只号角，服务端只接受一次预约。用两个客户端同时使用，确认成功预约的一方才消耗一只号角。[号角使用](../NaturalVillages/Content/Items/RevengeHorn.cs#L29) · [预约去重](../NaturalVillages/Common/Systems/VillageSystem.cs#L1167) · [回执扣减](../NaturalVillages/Common/Systems/VillageSystem.cs#L1404) | `RevengeHorn.ConsumeItem` 改为 `false`，避免客户端本地预扣；联机模式下由服务端 `HandlePacket` 原子判定 `ScheduleRevengeDay` 后仅向预约成功的客户端发送 `ConsumeDiplomacyItem` 扣减一只号角，并补充 `SendHostilitySync` 活跃客户端防护。已在无头服务端双客户端包模拟验证通过。 |
| ✅ 已修复 | 南瓜收获仍可能把玩家补种的作物当成村民的 | 农夫登记南瓜位置后，玩家在同处补种，收获只比对南瓜图块和内部阶段。代码还会先入箱再尝试拆除南瓜。用同位置补种、未成熟以及图块受保护三种场景验证，只有村民拥有且实际成功采收的成熟南瓜才能入箱。[南瓜管理](../NaturalVillages/Common/Systems/VillageLivelihood.cs#L189) · [安全采收](../NaturalVillages/Common/Systems/VillageLivelihood.cs#L360) | 挂钩 `On_WorldGen.PlacePumpkin`/`PlaceObject` 记录玩家补种与村民南瓜归属；`IsOwnPumpkin` 校验 2×2 连贯归属且未标记，`IsMaturePumpkin` 检查成熟帧（`TileFrameX >= 144`，未成熟仅催熟不入箱），`TryHarvestPumpkin` 先校验箱位与保护区、实测 `KillTile` 清除后再入箱。已在无头服务端验证三种场景通过。 |
| ✅ 已修复 | 野生居民在平地可能一直无法显示 | 野生居民按尚未建成的房屋地板高度生成记录，该格在平地上通常是空气。附近有玩家时，生成 NPC 却要求该坐标有可站立方块。后台游荡也只更新横坐标。验收时在安全平地生成一名野生居民，确认玩家能看到它沿地面移动，并验证有隔墙时要走通道才能入籍。[落地解析](../NaturalVillages/Common/Systems/VillageSystem.cs#L1725) · [后台移动](../NaturalVillages/Common/Systems/VillageSystem.cs#L1850) · [实体同步](../NaturalVillages/Common/Systems/VillageSystem.cs#L1998) | 新增 `TryResolveWildStandTile` 在生成与实体化时自动贴合真实可站立地面；离线/在线游荡均沿真实地形步进并按最近村屋寻路，仅当经无阻挡可通行通道抵达村门附近才允许入籍。已在无头服务端验证平地可见移动、封墙阻断与开通道后顺利入籍。 |
| ✅ 已修复 | 栈桥和通道施工临时受阻后缺少重试 | 新屋完工时只尝试连接最近的一间。玩家正站在路线上会阻止当次施工，离开后连接不会自动补建。验收时在新屋完工时挡住连接线，离开后应能继续施工，或能选另一间可达的房屋。[连接触发与重试](../NaturalVillages/Common/Systems/VillageSystem.cs#L2454) · [通道阻挡检查](../NaturalVillages/Common/Systems/VillageFortification.cs#L130) | `Household` 持久化新增 `ConnectorBuilt` 与冷却 `ConnectorRetryTicks`；`TryConnectHousehold` 按距离依次尝试所有已完工邻屋，若全部临时受阻（如玩家挡路）则在 `PostUpdateWorld` 自动冷却重试并在路通后补建。已在无头服务端验证玩家离场后自动补建与跳过受阻最近邻屋改连次近可达房屋。 |
