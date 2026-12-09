using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Players;
using NaturalVillages.Content.Items;
using NaturalVillages.Content.NPCs;
using NaturalVillages.Content.Tiles;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;

namespace NaturalVillages.Common.Systems;

public sealed class VillageSystem : ModSystem
{
	private const int ForestVillageId = 1;
	private const int CaveVillageId = 2;
	private const double FirstStageDelay = 45 * 60;
	private const double StageDelay = 22 * 60;
	private const double RetryDelay = 5 * 60;
	private const int ResidentRespawnDelayDays = 3;
	private const int ResidentRespawnDelay = ResidentRespawnDelayDays * 86_400;
	private const int HouseRepairIntervalTicks = 1800;
	private const int GrowthIntervalDays = 3;
	private const int UndergroundWorldGenChancePercent = 30;
	private const int UndergroundGrowthChancePercent = 30;
	private const int MaxMarchPathfindsPerTick = 4;
	private const int MaxCombatPathfindsPerTick = 8;
	private const int MapSyncIntervalTicks = 120;
	private const int BannerHintDelay = 180;
	private const int FortStageDelay = 20 * 60;
	private const int ConnectorRetryDelay = 60;
	private const int MaxConnectorRetryDelay = 1200;
	private const int MaxWildMigrants = 24;
	private const int NaturalRevengeIntervalDays = 7;

	internal readonly record struct MapVillagePin(int Id, VillageBiome Biome, int Occupied, Vector2 WorldCenter);
	internal readonly record struct MapResidentPin(int VillageId, int HouseholdId, VillageBiome Biome, ResidentRole Role, Vector2 WorldCenter);

	private enum PacketType : byte
	{
		RequestHostilitySync = 1,
		SyncHostility = 2,
		RequestScheduleRevengeDay = 3,
		RequestDeclareWar = 4,
		ConsumeDiplomacyItem = 5,
		ReportPlayerAggression = 6,
		SyncMapSnapshot = 7,
	}

	internal static bool CheckingVillageHouse;
	internal static bool DemolishingRuin;
	private static readonly FieldInfo? ProtectedStructuresField =
		typeof(StructureMap).GetField("_protectedStructures", BindingFlags.Instance | BindingFlags.NonPublic);
	private static bool addingOwnVillageStructure;
	private static int activeTilePlayer = -1;
	private static readonly Dictionary<int, HashSet<string>> clientHostilePlayers = [];
	private static readonly Dictionary<int, HashSet<int>> clientHostileVillages = [];
	private static readonly Dictionary<int, VillageBiome> clientActiveVillages = [];
	private static readonly List<MapVillagePin> clientMapVillages = [];
	private static readonly List<MapResidentPin> clientMapResidents = [];
	private static string clientWorldUid = string.Empty;
	private static bool clientRevengeDayActive;
	private static int clientRevengeDayScheduled = -1;
	private static int clientGameDay;
	private static uint clientPendingHornUntilTick;

	private readonly List<Village> villages = [];
	private readonly Dictionary<int, Village> villageById = [];
	private readonly List<WildMigrant> wildMigrants = [];
	private readonly List<Rectangle> protectedStructures = [];
	private readonly HashSet<Rectangle> protectedStructureSet = [];
	private readonly HashSet<Rectangle> ownVillageStructures = [];
	private readonly List<Rectangle> activePlotsBuffer = [];
	private readonly Queue<int> pendingGrowthVillageIds = [];
	private readonly List<MapVillagePin> cachedServerMapVillages = [];
	private readonly List<MapResidentPin> cachedServerMapResidents = [];
	private readonly Dictionary<(int VillageId, int HouseholdId), VillageResident> activeActorsByHousehold = [];
	private readonly PriorityQueue<Point, int> astarOpen = new();
	private readonly HashSet<Point> astarOpenNodes = [];
	private readonly Dictionary<Point, int> astarGScore = [];
	private readonly Dictionary<Point, Point> astarCameFrom = [];
	private readonly Dictionary<Point, Vector2> astarBottomAt = [];
	private readonly HashSet<Point> astarClosed = [];
	private string worldUid = string.Empty;
	private int nextVillageId = 3;
	private bool surveyedForest;
	private bool surveyedCave;
	private bool surveyedWorldBiomes;
	private bool seededWildBiomes;
	private bool wasDay;
	private int gameDay;
	private int marchPathfindsThisTick;
	private int combatPathfindsThisTick;
	private ulong combatPathfindBudgetTick = ulong.MaxValue;
	private List<Rectangle>? lastExternalStructuresRef;
	private int lastExternalStructureCount;
	private int lastProtectedListCount;
	private bool activePlotsDirty = true;
	private int activePlotsVillageCount;
	private int activePlotsTotalHouseholds;
	private ulong lastMapSnapshotTick = ulong.MaxValue;
	private int lastMapSnapshotVillageCount;
	private int lastMapSnapshotHouseholdCount;
	private ulong activeActorsBuildTick = ulong.MaxValue;
	private int revengeDayScheduled = -1;
	private bool revengeDayActive;
	private int revengeStartDay = -1;

	internal static bool HasAnyActiveResidentNpc { get; private set; }
	internal static void NotifyActiveResident() => HasAnyActiveResidentNpc = true;

	internal static bool IsRevengeDayActive =>
		Main.netMode == NetmodeID.MultiplayerClient
			? clientRevengeDayActive
			: ModContent.GetInstance<VillageSystem>().revengeDayActive;

	internal static bool IsVillageInRevengeWar(int villageId)
	{
		if (villageId <= 0 || !IsRevengeDayActive)
		{
			return false;
		}

		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return (clientHostileVillages.TryGetValue(villageId, out HashSet<int>? hostileVillages) && hostileVillages.Count > 0)
				|| (clientHostilePlayers.TryGetValue(villageId, out HashSet<string>? hostilePlayers) && hostilePlayers.Count > 0);
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		return village is not null && !village.IsRuined
			&& (village.HostileVillages.Count > 0 || village.HostilePlayers.Count > 0);
	}

	internal static bool IsNextDawnRevengeDayScheduled()
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientRevengeDayScheduled > clientGameDay;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		return system.revengeDayScheduled > system.gameDay;
	}

	internal static bool HasPendingClientHornRequest() =>
		Main.netMode == NetmodeID.MultiplayerClient && Main.GameUpdateCount < clientPendingHornUntilTick;

	internal static string GetCurrentWorldUid()
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientWorldUid;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		if (string.IsNullOrEmpty(system.worldUid))
		{
			system.worldUid = Guid.NewGuid().ToString("N");
		}

		return system.worldUid;
	}

	internal static bool IsVillageActiveForDiplomacy(int villageId, out VillageBiome biome)
	{
		if (villageId <= 0)
		{
			biome = VillageBiome.Forest;
			return false;
		}

		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientActiveVillages.TryGetValue(villageId, out biome);
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		if (village is not null && !village.IsRuined)
		{
			biome = village.Biome;
			return true;
		}

		biome = VillageBiome.Forest;
		return false;
	}

	internal static void ConsumeOneItem(Item item)
	{
		if (item.IsAir)
		{
			return;
		}

		if (item.stack > 1)
		{
			item.stack--;
		}
		else
		{
			item.TurnToAir();
		}
	}

	public override void Load()
	{
		On_WorldGen.MoveTownNPC += FilterMoveTownNpcWithBanner;
		On_WorldGen.ScoreRoom += FilterScoreRoomWithBanner;
		On_WorldGen.GetTileTypeCountByCategory += IgnoreEvilBiomeForVillageHouse;
		On_WorldGen.KillTile += ProtectVillageBannerKillTile;
		On_MessageBuffer.GetData += TrackTileManipulationPlayer;
		On_Wiring.DeActive += ProtectBannerCeilingActuation;
		On_StructureMap.AddProtectedStructure += TrackProtectedStructure;
		On_StructureMap.Reset += TrackStructureMapReset;
	}

	public override void Unload()
	{
		On_WorldGen.MoveTownNPC -= FilterMoveTownNpcWithBanner;
		On_WorldGen.ScoreRoom -= FilterScoreRoomWithBanner;
		On_WorldGen.GetTileTypeCountByCategory -= IgnoreEvilBiomeForVillageHouse;
		On_WorldGen.KillTile -= ProtectVillageBannerKillTile;
		On_MessageBuffer.GetData -= TrackTileManipulationPlayer;
		On_Wiring.DeActive -= ProtectBannerCeilingActuation;
		On_StructureMap.AddProtectedStructure -= TrackProtectedStructure;
		On_StructureMap.Reset -= TrackStructureMapReset;
		CheckingVillageHouse = false;
		DemolishingRuin = false;
		addingOwnVillageStructure = false;
		activeTilePlayer = -1;
		clientHostilePlayers.Clear();
		clientHostileVillages.Clear();
		clientActiveVillages.Clear();
		clientMapVillages.Clear();
		clientMapResidents.Clear();
		clientWorldUid = string.Empty;
		clientRevengeDayActive = false;
		clientRevengeDayScheduled = -1;
		clientGameDay = 0;
		clientPendingHornUntilTick = 0;
	}

	public override void OnWorldLoad() => Reset();

	public override void OnWorldUnload() => Reset();

	public override void PostWorldGen()
	{
		SyncExternalProtectedStructures();
		SurveyWorldBiomes(GenVars.structures);
	}

	public override void PostWorldLoad()
	{
		var world = Main.ActiveWorldFileData;
		if (!surveyedWorldBiomes && !surveyedForest && world.WorldGenModsRecorded
			&& world.TryGetModVersionGeneratedWith(Mod.Name, out _))
		{
			surveyedForest = true;
			surveyedWorldBiomes = true;
		}

		if (!surveyedWorldBiomes && !surveyedForest)
		{
			SurveyWorldBiomes(GenVars.structures);
		}
		else
		{
			surveyedWorldBiomes = true;
			surveyedForest = true;
			surveyedCave = true;
			seededWildBiomes = true;
		}

		MigrateVillageBanners();
		SeedLegacyOwnershipIfNeeded();
		wasDay = Main.dayTime;
	}

	private void SeedLegacyOwnershipIfNeeded()
	{
		if (!VillageOreHistory.NeedsLegacyOwnershipSeed)
		{
			return;
		}

		// Legacy v0.3.1 saves recorded no wall/tile provenance, so never claim pre-upgrade walls or tiles as confirmed village property.
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (Household household in village.Households)
			{
				if (household.Revoked || !household.WorkData.ContainsKey("PumpkinX") || !household.WorkData.ContainsKey("PumpkinY"))
				{
					continue;
				}

				int px = household.WorkData.GetInt("PumpkinX");
				int py = household.WorkData.GetInt("PumpkinY");
				for (int tx = px; tx <= px + 1; tx++)
				{
					for (int ty = py - 1; ty <= py; ty++)
					{
						if (WorldGen.InWorld(tx, ty)
							&& Main.tile[tx, ty].HasTile
							&& Main.tile[tx, ty].TileType == TileID.Pumpkins
							&& !VillageOreHistory.IsPlayerModifiedTileOrWall(tx, ty))
						{
							VillageOreHistory.RecordVillageTile(tx, ty);
						}
					}
				}
			}
		}

		VillageOreHistory.NeedsLegacyOwnershipSeed = false;
	}

	public override void PostUpdateWorld()
	{
		marchPathfindsThisTick = 0;
		ResetCombatPathfindBudget();
		if (Main.dayTime && !wasDay)
		{
			OnDawn();
		}
		else if (!Main.dayTime && wasDay)
		{
			OnNightfall();
		}

		wasDay = Main.dayTime;
		bool refreshResidents = Main.GameUpdateCount % 30 == 0;
		if (refreshResidents)
		{
			RefreshActiveHouseholdActors();
		}

		bool anyActiveNpc = false;
		List<Rectangle>? cachedActivePlots = null;
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				if (refreshResidents)
				{
					foreach (Household household in village.Households)
					{
						UpdateResident(village, household, villageAtWar: false);
						if (household.GetResident() is not null)
						{
							anyActiveNpc = true;
						}
					}
				}

				continue;
			}

			bool villageAtWar = revengeDayActive && (village.HostileVillages.Count > 0 || village.HostilePlayers.Count > 0);
			bool checkThreatNow = !Main.dayTime && !villageAtWar && refreshResidents;
			bool nightThreat = checkThreatNow && GetOrRefreshNightThreat(village);
			foreach (Household household in village.Households)
			{
				if (household.RespawnTicks > 0)
				{
					if (household.RespawnDay > 0 && gameDay < household.RespawnDay)
					{
						if (household.RespawnTicks > 1)
						{
							household.RespawnTicks--;
						}
					}
					else
					{
						household.RespawnTicks--;
						if (household.RespawnTicks == 0)
						{
							household.RespawnDay = -1;
						}
					}
				}

				if (!household.Revoked)
				{
					if (household.Stage != HouseStage.Complete)
					{
						UpdateConstruction(village, household);
					}
					else
					{
						if (household.Occupied && household.RespawnTicks <= 0
							&& (Main.GameUpdateCount + (uint)(household.Id * 53 + village.Id * 131)) % HouseRepairIntervalTicks == 0
							&& ForestHouse.HasBanner(household.Origin))
						{
							RepairHouseholdIfNeeded(household);
						}

						if (!household.ConnectorBuilt)
						{
							if (household.ConnectorRetryTicks > 0)
							{
								household.ConnectorRetryTicks--;
							}
							else
							{
								TryConnectHousehold(village, household);
							}
						}

						if (!household.Occupied && refreshResidents)
						{
							TryOccupy(village, household);
						}
						else if (!villageAtWar && household.Occupied && Main.dayTime
							&& IsLivelihood(household.Role)
							&& household.LastWorkDay < gameDay)
						{
							if (household.WorkRetryTicks > 0)
							{
								household.WorkRetryTicks--;
							}
							else
							{
								cachedActivePlots ??= GetActivePlots();
								household.WorkTarget = VillageLivelihood.TryWork(household.Role, household.Origin,
									household.PrimaryBiome, village.Territory, cachedActivePlots, household.WorkData, out bool completed);
								if (completed)
								{
									household.LastWorkDay = gameDay;
								}
								else
								{
									household.WorkRetryTicks = (int)RetryDelay;
								}
							}
						}
						else if (!villageAtWar && household.Occupied && household.RespawnTicks <= 0 && Main.dayTime
							&& household.Role == ResidentRole.Hunter
							&& household.LastWorkDay < gameDay)
						{
							UpdateOfflineHunterOuting(village, household);
						}
					}

					UpdateOfflineSoldierMarch(village, household, villageAtWar);
				}

				if (refreshResidents)
				{
					UpdateResident(village, household, villageAtWar, nightThreat);
					if (household.GetResident() is not null)
					{
						anyActiveNpc = true;
					}
				}

				if (!household.Revoked && household.Stage == HouseStage.Complete)
				{
					TrySettleHunterAtHome(village, household, villageAtWar);
				}
			}

			// Ten-household Town fortification staged construction by Ordinary residents.
			if (village.IsTown && village.TownFortStage < VillageFortification.MaxFortStage && HasActiveOrdinary(village))
			{
				if (village.FortRetryTicks > 0)
				{
					village.FortRetryTicks--;
				}
				else
				{
					village.FortRetryTicks = FortStageDelay;
					List<Point> activeOrigins = GetActiveHouseOrigins(village);
					if (VillageFortification.TryBuildTownFortificationStage(village.Biome, village.Bounds, activeOrigins, village.TownFortStage))
					{
						village.TownFortStage++;
						Mod.Logger.Info($"Town {village.Id} ({village.Biome}) finished fortification stage {village.TownFortStage}.");
					}
				}
			}
		}

		if (refreshResidents)
		{
			if (wildMigrants.Count > 0)
			{
				UpdateWildMigrants();
				foreach (WildMigrant migrant in wildMigrants)
				{
					if (migrant.GetNpc() is not null)
					{
						anyActiveNpc = true;
						break;
					}
				}
			}

			HasAnyActiveResidentNpc = anyActiveNpc;
			UpdateRevengeDayCompletion();
		}

		if (Main.netMode == NetmodeID.Server && Main.GameUpdateCount % MapSyncIntervalTicks == 0)
		{
			SendMapSnapshot();
		}

		ProcessPendingVillageGrowth(maxCount: 1);
		marchPathfindsThisTick = 0;
		ResetCombatPathfindBudget();
	}

	private void OnDawn()
	{
		gameDay++;
		foreach (Village village in villages)
		{
			bool welcomedReplacement = false;
			foreach (Household household in village.Households)
			{
				household.WorkRetryTicks = 0;
				household.PendingNightReturn = false;
				if (!household.Revoked && household.Occupied && household.Stage == HouseStage.Complete
					&& household.RespawnDay > 0 && gameDay >= household.RespawnDay
					&& ForestHouse.HasBanner(household.Origin))
				{
					RepairHouseholdIfNeeded(household);
					household.VisualSeed = (byte)((household.VisualSeed + 1 + Main.rand.Next(255)) & 0xFF);
					household.ResidentStyle = household.AccentBiome;
					household.RespawnDay = -1;
					household.RespawnTicks = 0;
					welcomedReplacement = true;
					Mod.Logger.Info($"Village {village.Id}, household {household.Id} welcomed replacement resident after {ResidentRespawnDelayDays} days.");
				}
			}

			if (welcomedReplacement)
			{
				RefillVacantRoles(village);
			}
		}

		if (gameDay > 0 && gameDay % GrowthIntervalDays == 0)
		{
			foreach (Village village in villages)
			{
				if (!village.IsRuined && !pendingGrowthVillageIds.Contains(village.Id))
				{
					pendingGrowthVillageIds.Enqueue(village.Id);
				}
			}
		}

		bool scheduledNow = revengeDayScheduled > 0 && gameDay >= revengeDayScheduled;
		bool naturalNow = !revengeDayActive && HasAnyHostileVillagePair()
			&& gameDay > 0 && gameDay % NaturalRevengeIntervalDays == 0;
		if (scheduledNow || naturalNow)
		{
			revengeDayScheduled = -1;
			if (!revengeDayActive && (HasAnyHostileVillagePair() || HasAnyVillageHostileToPlayer()))
			{
				revengeDayActive = true;
				revengeStartDay = gameDay;
				Mod.Logger.Info($"Revenge Day dawned on day {gameDay}.");
				BroadcastMessage("Mods.NaturalVillages.Messages.RevengeDayDawn", new Color(255, 70, 70));
			}

			SendHostilitySync();
		}
		else if (revengeDayActive && !HasAnyHostileVillagePair() && gameDay > revengeStartDay)
		{
			EndRevengeDay();
		}
	}

	private void OnNightfall()
	{
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			bool villageAtWar = revengeDayActive && (village.HostileVillages.Count > 0 || village.HostilePlayers.Count > 0);
			Rectangle tiles = village.Territory;
			Rectangle pixels = new(tiles.X * 16, tiles.Y * 16, tiles.Width * 16, tiles.Height * 16);
			foreach (Household household in village.Households)
			{
				if (household.Revoked || !household.Occupied || household.Stage != HouseStage.Complete || household.RespawnTicks > 0)
				{
					continue;
				}

				bool isMarchingSoldier = villageAtWar
					&& household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier;
				if (isMarchingSoldier)
				{
					continue;
				}

				household.WorkTarget = null;
				household.PendingNightReturn = true;
				NPC? resident = household.GetResident();
				if (resident is null || household.Actor is null)
				{
					continue;
				}

				Vector2? home = ForestHouse.FindIndoorHomePosition(household.Origin, VillageResident.HitboxWidth, VillageResident.HitboxHeight);
				if (home is not Vector2 indoorBottom || !ForestHouse.IsHabitable(household.Origin))
				{
					household.PendingNightReturn = false;
					continue;
				}

				ForceReturnResidentHome(household, resident, indoorBottom, pixels);
				household.PendingNightReturn = false;
				if (household.Role == ResidentRole.Hunter)
				{
					TrySettleHunterAtHome(village, household, villageAtWar);
				}
			}
		}
	}

	private static void ForceReturnResidentHome(Household household, NPC resident, Vector2 indoorBottom, Rectangle territoryPixels)
	{
		resident.Bottom = indoorBottom;
		resident.velocity = Vector2.Zero;
		resident.ai[3] = 1;
		household.MarchPosition = null;
		ClearMarchRoute(household);
		household.Actor!.OnRepositioned();
		household.Actor!.SetMarchTarget(null);
		household.Actor!.SetWork(household.Role, null, territoryPixels);
		resident.netUpdate = true;
	}

	private static void RepairHouseholdIfNeeded(Household household)
	{
		HouseBlueprint blueprint = new(household.PrimaryBiome, household.AccentBiome);
		if (!ForestHouse.TryRepairHouse(household.Origin, blueprint))
		{
			return;
		}

		household.HasCachedIndoorBottom = false;
		if (Main.netMode == NetmodeID.Server)
		{
			int postDepth = household.PrimaryBiome == VillageBiome.Ocean ? ForestHouse.OceanStiltDepth : ForestHouse.FoundationDepth;
			NetMessage.SendTileSquare(-1, household.Origin.X, household.Origin.Y,
				ForestHouse.Width, ForestHouse.Height + postDepth);
		}
	}

	private void UpdateRevengeDayCompletion()
	{
		if (!revengeDayActive)
		{
			return;
		}

		if (!HasAnyHostileVillagePair() && !HasAnyVillageHostileToPlayer())
		{
			EndRevengeDay();
		}
	}

	private void EndRevengeDay()
	{
		if (!revengeDayActive)
		{
			return;
		}

		revengeDayActive = false;
		revengeStartDay = -1;
		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				ClearMarchRoute(household);
				household.MarchPosition = null;
				household.Actor?.SetMarchTarget(null);
			}
		}

		Mod.Logger.Info($"Revenge Day concluded on day {gameDay}.");
		BroadcastMessage("Mods.NaturalVillages.Messages.RevengeDayEnded", new Color(240, 210, 110));
		SendHostilitySync();
	}

	public override void SaveWorldData(TagCompound tag)
	{
		if (string.IsNullOrEmpty(worldUid))
		{
			worldUid = Guid.NewGuid().ToString("N");
		}

		tag["WorldUid"] = worldUid;
		tag["SurveyedDuringGeneration"] = surveyedForest;
		tag["SurveyedCave"] = surveyedCave;
		tag["SurveyedWorldBiomes"] = surveyedWorldBiomes;
		tag["SeededWildBiomes"] = seededWildBiomes;
		tag["NextVillageId"] = nextVillageId;
		tag["GameDay"] = gameDay;
		tag["RevengeDayScheduled"] = revengeDayScheduled;
		tag["RevengeDayActive"] = revengeDayActive;
		tag["RevengeStartDay"] = revengeStartDay;
		if (pendingGrowthVillageIds.Count > 0)
		{
			tag["PendingGrowth"] = pendingGrowthVillageIds.ToArray();
		}

		var savedVillages = new List<TagCompound>(villages.Count);
		foreach (Village village in villages)
		{
			var residents = new List<TagCompound>(village.Households.Count);
			foreach (Household household in village.Households)
			{
				var data = new TagCompound
				{
					["Id"] = household.Id,
					["HouseX"] = household.Origin.X,
					["HouseY"] = household.Origin.Y,
					["PrimaryBiome"] = (int)household.PrimaryBiome,
					["AccentBiome"] = (int)household.AccentBiome,
					["ResidentStyle"] = (int)household.ResidentStyle,
					["VisualSeed"] = (int)household.VisualSeed,
					["Stage"] = (int)household.Stage,
					["Occupied"] = household.Occupied,
					["Revoked"] = household.Revoked,
					["ConnectorBuilt"] = household.ConnectorBuilt,
					["TimeRemaining"] = household.TimeRemaining,
					["Role"] = (int)household.Role,
					["LastWorkDay"] = household.LastWorkDay,
					["Work"] = household.WorkData,
				};
				if (household.RespawnTicks > 0)
				{
					data["RespawnTicks"] = household.RespawnTicks;
				}
				if (household.RespawnDay > 0)
				{
					data["RespawnDay"] = household.RespawnDay;
				}
				if (household.AllowCompactClear)
				{
					data["CompactClear"] = true;
				}
				if (household.WorkTarget is Vector2 target)
				{
					data["WorkX"] = target.X;
					data["WorkY"] = target.Y;
				}

				if (household.MarchPosition is Vector2 marchPos)
				{
					data["MarchX"] = marchPos.X;
					data["MarchY"] = marchPos.Y;
				}

				residents.Add(data);
			}

			savedVillages.Add(new TagCompound
			{
				["Id"] = village.Id,
				["Biome"] = (int)village.Biome,
				["Underground"] = village.Underground,
				["IsTown"] = village.IsTown,
				["TownFortStage"] = village.TownFortStage,
				["IsRuined"] = village.IsRuined,
				["Households"] = residents,
				["HostilePlayers"] = new List<string>(village.HostilePlayers),
				["HostileVillages"] = new List<int>(village.HostileVillages),
			});
		}

		tag["Villages"] = savedVillages;

		var savedWild = new List<TagCompound>(wildMigrants.Count);
		foreach (WildMigrant migrant in wildMigrants)
		{
			savedWild.Add(new TagCompound
			{
				["X"] = migrant.TilePosition.X,
				["Y"] = migrant.TilePosition.Y,
				["Biome"] = (int)migrant.Biome,
				["Seed"] = (int)migrant.VisualSeed,
				["Pioneer"] = migrant.IsPioneer,
				["Dir"] = migrant.Direction,
				["LastRollDay"] = migrant.LastRollDay,
			});
		}

		tag["WildMigrants"] = savedWild;

		SyncExternalProtectedStructures();
		var savedProtected = new List<TagCompound>(protectedStructures.Count);
		foreach (Rectangle rect in protectedStructures)
		{
			savedProtected.Add(new TagCompound
			{
				["X"] = rect.X,
				["Y"] = rect.Y,
				["W"] = rect.Width,
				["H"] = rect.Height,
			});
		}

		tag["ProtectedStructures"] = savedProtected;

		var savedOwnStructures = new List<TagCompound>(ownVillageStructures.Count);
		foreach (Rectangle rect in ownVillageStructures)
		{
			savedOwnStructures.Add(new TagCompound
			{
				["X"] = rect.X,
				["Y"] = rect.Y,
				["W"] = rect.Width,
				["H"] = rect.Height,
			});
		}

		tag["OwnVillageStructures"] = savedOwnStructures;
	}

	public override void LoadWorldData(TagCompound tag)
	{
		Reset();
		string savedWorldUid = tag.ContainsKey("WorldUid") ? tag.GetString("WorldUid") : string.Empty;
		worldUid = !string.IsNullOrWhiteSpace(savedWorldUid)
			? savedWorldUid
			: $"legacy-{Main.worldID}-{Main.ActiveWorldFileData?.UniqueId}";
		surveyedForest = tag.GetBool("SurveyedDuringGeneration");
		surveyedCave = tag.GetBool("SurveyedCave");
		surveyedWorldBiomes = tag.ContainsKey("SurveyedWorldBiomes")
			? tag.GetBool("SurveyedWorldBiomes")
			: (surveyedForest || tag.ContainsKey("Villages"));
		seededWildBiomes = tag.GetBool("SeededWildBiomes");
		gameDay = Math.Max(0, tag.GetInt("GameDay"));
		revengeDayScheduled = tag.ContainsKey("RevengeDayScheduled") ? tag.GetInt("RevengeDayScheduled") : -1;
		revengeDayActive = tag.GetBool("RevengeDayActive");
		revengeStartDay = tag.ContainsKey("RevengeStartDay") ? tag.GetInt("RevengeStartDay") : -1;
		if (tag.ContainsKey("PendingGrowth"))
		{
			foreach (int pendingId in tag.GetIntArray("PendingGrowth"))
			{
				if (pendingId > 0 && !pendingGrowthVillageIds.Contains(pendingId))
				{
					pendingGrowthVillageIds.Enqueue(pendingId);
				}
			}
		}

		if (tag.ContainsKey("OwnVillageStructures"))
		{
			foreach (TagCompound s in tag.GetList<TagCompound>("OwnVillageStructures"))
			{
				int w = s.GetInt("W");
				int h = s.GetInt("H");
				if (w > 0 && h > 0)
				{
					ownVillageStructures.Add(new Rectangle(s.GetInt("X"), s.GetInt("Y"), w, h));
				}
			}
		}

		if (!tag.ContainsKey("Villages"))
		{
			LoadVillage(ForestVillageId, VillageBiome.Forest, [tag], null, null, false, 0, false);
			return;
		}

		int maxLoadedId = 2;
		foreach (TagCompound data in tag.GetList<TagCompound>("Villages"))
		{
			bool underground = data.GetBool("Underground");
			int rawBiome = data.ContainsKey("Biome") ? data.GetInt("Biome") : (underground ? (int)VillageBiome.Cave : (int)VillageBiome.Forest);
			VillageBiome biome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : (underground ? VillageBiome.Cave : VillageBiome.Forest);
			int villageId = data.ContainsKey("Id") && data.GetInt("Id") > 0
				? data.GetInt("Id")
				: (underground ? CaveVillageId : ForestVillageId);
			maxLoadedId = Math.Max(maxLoadedId, villageId);
			IList<string>? hostilePlayers = data.ContainsKey("HostilePlayers")
				? data.GetList<string>("HostilePlayers")
				: null;
			IList<int>? hostileVillages = data.ContainsKey("HostileVillages")
				? data.GetList<int>("HostileVillages")
				: null;
			bool isTown = data.GetBool("IsTown");
			int fortStage = Math.Clamp(data.GetInt("TownFortStage"), 0, VillageFortification.MaxFortStage);
			bool isRuined = data.GetBool("IsRuined");
			LoadVillage(villageId, biome, data.GetList<TagCompound>("Households"),
				hostilePlayers, hostileVillages, isTown, fortStage, isRuined);
		}

		int savedNextId = tag.ContainsKey("NextVillageId") ? tag.GetInt("NextVillageId") : 3;
		nextVillageId = Math.Max(savedNextId, maxLoadedId + 1);

		if (tag.ContainsKey("WildMigrants"))
		{
			foreach (TagCompound m in tag.GetList<TagCompound>("WildMigrants"))
			{
				Point pos = new(m.GetInt("X"), m.GetInt("Y"));
				if (!WorldGen.InWorld(pos.X, pos.Y, 16))
				{
					continue;
				}

				int rawBiome = m.GetInt("Biome");
				VillageBiome biome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : VillageBiome.Forest;
				int lastRollDay = m.ContainsKey("LastRollDay") ? m.GetInt("LastRollDay") : -1;
				wildMigrants.Add(new WildMigrant(pos, biome, (byte)m.GetInt("Seed"), isPioneer: false, m.GetInt("Dir") < 0 ? -1 : 1, lastRollDay));
			}
		}

		if (tag.ContainsKey("ProtectedStructures"))
		{
			foreach (TagCompound s in tag.GetList<TagCompound>("ProtectedStructures"))
			{
				int w = s.GetInt("W");
				int h = s.GetInt("H");
				if (w <= 0 || h <= 0)
				{
					continue;
				}

				Rectangle rect = new(s.GetInt("X"), s.GetInt("Y"), w, h);
				AddProtectedStructureRecord(rect);
				if (GenVars.structures is not null)
				{
					bool prevAdding = addingOwnVillageStructure;
					addingOwnVillageStructure = true;
					try
					{
						GenVars.structures.AddProtectedStructure(rect, padding: 0);
					}
					finally
					{
						addingOwnVillageStructure = prevAdding;
					}
				}
			}
		}
	}

	private void LoadVillage(int id, VillageBiome biome, IList<TagCompound> residents,
		IList<string>? hostilePlayers, IList<int>? hostileVillages, bool isTown, int fortStage, bool isRuined)
	{
		Village village = new(id, biome)
		{
			IsTown = isTown,
			TownFortStage = fortStage,
			IsRuined = isRuined,
		};
		if (hostilePlayers is not null)
		{
			foreach (string playerName in hostilePlayers)
			{
				if (!string.IsNullOrWhiteSpace(playerName))
				{
					village.HostilePlayers.Add(playerName);
				}
			}
		}

		if (hostileVillages is not null)
		{
			foreach (int enemyVillageId in hostileVillages)
			{
				if (enemyVillageId > 0 && enemyVillageId != id)
				{
					village.HostileVillages.Add(enemyVillageId);
				}
			}
		}

		bool underground = village.Underground;
		var usedIds = new HashSet<int>();
		foreach (TagCompound data in residents)
		{
			if (!data.ContainsKey("HouseX") || !data.ContainsKey("HouseY"))
			{
				continue;
			}

			Point origin = new(data.GetInt("HouseX"), data.GetInt("HouseY"));
			if (!WorldGen.InWorld(origin.X, origin.Y, 20) || (!isRuined && !CanReserve(origin, checkStructures: false)))
			{
				continue;
			}

			var stage = (HouseStage)Math.Clamp(data.GetInt("Stage"), (int)HouseStage.Frame, (int)HouseStage.Complete);
			bool revoked = data.GetBool("Revoked") || isRuined;
			bool occupied = !revoked && stage == HouseStage.Complete
				&& (!data.ContainsKey("Occupied") || data.GetBool("Occupied"));
			int storedRole = data.GetInt("Role");
			ResidentRole role = Enum.IsDefined((ResidentRole)storedRole) ? (ResidentRole)storedRole : ResidentRole.Ordinary;
			if ((!occupied && !revoked) || (!underground && role == ResidentRole.Miner))
			{
				role = ResidentRole.Ordinary;
			}

			int householdId = data.ContainsKey("Id") ? data.GetInt("Id") : 0;
			if (householdId <= 0 || !usedIds.Add(householdId))
			{
				householdId = NextHouseholdId(village);
				usedIds.Add(householdId);
			}

			VillageBiome primaryBiome = data.ContainsKey("PrimaryBiome") && Enum.IsDefined((VillageBiome)data.GetInt("PrimaryBiome"))
				? (VillageBiome)data.GetInt("PrimaryBiome")
				: biome;
			VillageBiome accentBiome = data.ContainsKey("AccentBiome") && Enum.IsDefined((VillageBiome)data.GetInt("AccentBiome"))
				? (VillageBiome)data.GetInt("AccentBiome")
				: primaryBiome;
			VillageBiome residentStyle = data.ContainsKey("ResidentStyle") && Enum.IsDefined((VillageBiome)data.GetInt("ResidentStyle"))
				? (VillageBiome)data.GetInt("ResidentStyle")
				: accentBiome;
			byte visualSeed = data.ContainsKey("VisualSeed") ? (byte)data.GetInt("VisualSeed") : (byte)((id * 31 + householdId * 17) & 0xFF);

			float workX = data.GetFloat("WorkX");
			float workY = data.GetFloat("WorkY");
			float marchX = data.GetFloat("MarchX");
			float marchY = data.GetFloat("MarchY");
			double delay = data.GetDouble("TimeRemaining");
			bool needsConnectorCheck = stage == HouseStage.Complete && !revoked;
			Household household = new(householdId, origin, primaryBiome, accentBiome, visualSeed)
			{
				ResidentStyle = residentStyle,
				Stage = stage,
				Occupied = occupied,
				Revoked = revoked,
				ConnectorBuilt = data.ContainsKey("ConnectorBuilt") ? data.GetBool("ConnectorBuilt") : (stage == HouseStage.Complete && !needsConnectorCheck),
				AllowCompactClear = data.GetBool("CompactClear"),
				TimeRemaining = double.IsFinite(delay) ? Math.Max(0, delay) : 0,
				RespawnTicks = Math.Max(0, data.GetInt("RespawnTicks")),
				RespawnDay = data.ContainsKey("RespawnDay") ? data.GetInt("RespawnDay") : -1,
				Role = role,
				LastWorkDay = data.ContainsKey("LastWorkDay") ? data.GetInt("LastWorkDay") : -1,
				WorkData = data.GetCompound("Work"),
				WorkTarget = data.ContainsKey("WorkX") && data.ContainsKey("WorkY") && float.IsFinite(workX) && float.IsFinite(workY)
					? new Vector2(workX, workY) : null,
				MarchPosition = data.ContainsKey("MarchX") && data.ContainsKey("MarchY") && float.IsFinite(marchX) && float.IsFinite(marchY)
					? new Vector2(marchX, marchY) : null,
			};
			AddHousehold(village, household);
		}

		if (village.Households.Count != 0)
		{
			if (village.Occupied >= 10)
			{
				village.IsTown = true;
			}

			RegisterVillage(village);
			if (biome == VillageBiome.Cave)
			{
				surveyedCave = true;
			}
			else if (biome == VillageBiome.Forest)
			{
				surveyedForest = true;
			}
		}
	}

	private void MigrateVillageBanners()
	{
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (Household household in village.Households)
			{
				if (household.Revoked || household.Stage != HouseStage.Complete || ForestHouse.HasBanner(household.Origin))
				{
					continue;
				}

				List<int>? temporarilyEvicted = TemporarilyEvictVanillaTownNpcs(household.Origin);
				bool migrated = ForestHouse.IsHabitable(household.Origin, requireBanner: false)
					&& ForestHouse.TryPlaceBanner(household.Origin, household.PrimaryBiome);
				if (migrated)
				{
					Mod.Logger.Info(
						$"Migrated village {village.Id}, household {household.Id} with clan banner at ({household.Origin.X}, {household.Origin.Y}).");
				}
				else if (temporarilyEvicted is not null)
				{
					foreach (int npcIndex in temporarilyEvicted)
					{
						Main.npc[npcIndex].homeless = false;
					}
				}
			}
		}
	}

	private static List<int>? TemporarilyEvictVanillaTownNpcs(Point origin)
	{
		Rectangle bounds = new(origin.X, origin.Y, ForestHouse.Width, ForestHouse.Height);
		List<int>? evicted = null;
		for (int i = 0; i < Main.maxNPCs; i++)
		{
			NPC npc = Main.npc[i];
			if (npc is { active: true, townNPC: true, homeless: false }
				&& bounds.Contains(npc.homeTileX, npc.homeTileY))
			{
				evicted ??= [];
				evicted.Add(i);
				npc.homeless = true;
			}
		}

		return evicted;
	}

	private void Reset()
	{
		villages.Clear();
		villageById.Clear();
		wildMigrants.Clear();
		protectedStructures.Clear();
		protectedStructureSet.Clear();
		ownVillageStructures.Clear();
		activePlotsBuffer.Clear();
		pendingGrowthVillageIds.Clear();
		cachedServerMapVillages.Clear();
		cachedServerMapResidents.Clear();
		activeActorsByHousehold.Clear();
		ClearAStarWorkspaces();
		clientHostilePlayers.Clear();
		clientHostileVillages.Clear();
		clientActiveVillages.Clear();
		clientMapVillages.Clear();
		clientMapResidents.Clear();
		clientWorldUid = string.Empty;
		clientRevengeDayActive = false;
		clientRevengeDayScheduled = -1;
		clientGameDay = 0;
		clientPendingHornUntilTick = 0;
		worldUid = Guid.NewGuid().ToString("N");
		nextVillageId = 3;
		surveyedForest = false;
		surveyedCave = false;
		surveyedWorldBiomes = false;
		seededWildBiomes = false;
		gameDay = 0;
		marchPathfindsThisTick = 0;
		combatPathfindsThisTick = 0;
		combatPathfindBudgetTick = ulong.MaxValue;
		lastExternalStructuresRef = null;
		lastExternalStructureCount = 0;
		lastProtectedListCount = 0;
		activePlotsDirty = true;
		activePlotsVillageCount = 0;
		activePlotsTotalHouseholds = 0;
		lastMapSnapshotTick = ulong.MaxValue;
		lastMapSnapshotVillageCount = 0;
		lastMapSnapshotHouseholdCount = 0;
		activeActorsBuildTick = ulong.MaxValue;
		HasAnyActiveResidentNpc = false;
		revengeDayScheduled = -1;
		revengeDayActive = false;
		revengeStartDay = -1;
		wasDay = false;
		CheckingVillageHouse = false;
		DemolishingRuin = false;
		addingOwnVillageStructure = false;
		activeTilePlayer = -1;
	}

	internal static string GetVillageDisplayName(int villageId, VillageBiome biome)
	{
		string biomeName = Language.GetTextValue($"Mods.NaturalVillages.Biomes.{biome}");
		return $"{biomeName} #{villageId}";
	}

	internal static bool HasVillageBannerInCheckedRoom()
	{
		int bannerType = ModContent.TileType<VillageBanner>();
		return bannerType >= TileID.Count
			&& WorldGen.houseTile is not null
			&& bannerType < WorldGen.houseTile.Length
			&& WorldGen.houseTile[bannerType];
	}

	internal static bool CanCurrentActorBreakBanner(int tileX, int tileY, bool notify)
	{
		if (DemolishingRuin)
		{
			return true;
		}

		Player? actor = ResolveBannerActor(tileX, tileY);
		if (actor is null)
		{
			return false;
		}

		if (VillagePlayer.CanHostileVillagers(actor))
		{
			return true;
		}

		bool hasModPlayer = actor.TryGetModPlayer(out VillagePlayer? villagePlayer) && villagePlayer is not null;
		if (notify && (!hasModPlayer || villagePlayer!.BannerHintCooldown <= 0))
		{
			if (hasModPlayer)
			{
				villagePlayer!.BannerHintCooldown = BannerHintDelay;
			}

			if (Main.netMode == NetmodeID.Server)
			{
				if (actor.whoAmI >= 0 && actor.whoAmI < Netplay.Clients.Length && Netplay.Clients[actor.whoAmI].IsActive)
				{
					ChatHelper.SendChatMessageToClient(
						NetworkText.FromKey("Mods.NaturalVillages.Messages.BannerProtected"),
						new Color(255, 220, 110), actor.whoAmI);
				}
			}
			else if (actor.whoAmI == Main.myPlayer)
			{
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.BannerProtected"), 255, 220, 110);
			}
		}

		return false;
	}

	internal static void OnBannerDestroyed(int tileX, int tileY)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || DemolishingRuin)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		if (!system.TryFindHouseholdForBanner(tileX, tileY, out Village? village, out Household? household)
			|| village is null || household is null)
		{
			return;
		}

		if (!household.Revoked)
		{
			system.RevokeHousehold(village, household, $"banner destroyed at ({tileX}, {tileY})");
		}

		Player? actor = ResolveBannerActor(tileX, tileY);
		if (actor is not null)
		{
			system.MarkVillageHostile(village, actor);
		}
	}

	private void RevokeHousehold(Village village, Household household, string reason)
	{
		if (household.Revoked)
		{
			return;
		}

		household.Revoked = true;
		if (household.Occupied)
		{
			household.Occupied = false;
			village.Occupied = Math.Max(0, village.Occupied - 1);
		}

		household.WorkTarget = null;
		household.WorkData.Remove("PendingHuntDay");
		household.WorkData.Remove("PendingHuntBiome");
		ClearMarchRoute(household);
		household.MarchPosition = null;
		household.RespawnTicks = 0;
		ForestHouse.PruneOrSeedHouseholdOwnership(household.Origin, new HouseBlueprint(household.PrimaryBiome, household.AccentBiome), seedMissing: false);
		Mod.Logger.Info($"Village {village.Id}, household {household.Id} revoked ({reason}).");
		RefillVacantRoles(village);
		CheckVillageRuin(village);
	}

	private void CheckVillageRuin(Village village)
	{
		if (village.IsRuined)
		{
			return;
		}

		foreach (Household household in village.Households)
		{
			if (!household.Revoked)
			{
				return;
			}
		}

		// Village has lost every active household and becomes an abandoned ruin!
		village.IsRuined = true;
		activePlotsDirty = true;
		foreach (Household household in village.Households)
		{
			ForestHouse.PruneOrSeedHouseholdOwnership(household.Origin, new HouseBlueprint(household.PrimaryBiome, household.AccentBiome), seedMissing: false);
		}

		village.HostileVillages.Clear();
		foreach (Village other in villages)
		{
			other.HostileVillages.Remove(village.Id);
		}

		Mod.Logger.Info($"Village {village.Id} ({village.Biome}) fell into ruin and its alert territory was lifted.");
		BroadcastMessage("Mods.NaturalVillages.Messages.VillageRuined", new Color(196, 174, 154),
			GetVillageDisplayName(village.Id, village.Biome));
		SendHostilitySync();
		UpdateRevengeDayCompletion();
	}

	internal static void MarkVillageHostileById(int villageId, Player? player)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || villageId <= 0 || player is null)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		if (village is not null)
		{
			system.MarkVillageHostile(village, player);
		}
	}

	internal static bool IsHostileToPlayer(int villageId, Player? player)
	{
		if (villageId <= 0 || player is null || !player.active || string.IsNullOrWhiteSpace(player.name))
		{
			return false;
		}

		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientHostilePlayers.TryGetValue(villageId, out HashSet<string>? hostile)
				&& hostile.Contains(player.name);
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		return village is not null && village.HostilePlayers.Contains(player.name);
	}

	internal static bool AreVillagesHostile(int villageAId, int villageBId)
	{
		if (villageAId <= 0 || villageBId <= 0 || villageAId == villageBId)
		{
			return false;
		}

		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientHostileVillages.TryGetValue(villageAId, out HashSet<int>? set) && set.Contains(villageBId);
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? villageA = system.FindVillage(villageAId);
		return villageA is not null && !villageA.IsRuined && villageA.HostileVillages.Contains(villageBId);
	}

	internal static void MarkVillagesMutuallyHostile(int villageAId, int villageBId)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || villageAId <= 0 || villageBId <= 0 || villageAId == villageBId)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? a = system.FindVillage(villageAId);
		Village? b = system.FindVillage(villageBId);
		if (a is null || b is null || a.IsRuined || b.IsRuined)
		{
			return;
		}

		bool addedA = a.HostileVillages.Add(b.Id);
		bool addedB = b.HostileVillages.Add(a.Id);
		if (addedA || addedB)
		{
			string nameA = GetVillageDisplayName(a.Id, a.Biome);
			string nameB = GetVillageDisplayName(b.Id, b.Biome);
			system.Mod.Logger.Info($"Villages {a.Id} ({a.Biome}) and {b.Id} ({b.Biome}) are now mutually hostile.");
			system.BroadcastMessage("Mods.NaturalVillages.Messages.VillagesAtWar", new Color(255, 90, 75), nameA, nameB);
			system.SendHostilitySync();
		}
	}

	internal static bool DeclareVillageWar(int villageAId, int villageBId, Player? messenger) =>
		DeclareVillageWar(villageAId, villageBId, Main.worldID, GetCurrentWorldUid(), messenger);

	internal static bool DeclareVillageWar(int villageAId, int villageBId, int recordedWorldId, string? recordedWorldUid, Player? messenger)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || villageAId <= 0 || villageBId <= 0 || villageAId == villageBId)
		{
			return false;
		}

		if (recordedWorldId <= 0 || recordedWorldId != Main.worldID
			|| string.IsNullOrWhiteSpace(recordedWorldUid) || recordedWorldUid != GetCurrentWorldUid())
		{
			return false;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? a = system.FindVillage(villageAId);
		Village? b = system.FindVillage(villageBId);
		if (a is null || b is null || a.IsRuined || b.IsRuined)
		{
			return false;
		}

		if (a.HostileVillages.Contains(b.Id) && b.HostileVillages.Contains(a.Id))
		{
			return false;
		}

		MarkVillagesMutuallyHostile(villageAId, villageBId);
		return true;
	}

	internal static bool ScheduleRevengeDay(Player? caller)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return false;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		int targetDay = system.gameDay + 1;
		if (system.revengeDayScheduled >= targetDay)
		{
			return false;
		}

		system.revengeDayScheduled = targetDay;
		system.Mod.Logger.Info($"Revenge Day scheduled for dawn of day {targetDay} by '{caller?.name ?? "system"}'.");
		system.BroadcastMessage("Mods.NaturalVillages.Messages.RevengeDayScheduled", new Color(255, 110, 80));
		system.SendHostilitySync();
		return true;
	}

	internal static void OnResidentKilled(int villageId, int householdId) =>
		OnResidentKilledInCombat(villageId, householdId, killedByEnemyVillage: false);

	internal static void OnResidentKilledInCombat(int villageId, int householdId, bool killedByEnemyVillage)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || villageId <= 0 || householdId <= 0)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		if (village is null)
		{
			return;
		}

		foreach (Household household in village.Households)
		{
			if (household.Id != householdId)
			{
				continue;
			}

			bool killedInWar = killedByEnemyVillage && system.revengeDayActive && village.HostileVillages.Count > 0;
			household.Actor = null;
			household.WorkTarget = null;
			household.WorkData.Remove("PendingHuntDay");
			household.WorkData.Remove("PendingHuntBiome");
			ClearMarchRoute(household);
			household.MarchPosition = null;
			if (killedInWar && !household.Revoked)
			{
				// In Revenge Day war, fallen households lose their resident permanently so a village can fall into ruin.
				ClearBannerSilently(household.Origin);
				system.RevokeHousehold(village, household, "fallen during Revenge Day");
			}
			else if (!household.Revoked)
			{
				household.RespawnDay = system.gameDay + ResidentRespawnDelayDays;
				household.RespawnTicks = ResidentRespawnDelay;
				system.Mod.Logger.Info(
					$"Village {village.Id}, household {household.Id} resident killed; respawn scheduled for day {household.RespawnDay}.");
			}

			return;
		}
	}

	private static void ClearBannerSilently(Point origin)
	{
		int bannerType = ModContent.TileType<VillageBanner>();
		int x = origin.X + ForestHouse.BannerOffset.X;
		for (int dy = 0; dy < ForestHouse.BannerHeight; dy++)
		{
			int y = origin.Y + ForestHouse.BannerOffset.Y + dy;
			if (WorldGen.InWorld(x, y, 1) && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == bannerType)
			{
				Tile tile = Main.tile[x, y];
				tile.HasTile = false;
			}
		}

		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, x, origin.Y + ForestHouse.BannerOffset.Y, 1, ForestHouse.BannerHeight);
		}
	}

	internal static void RequestHostilitySync()
	{
		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			return;
		}

		ModPacket packet = ModContent.GetInstance<NaturalVillages>().GetPacket();
		packet.Write((byte)PacketType.RequestHostilitySync);
		packet.Send();
	}

	internal static void RequestScheduleRevengeDay(int slot)
	{
		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			return;
		}

		clientPendingHornUntilTick = Main.GameUpdateCount + 45;
		ModPacket packet = ModContent.GetInstance<NaturalVillages>().GetPacket();
		packet.Write((byte)PacketType.RequestScheduleRevengeDay);
		packet.Write(slot);
		packet.Send();
	}

	internal static void RequestDeclareVillageWar(int slot, int villageAId, int villageBId, int recordedWorldId, string recordedWorldUid)
	{
		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			return;
		}

		ModPacket packet = ModContent.GetInstance<NaturalVillages>().GetPacket();
		packet.Write((byte)PacketType.RequestDeclareWar);
		packet.Write(slot);
		packet.Write(villageAId);
		packet.Write(villageBId);
		packet.Write(recordedWorldId);
		packet.Write(recordedWorldUid ?? string.Empty);
		packet.Send();
	}

	internal static void RequestMarkVillageHostile(int npcWhoAmI, int villageId)
	{
		if (Main.netMode != NetmodeID.MultiplayerClient || villageId <= 0)
		{
			return;
		}

		ModPacket packet = ModContent.GetInstance<NaturalVillages>().GetPacket();
		packet.Write((byte)PacketType.ReportPlayerAggression);
		packet.Write(npcWhoAmI);
		packet.Write(villageId);
		packet.Send();
	}

	internal static void HandlePacket(BinaryReader reader, int whoAmI)
	{
		var packetType = (PacketType)reader.ReadByte();
		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		switch (packetType)
		{
			case PacketType.RequestHostilitySync:
				if (Main.netMode == NetmodeID.Server)
				{
					system.SendHostilitySync(whoAmI);
				}
				break;

			case PacketType.SyncHostility:
				if (Main.netMode == NetmodeID.MultiplayerClient)
				{
					ReceiveHostilitySync(reader);
				}
				break;

			case PacketType.RequestScheduleRevengeDay:
				if (Main.netMode == NetmodeID.Server && whoAmI >= 0 && whoAmI < Main.maxPlayers)
				{
					int slot = reader.ReadInt32();
					Player sender = Main.player[whoAmI];
					if (ScheduleRevengeDay(sender))
					{
						system.SendConsumeDiplomacyItem(whoAmI, slot, ModContent.ItemType<RevengeHorn>());
					}
					else
					{
						system.SendHostilitySync(whoAmI);
					}
				}
				break;

			case PacketType.RequestDeclareWar:
				if (Main.netMode == NetmodeID.Server)
				{
					int slot = reader.ReadInt32();
					int villageA = reader.ReadInt32();
					int villageB = reader.ReadInt32();
					int recordedWorldId = reader.ReadInt32();
					string recordedWorldUid = reader.ReadString();
					Player? sender = whoAmI >= 0 && whoAmI < Main.maxPlayers ? Main.player[whoAmI] : null;
					if (DeclareVillageWar(villageA, villageB, recordedWorldId, recordedWorldUid, sender))
					{
						system.SendConsumeDiplomacyItem(whoAmI, slot, ModContent.ItemType<WarDeclaration>());
					}
					else if (whoAmI >= 0 && whoAmI < Netplay.Clients.Length)
					{
						if (Netplay.Clients[whoAmI].IsActive)
						{
							ChatHelper.SendChatMessageToClient(
								NetworkText.FromKey("Mods.NaturalVillages.Messages.WarDeclarationInvalid"),
								new Color(255, 220, 110), whoAmI);
						}

						system.SendHostilitySync(whoAmI);
					}
				}
				break;

			case PacketType.ConsumeDiplomacyItem:
				if (Main.netMode == NetmodeID.MultiplayerClient)
				{
					int slot = reader.ReadInt32();
					int itemType = reader.ReadInt32();
					ApplyClientItemConsumption(Main.LocalPlayer, slot, itemType);
				}
				break;

			case PacketType.ReportPlayerAggression:
				if (Main.netMode == NetmodeID.Server && whoAmI >= 0 && whoAmI < Main.maxPlayers)
				{
					int npcIndex = reader.ReadInt32();
					int reportedVillageId = reader.ReadInt32();
					Player attacker = Main.player[whoAmI];
					if (attacker is { active: true, dead: false })
					{
						VillageResident? hitRes = npcIndex >= 0 && npcIndex < Main.maxNPCs
							&& Main.npc[npcIndex] is { active: true, ModNPC: VillageResident resident }
							? resident
							: null;
						int targetVillageId = hitRes is not null && hitRes.VillageId > 0 ? hitRes.VillageId : reportedVillageId;
						Village? targetVillage = system.FindVillage(targetVillageId);
						if (targetVillage is not null
							&& (VillagePlayer.CanHostileVillagers(attacker) || targetVillage.HostilePlayers.Contains(attacker.name)))
						{
							hitRes?.ClearEnemyVillageAttribution();
							system.MarkVillageHostile(targetVillage, attacker);
						}
					}
				}
				break;

			case PacketType.SyncMapSnapshot:
				if (Main.netMode == NetmodeID.MultiplayerClient)
				{
					ReceiveMapSnapshot(reader);
				}
				break;
		}
	}

	internal static void ApplyClientItemConsumption(Player? player, int slot, int itemType)
	{
		clientPendingHornUntilTick = 0;
		if (player is null || !player.active || itemType <= ItemID.None)
		{
			return;
		}

		int consumedSlot = -1;
		if (slot >= 0 && slot < player.inventory.Length
			&& !player.inventory[slot].IsAir && player.inventory[slot].type == itemType)
		{
			ConsumeOneItem(player.inventory[slot]);
			consumedSlot = slot;
		}
		else
		{
			for (int i = 0; i < player.inventory.Length; i++)
			{
				if (!player.inventory[i].IsAir && player.inventory[i].type == itemType)
				{
					ConsumeOneItem(player.inventory[i]);
					consumedSlot = i;
					break;
				}
			}
		}

		if (consumedSlot >= 0 && Main.netMode == NetmodeID.MultiplayerClient && player.whoAmI == Main.myPlayer)
		{
			NetMessage.SendData(MessageID.SyncEquipment, -1, -1, null, player.whoAmI, consumedSlot);
		}
	}

	private void SendConsumeDiplomacyItem(int toClient, int slot, int itemType)
	{
		if (Main.netMode != NetmodeID.Server
			|| toClient < 0 || toClient >= Netplay.Clients.Length || !Netplay.Clients[toClient].IsActive)
		{
			return;
		}

		ModPacket packet = Mod.GetPacket();
		packet.Write((byte)PacketType.ConsumeDiplomacyItem);
		packet.Write(slot);
		packet.Write(itemType);
		packet.Send(toClient);
	}

	private void SendHostilitySync(int toClient = -1)
	{
		if (Main.netMode != NetmodeID.Server
			|| (toClient >= 0 && (toClient >= Netplay.Clients.Length || !Netplay.Clients[toClient].IsActive)))
		{
			return;
		}

		ModPacket packet = Mod.GetPacket();
		packet.Write((byte)PacketType.SyncHostility);
		packet.Write(GetCurrentWorldUid());
		packet.Write(revengeDayActive);
		packet.Write(revengeDayScheduled);
		packet.Write(gameDay);
		packet.Write(villages.Count);
		foreach (Village village in villages)
		{
			packet.Write(village.Id);
			packet.Write((byte)village.Biome);
			packet.Write(village.IsRuined);
			packet.Write(village.HostilePlayers.Count);
			foreach (string name in village.HostilePlayers)
			{
				packet.Write(name);
			}

			packet.Write(village.HostileVillages.Count);
			foreach (int enemyId in village.HostileVillages)
			{
				packet.Write(enemyId);
			}
		}

		packet.Send(toClient);
		SendMapSnapshot(toClient);
	}

	internal static void GetMapSnapshot(out IReadOnlyList<MapVillagePin> villagePins, out IReadOnlyList<MapResidentPin> residentPins)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			villagePins = clientMapVillages;
			residentPins = clientMapResidents;
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		int householdCount = system.CountTotalHouseholds();
		if (system.lastMapSnapshotTick != Main.GameUpdateCount
			|| system.lastMapSnapshotVillageCount != system.villages.Count
			|| system.lastMapSnapshotHouseholdCount != householdCount)
		{
			system.BuildMapSnapshot(system.cachedServerMapVillages, system.cachedServerMapResidents);
			system.lastMapSnapshotTick = Main.GameUpdateCount;
			system.lastMapSnapshotVillageCount = system.villages.Count;
			system.lastMapSnapshotHouseholdCount = householdCount;
		}

		villagePins = system.cachedServerMapVillages;
		residentPins = system.cachedServerMapResidents;
	}

	private static Vector2? GetCachedIndoorHomePosition(Household household)
	{
		if (household.Stage != HouseStage.Complete)
		{
			return null;
		}

		if (!household.HasCachedIndoorBottom || household.CachedIndoorOrigin != household.Origin)
		{
			household.CachedIndoorOrigin = household.Origin;
			household.CachedIndoorBottom = ForestHouse.FindIndoorHomePosition(household.Origin, VillageResident.HitboxWidth, VillageResident.HitboxHeight);
			household.HasCachedIndoorBottom = true;
		}

		return household.CachedIndoorBottom;
	}

	private void BuildMapSnapshot(List<MapVillagePin> villagePins, List<MapResidentPin> residentPins)
	{
		villagePins.Clear();
		residentPins.Clear();
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			Vector2 villageCenter = new(
				(village.Bounds.Left + village.Bounds.Width / 2f) * 16f,
				(village.Bounds.Top + ForestHouse.Height / 2f) * 16f);
			if (village.Households.Count > 0)
			{
				foreach (Household first in village.Households)
				{
					if (!first.Revoked)
					{
						villageCenter = new Vector2(
							(first.Origin.X + ForestHouse.Width / 2f) * 16f,
							(first.Origin.Y + ForestHouse.Height / 2f) * 16f);
						break;
					}
				}
			}

			villagePins.Add(new MapVillagePin(village.Id, village.Biome, village.Occupied, villageCenter));
			foreach (Household household in village.Households)
			{
				if (household.Revoked || !household.Occupied || household.RespawnTicks > 0)
				{
					continue;
				}

				Vector2 pos;
				if (household.GetResident() is NPC live)
				{
					pos = live.Center;
				}
				else if (household.MarchPosition is Vector2 marchPos)
				{
					pos = marchPos - new Vector2(0f, VillageResident.HitboxHeight / 2f);
				}
				else
				{
					Vector2? indoor = GetCachedIndoorHomePosition(household);
					Point fallbackTile = household.Origin + ForestHouse.Home;
					Vector2 bottom = indoor ?? new Vector2(fallbackTile.X * 16f + 8f, fallbackTile.Y * 16f);
					pos = bottom - new Vector2(0f, VillageResident.HitboxHeight / 2f);
				}

				residentPins.Add(new MapResidentPin(village.Id, household.Id, household.ResidentStyle, household.Role, pos));
			}
		}
	}

	private void SendMapSnapshot(int toClient = -1)
	{
		if (Main.netMode != NetmodeID.Server)
		{
			return;
		}

		if (toClient >= 0)
		{
			if (toClient >= Netplay.Clients.Length || !Netplay.Clients[toClient].IsActive)
			{
				return;
			}
		}
		else
		{
			bool anyActiveClient = false;
			for (int i = 0; i < Netplay.Clients.Length; i++)
			{
				if (Netplay.Clients[i].IsActive)
				{
					anyActiveClient = true;
					break;
				}
			}

			if (!anyActiveClient)
			{
				return;
			}
		}

		GetMapSnapshot(out IReadOnlyList<MapVillagePin> villagePins, out IReadOnlyList<MapResidentPin> residentPins);
		ModPacket packet = Mod.GetPacket();
		packet.Write((byte)PacketType.SyncMapSnapshot);
		packet.Write(villagePins.Count);
		for (int i = 0; i < villagePins.Count; i++)
		{
			MapVillagePin pin = villagePins[i];
			packet.Write(pin.Id);
			packet.Write((byte)pin.Biome);
			packet.Write(pin.Occupied);
			packet.Write(pin.WorldCenter.X);
			packet.Write(pin.WorldCenter.Y);
		}

		packet.Write(residentPins.Count);
		for (int i = 0; i < residentPins.Count; i++)
		{
			MapResidentPin pin = residentPins[i];
			packet.Write(pin.VillageId);
			packet.Write(pin.HouseholdId);
			packet.Write((byte)pin.Biome);
			packet.Write((byte)pin.Role);
			packet.Write(pin.WorldCenter.X);
			packet.Write(pin.WorldCenter.Y);
		}

		packet.Send(toClient);
	}

	private static void ReceiveMapSnapshot(BinaryReader reader)
	{
		clientMapVillages.Clear();
		clientMapResidents.Clear();

		int villageCount = reader.ReadInt32();
		for (int i = 0; i < villageCount; i++)
		{
			int id = reader.ReadInt32();
			int rawBiome = reader.ReadByte();
			VillageBiome biome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : VillageBiome.Forest;
			int occupied = reader.ReadInt32();
			float cx = reader.ReadSingle();
			float cy = reader.ReadSingle();
			clientMapVillages.Add(new MapVillagePin(id, biome, occupied, new Vector2(cx, cy)));
		}

		int residentCount = reader.ReadInt32();
		for (int i = 0; i < residentCount; i++)
		{
			int vid = reader.ReadInt32();
			int hid = reader.ReadInt32();
			int rawBiome = reader.ReadByte();
			VillageBiome biome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : VillageBiome.Forest;
			int rawRole = reader.ReadByte();
			ResidentRole role = Enum.IsDefined((ResidentRole)rawRole) ? (ResidentRole)rawRole : ResidentRole.Ordinary;
			float rx = reader.ReadSingle();
			float ry = reader.ReadSingle();
			clientMapResidents.Add(new MapResidentPin(vid, hid, biome, role, new Vector2(rx, ry)));
		}
	}

	internal static bool TryGetNearestLivingVillageCenter(Vector2 worldPos, int maxDistanceTiles, out Vector2 center)
	{
		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		float bestDistSq = (maxDistanceTiles * 16f) * (maxDistanceTiles * 16f);
		center = default;
		bool found = false;
		foreach (Village village in system.villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (Household household in village.Households)
			{
				if (household.Revoked || !household.Occupied)
				{
					continue;
				}

				Vector2 houseCenter = new(
					(household.Origin.X + ForestHouse.Width / 2f) * 16f,
					(household.Origin.Y + ForestHouse.Height / 2f) * 16f);
				float dSq = Vector2.DistanceSquared(worldPos, houseCenter);
				if (dSq < bestDistSq)
				{
					bestDistSq = dSq;
					center = houseCenter;
					found = true;
				}
			}
		}

		return found;
	}

	internal static void AdoptSpawnedWildResident(WildResident actor)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || !actor.NPC.active)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		foreach (WildMigrant existing in system.wildMigrants)
		{
			if (ReferenceEquals(existing.Actor, actor))
			{
				return;
			}
		}

		Point tile = new((int)(actor.NPC.Center.X / 16f), (int)MathF.Round(actor.NPC.Bottom.Y / 16f));
		VillageBiome localBiome = VillageBiomeCatalog.DetectBiomeAt(tile.X, tile.Y);
		byte seed = (byte)Main.rand.Next(256);
		int dir = actor.NPC.ai[2] < 0 ? -1 : (Main.rand.NextBool() ? 1 : -1);
		actor.SetWildIdentity(localBiome, seed);
		actor.MarkSystemManaged();
		NotifyActiveResident();
		system.wildMigrants.Add(new WildMigrant(tile, localBiome, seed, isPioneer: false, dir, system.gameDay) { Actor = actor });
	}

	internal static void OnWildResidentKilled(WildResident actor)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		for (int i = system.wildMigrants.Count - 1; i >= 0; i--)
		{
			if (ReferenceEquals(system.wildMigrants[i].Actor, actor))
			{
				system.wildMigrants.RemoveAt(i);
			}
		}
	}

	private static void ReceiveHostilitySync(BinaryReader reader)
	{
		clientHostilePlayers.Clear();
		clientHostileVillages.Clear();
		clientActiveVillages.Clear();
		clientPendingHornUntilTick = 0;
		clientWorldUid = reader.ReadString();
		clientRevengeDayActive = reader.ReadBoolean();
		clientRevengeDayScheduled = reader.ReadInt32();
		clientGameDay = reader.ReadInt32();
		int villageCount = reader.ReadInt32();
		for (int i = 0; i < villageCount; i++)
		{
			int villageId = reader.ReadInt32();
			int rawBiome = reader.ReadByte();
			VillageBiome biome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : VillageBiome.Forest;
			bool isRuined = reader.ReadBoolean();
			if (!isRuined)
			{
				clientActiveVillages[villageId] = biome;
			}

			int playerCount = reader.ReadInt32();
			var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (int j = 0; j < playerCount; j++)
			{
				string name = reader.ReadString();
				if (!string.IsNullOrWhiteSpace(name))
				{
					players.Add(name);
				}
			}

			clientHostilePlayers[villageId] = players;

			int enemyCount = reader.ReadInt32();
			var enemies = new HashSet<int>();
			for (int j = 0; j < enemyCount; j++)
			{
				enemies.Add(reader.ReadInt32());
			}

			clientHostileVillages[villageId] = enemies;
		}
	}

	private void MarkVillageHostile(Village village, Player player)
	{
		if (string.IsNullOrWhiteSpace(player.name) || !village.HostilePlayers.Add(player.name))
		{
			return;
		}

		Mod.Logger.Info($"Village {village.Id} ({village.Biome}) is now permanently hostile toward '{player.name}'.");
		if (village.Biome == VillageBiome.Forest)
		{
			BroadcastMessage("Mods.NaturalVillages.Messages.VillageHostileForest", new Color(255, 75, 75), player.name);
		}
		else if (village.Biome == VillageBiome.Cave)
		{
			BroadcastMessage("Mods.NaturalVillages.Messages.VillageHostileCave", new Color(255, 75, 75), player.name);
		}
		else
		{
			BroadcastMessage("Mods.NaturalVillages.Messages.VillageHostileGeneric", new Color(255, 75, 75),
				player.name, GetVillageDisplayName(village.Id, village.Biome));
		}

		SendHostilitySync();
	}

	private void BroadcastMessage(string key, Color color, params object[] args)
	{
		if (Main.netMode == NetmodeID.Server)
		{
			ChatHelper.BroadcastChatMessage(NetworkText.FromKey(key, args), color);
		}
		else
		{
			Main.NewText(Language.GetTextValue(key, args), color.R, color.G, color.B);
		}
	}

	private bool HasAnyHostileVillagePair()
	{
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (int enemyId in village.HostileVillages)
			{
				Village? enemy = FindVillage(enemyId);
				if (enemy is not null && !enemy.IsRuined)
				{
					return true;
				}
			}
		}

		return false;
	}

	private bool HasAnyVillageHostileToPlayer()
	{
		foreach (Village village in villages)
		{
			if (!village.IsRuined && village.HostilePlayers.Count > 0)
			{
				return true;
			}
		}

		return false;
	}

	internal static bool HasAnyHostilePlayersForVillage(int villageId)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientHostilePlayers.TryGetValue(villageId, out HashSet<string>? set) && set.Count > 0;
		}

		VillageSystem? system = ModContent.GetInstance<VillageSystem>();
		if (system?.FindVillage(villageId) is not Village village || village.IsRuined)
		{
			return false;
		}

		return village.HostilePlayers.Count > 0;
	}

	internal static bool HasAnyHostileVillagesForVillage(int villageId)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return clientHostileVillages.TryGetValue(villageId, out HashSet<int>? set) && set.Count > 0;
		}

		VillageSystem? system = ModContent.GetInstance<VillageSystem>();
		if (system?.FindVillage(villageId) is not Village village || village.IsRuined)
		{
			return false;
		}

		return village.HostileVillages.Count > 0;
	}

	private void RegisterVillage(Village village)
	{
		village.ListIndex = villages.Count;
		villages.Add(village);
		villageById[village.Id] = village;
		activePlotsDirty = true;
	}

	private Village? FindVillage(int villageId)
	{
		if (villages.Count != villageById.Count
			|| (villages.Count > 0 && villages[^1].ListIndex != villages.Count - 1))
		{
			RebuildVillageIndex();
		}

		if (villageById.TryGetValue(villageId, out Village? cached))
		{
			int idx = cached.ListIndex;
			if ((uint)idx < (uint)villages.Count && ReferenceEquals(villages[idx], cached))
			{
				return cached;
			}

			RebuildVillageIndex();
			return villageById.TryGetValue(villageId, out Village? refreshed) ? refreshed : null;
		}

		return null;
	}

	private void RebuildVillageIndex()
	{
		villageById.Clear();
		for (int i = 0; i < villages.Count; i++)
		{
			Village village = villages[i];
			village.ListIndex = i;
			villageById[village.Id] = village;
		}
	}

	private int CountTotalHouseholds()
	{
		int total = 0;
		for (int i = 0; i < villages.Count; i++)
		{
			total += villages[i].Households.Count;
		}

		return total;
	}

	private bool TryFindHouseholdForBanner(int tileX, int tileY, out Village? matchedVillage, out Household? matchedHousehold)
	{
		for (int tier = 0; tier < 4; tier++)
		{
			bool requireActiveVillage = tier < 3;
			bool requireActiveHouse = tier < 2;
			bool exactBanner = tier is 0 or 2;
			for (int v = villages.Count - 1; v >= 0; v--)
			{
				Village village = villages[v];
				if (requireActiveVillage && village.IsRuined)
				{
					continue;
				}

				for (int h = village.Households.Count - 1; h >= 0; h--)
				{
					Household household = village.Households[h];
					if (requireActiveHouse && household.Revoked)
					{
						continue;
					}

					bool matched = exactBanner
						? household.Origin.X + ForestHouse.BannerOffset.X == tileX
							&& household.Origin.Y + ForestHouse.BannerOffset.Y == tileY
						: new Rectangle(household.Origin.X, household.Origin.Y, ForestHouse.Width, ForestHouse.Height)
							.Contains(tileX, tileY);
					if (matched)
					{
						matchedVillage = village;
						matchedHousehold = household;
						return true;
					}
				}
			}
		}

		matchedVillage = null;
		matchedHousehold = null;
		return false;
	}

	private static Player? ResolveBannerActor(int tileX, int tileY)
	{
		if (Main.netMode != NetmodeID.Server)
		{
			Player local = Main.LocalPlayer;
			return local is { active: true, dead: false } ? local : null;
		}

		if (activeTilePlayer >= 0 && activeTilePlayer < Main.maxPlayers)
		{
			Player sender = Main.player[activeTilePlayer];
			if (sender is { active: true, dead: false })
			{
				return sender;
			}
		}

		Vector2 tileCenter = new(tileX * 16f + 8f, tileY * 16f + 8f);
		const float maxRangeSquared = (24f * 16f) * (24f * 16f);
		Player? closest = null;
		float bestDistance = maxRangeSquared;
		foreach (Player player in Main.ActivePlayers)
		{
			if (player.dead)
			{
				continue;
			}

			float distance = Vector2.DistanceSquared(player.Center, tileCenter);
			if (distance <= bestDistance)
			{
				bestDistance = distance;
				closest = player;
			}
		}

		return closest;
	}

	private bool HasVillageForBiome(VillageBiome biome)
	{
		foreach (Village village in villages)
		{
			if (village.Biome == biome)
			{
				return true;
			}
		}

		return false;
	}

	private Village? FindLivingVillageForBiome(VillageBiome biome, Point tile)
	{
		Village? best = null;
		int bestDistSq = int.MaxValue;
		foreach (Village village in villages)
		{
			if (village.IsRuined || village.Biome != biome || village.Households.Count == 0)
			{
				continue;
			}

			Point center = village.Bounds.Center;
			int dx = center.X - tile.X;
			int dy = center.Y - tile.Y;
			int distSq = dx * dx + dy * dy;
			if (distSq < bestDistSq)
			{
				bestDistSq = distSq;
				best = village;
			}
		}

		return best;
	}

	private void SurveyWorldBiomes(StructureMap? structures)
	{
		surveyedWorldBiomes = true;
		surveyedForest = true;
		surveyedCave = true;
		seededWildBiomes = true;

		var rng = WorldGen.gen ? WorldGen.genRand : Main.rand;

		// Pass 1: create exactly one village per present surface biome (100% chance, Forest processed first).
		if (!HasVillageForBiome(VillageBiome.Forest))
		{
			Point? forestSite = ForestHouse.FindSiteForBiome(VillageBiome.Forest, CanReserve, structures);
			if (forestSite is Point)
			{
				int forestId = FindVillage(ForestVillageId) is null ? ForestVillageId : nextVillageId++;
				FoundVillage(forestId, VillageBiome.Forest, forestSite, structures);
			}
		}

		foreach (VillageBiome biome in VillageBiomeCatalog.AllBiomes)
		{
			if (biome == VillageBiome.Forest || VillageBiomeCatalog.IsUndergroundLayer(biome) || HasVillageForBiome(biome))
			{
				continue;
			}

			Point? site = ForestHouse.FindSiteForBiome(biome, CanReserve, structures);
			if (site is not Point)
			{
				continue;
			}

			int id = nextVillageId++;
			FoundVillage(id, biome, site, structures);
		}

		// Pass 2: 30% chance per underground/underworld biome to create at most one village for that biome.
		foreach (VillageBiome biome in VillageBiomeCatalog.AllBiomes)
		{
			if (!VillageBiomeCatalog.IsUndergroundLayer(biome) || HasVillageForBiome(biome))
			{
				continue;
			}

			if (rng.Next(100) >= UndergroundWorldGenChancePercent)
			{
				continue;
			}

			Point? site = ForestHouse.FindSiteForBiome(biome, CanReserve, structures);
			if (site is not Point)
			{
				continue;
			}

			int id = biome == VillageBiome.Cave && FindVillage(CaveVillageId) is null ? CaveVillageId : nextVillageId++;
			FoundVillage(id, biome, site, structures);
		}
	}

	private void SeedInitialWildResidents(StructureMap? structures)
	{
		seededWildBiomes = true;
	}

	private static bool TryResolveWildStandTile(int x, int startY, out Point standTile, out Vector2 standBottom)
	{
		int minY = Math.Max(10, startY - 3);
		int maxY = Math.Min(Main.maxTilesY - 10, startY + ForestHouse.OceanStiltDepth + 2);
		for (int y = Math.Clamp(startY, minY, maxY); y <= maxY; y++)
		{
			if (ResidentPhysics.TryStandOn(x, y, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
				allowPlatforms: true, out standBottom))
			{
				standTile = new Point(x, y);
				return true;
			}
		}

		for (int y = Math.Clamp(startY - 1, minY, maxY); y >= minY; y--)
		{
			if (ResidentPhysics.TryStandOn(x, y, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
				allowPlatforms: true, out standBottom))
			{
				standTile = new Point(x, y);
				return true;
			}
		}

		standTile = default;
		standBottom = default;
		return false;
	}

	private void UpdateWildMigrants()
	{
		for (int i = wildMigrants.Count - 1; i >= 0; i--)
		{
			WildMigrant migrant = wildMigrants[i];
			NPC? npc = migrant.GetNpc();
			Vector2 currentBottom;
			if (npc is not null)
			{
				int tx = (int)(npc.Center.X / 16f);
				int ty = (int)MathF.Round(npc.Bottom.Y / 16f);
				if (TryResolveWildStandTile(tx, ty, out Point grounded, out Vector2 resolved))
				{
					migrant.TilePosition = grounded;
					currentBottom = resolved;
				}
				else
				{
					migrant.TilePosition = new Point(tx, ty);
					currentBottom = npc.Bottom;
				}
			}
			else
			{
				if (TryResolveWildStandTile(migrant.TilePosition.X, migrant.TilePosition.Y, out Point grounded, out Vector2 resolved))
				{
					migrant.TilePosition = grounded;
					currentBottom = resolved;
				}
				else
				{
					currentBottom = new Vector2(migrant.TilePosition.X * 16f + 8f, migrant.TilePosition.Y * 16f);
				}

				AdvanceOfflineWildMigrant(migrant, ref currentBottom);
			}

			migrant.IsPioneer = false;
			Village? targetHost = FindLivingVillageForBiome(migrant.Biome, migrant.TilePosition);
			if (targetHost is not null && FindVillageDoorstep(targetHost, currentBottom) is Vector2 doorBottom)
			{
				List<Vector2>? route = PlanWalkableRoute(currentBottom, doorBottom,
					allowDoorsAndHouseBypass: false, maxExpanded: 2500, out bool reachedVillage);
				if (reachedVillage)
				{
					if (targetHost.Territory.Contains(migrant.TilePosition) && (route is null || route.Count <= 8))
					{
						if (TryEnrollWildMigrant(targetHost, migrant))
						{
							DeactivateWildNpc(migrant, npc);
							wildMigrants.RemoveAt(i);
							continue;
						}
					}
					else if (route is { Count: > 0 })
					{
						migrant.RouteWaypoints = route;
						migrant.RouteIndex = 0;
					}
				}
				else
				{
					migrant.RouteWaypoints = null;
					migrant.RouteIndex = 0;
				}
			}
			else
			{
				migrant.RouteWaypoints = null;
				migrant.RouteIndex = 0;
			}

			SyncWildMigrantNpc(migrant, npc);
		}
	}

	private static void AdvanceOfflineWildMigrant(WildMigrant migrant, ref Vector2 currentBottom)
	{
		if (migrant.RouteWaypoints is { Count: > 0 } && migrant.RouteIndex < migrant.RouteWaypoints.Count)
		{
			for (int step = 0; step < 3 && migrant.RouteIndex < migrant.RouteWaypoints.Count; step++)
			{
				Vector2 wp = migrant.RouteWaypoints[migrant.RouteIndex];
				if (!HasResidentClearance(wp))
				{
					migrant.RouteWaypoints = null;
					migrant.RouteIndex = 0;
					break;
				}

				if (MathF.Abs(wp.X - currentBottom.X) > 1f)
				{
					migrant.Direction = wp.X < currentBottom.X ? -1 : 1;
				}

				currentBottom = wp;
				migrant.TilePosition = new Point((int)(wp.X / 16f), (int)MathF.Round(wp.Y / 16f));
				migrant.RouteIndex++;
			}

			return;
		}

		for (int step = 0; step < 3; step++)
		{
			int nextX = migrant.TilePosition.X + migrant.Direction;
			if (nextX <= 52 || nextX >= Main.maxTilesX - 52)
			{
				migrant.Direction = -migrant.Direction;
				break;
			}

			if (VillageResident.TryStepMarchFooting(nextX, migrant.TilePosition.Y, currentBottom.Y, migrant.Direction, out Vector2 nextBottom))
			{
				currentBottom = nextBottom;
				migrant.TilePosition = new Point(nextX, (int)MathF.Round(nextBottom.Y / 16f));
			}
			else
			{
				migrant.Direction = -migrant.Direction;
				break;
			}
		}
	}

	private Village? FindNearestLivingVillageForMigrant(Point tile)
	{
		Village? best = null;
		int bestDistSq = int.MaxValue;
		foreach (Village village in villages)
		{
			if (village.IsRuined || village.Households.Count == 0)
			{
				continue;
			}

			bool inTerritory = village.Territory.Contains(tile);
			int nearestHouseDistSq = int.MaxValue;
			foreach (Household h in village.Households)
			{
				if (h.Revoked)
				{
					continue;
				}

				int hx = h.Origin.X + ForestHouse.Width / 2 - tile.X;
				int hy = h.Origin.Y + ForestHouse.Height / 2 - tile.Y;
				if (!inTerritory && (Math.Abs(hx) > 180 || Math.Abs(hy) > 80))
				{
					continue;
				}

				int dSq = hx * hx + hy * hy;
				if (dSq < nearestHouseDistSq)
				{
					nearestHouseDistSq = dSq;
				}
			}

			if (nearestHouseDistSq < bestDistSq)
			{
				bestDistSq = nearestHouseDistSq;
				best = village;
			}
		}

		return best;
	}

	private static Vector2? FindVillageDoorstep(Village village, Vector2 fromPos)
	{
		Household? nearest = null;
		float bestDistSq = float.PositiveInfinity;
		foreach (Household h in village.Households)
		{
			if (h.Revoked)
			{
				continue;
			}

			if (h.Stage != HouseStage.Complete && nearest is not null && nearest.Stage == HouseStage.Complete)
			{
				continue;
			}

			Vector2 doorCenter = new((h.Origin.X - 1) * 16f + 8f, (h.Origin.Y + ForestHouse.Height - 1) * 16f);
			float distSq = Vector2.DistanceSquared(fromPos, doorCenter);
			bool preferComplete = h.Stage == HouseStage.Complete && (nearest is null || nearest.Stage != HouseStage.Complete);
			if (preferComplete || distSq < bestDistSq)
			{
				bestDistSq = distSq;
				nearest = h;
			}
		}

		if (nearest is null)
		{
			return null;
		}

		return FindWorkPosition(nearest.Origin, nearest.Origin.X - ForestHouse.WorkAreaWidth, nearest.Origin.X - 1, outwardDirection: -1)
			?? FindWorkPosition(nearest.Origin, nearest.Origin.X + ForestHouse.Width, nearest.Origin.X + ForestHouse.Width + 2, outwardDirection: 1)
			?? new Vector2((nearest.Origin.X - 1) * 16f + 8f, (nearest.Origin.Y + ForestHouse.Height - 1) * 16f);
	}

	private bool TryEnrollWildMigrant(Village village, WildMigrant migrant)
	{
		List<Point> anchors = GetActiveAnchorCenters(village);
		if (anchors.Count == 0)
		{
			return false;
		}

		List<RuinedHouse> ruinedHouses = GetRuinedHouses();
		if (ForestHouse.FindNewSiteForBiomeWithPreparation(anchors, village.Biome, CanReserve, GenVars.structures,
			ruinedHouses, out bool compactClear) is Point origin)
		{
			Household household = ReserveHouseholdForVillage(village, origin, migrant.VisualSeed);
			household.AllowCompactClear = compactClear;
			Mod.Logger.Info($"Wild resident enrolled in village {village.Id} ({village.Biome}) at ({origin.X}, {origin.Y}).");
			return true;
		}

		return false;
	}

	private void SyncWildMigrantNpc(WildMigrant migrant, NPC? npc)
	{
		Vector2 worldPos = new(migrant.TilePosition.X * 16 + 8, migrant.TilePosition.Y * 16);
		int range = (npc is null ? 64 : 88) * 16;
		bool nearPlayer = false;
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && Vector2.DistanceSquared(player.Center, worldPos) <= range * range)
			{
				nearPlayer = true;
				break;
			}
		}

		if (!nearPlayer)
		{
			DeactivateWildNpc(migrant, npc);
			return;
		}

		if (npc is null)
		{
			if (!TryResolveWildStandTile(migrant.TilePosition.X, migrant.TilePosition.Y, out Point grounded, out Vector2 standBottom))
			{
				return;
			}

			migrant.TilePosition = grounded;
			float patrolLeft = 40 * 16;
			float patrolRight = (Main.maxTilesX - 40) * 16;
			int idx = NPC.NewNPC(new EntitySource_Misc("NaturalVillages"), (int)standBottom.X, (int)standBottom.Y,
				ModContent.NPCType<WildResident>(), ai0: patrolLeft, ai1: patrolRight, ai2: migrant.Direction, ai3: 0);
			if (idx < 0 || idx >= Main.maxNPCs || Main.npc[idx].ModNPC is not WildResident actor)
			{
				return;
			}

			actor.MarkSystemManaged();
			migrant.Actor = actor;
			npc = actor.NPC;
			actor.SetWildIdentity(migrant.Biome, migrant.VisualSeed);
		}

		Vector2? moveTarget = ResolveLiveWildTarget(migrant, npc.Bottom);
		migrant.Actor!.SetMoveTarget(moveTarget);
	}

	private static Vector2? ResolveLiveWildTarget(WildMigrant migrant, Vector2 npcBottom)
	{
		if (migrant.RouteWaypoints is { Count: > 0 })
		{
			while (migrant.RouteIndex < migrant.RouteWaypoints.Count)
			{
				Vector2 wp = migrant.RouteWaypoints[migrant.RouteIndex];
				if (MathF.Abs(wp.X - npcBottom.X) <= 14f && MathF.Abs(wp.Y - npcBottom.Y) <= 20f)
				{
					migrant.RouteIndex++;
					continue;
				}

				return PickAheadWaypoint(migrant.RouteWaypoints, migrant.RouteIndex, npcBottom);
			}
		}

		Vector2? forward = StepForwardWildTarget(npcBottom, migrant.Direction);
		if (forward is null)
		{
			migrant.Direction = -migrant.Direction;
			forward = StepForwardWildTarget(npcBottom, migrant.Direction);
		}

		return forward;
	}

	private static Vector2? StepForwardWildTarget(Vector2 startBottom, int direction)
	{
		int x = (int)(startBottom.X / 16f);
		int y = (int)MathF.Round(startBottom.Y / 16f);
		float prevY = startBottom.Y;
		Vector2? best = null;
		for (int step = 1; step <= 6; step++)
		{
			int nextX = x + direction * step;
			if (nextX <= 52 || nextX >= Main.maxTilesX - 52)
			{
				break;
			}

			if (!VillageResident.TryStepMarchFooting(nextX, y, prevY, direction, out Vector2 nextBottom))
			{
				break;
			}

			best = nextBottom;
			prevY = nextBottom.Y;
			y = (int)MathF.Round(nextBottom.Y / 16f);
		}

		return best;
	}

	private static void DeactivateWildNpc(WildMigrant migrant, NPC? npc)
	{
		migrant.Actor = null;
		if (npc is null)
		{
			return;
		}

		npc.active = false;
		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendData(MessageID.SyncNPC, number: npc.whoAmI);
		}
	}

	private Village? FindLivingVillageContaining(Point tile)
	{
		foreach (Village village in villages)
		{
			if (!village.IsRuined && village.Territory.Contains(tile))
			{
				return village;
			}
		}

		return null;
	}

	private bool IsInsideAnyLivingVillageTerritory(Point origin)
	{
		Rectangle plot = ForestHouse.PlotBounds(origin);
		foreach (Village village in villages)
		{
			if (!village.IsRuined && village.Territory.Intersects(plot))
			{
				return true;
			}
		}

		return false;
	}

	internal bool FoundVillage(int id, VillageBiome biome, Point? site, StructureMap? structures)
	{
		if (site is not Point origin || FindVillage(id) is not null || !CanReserve(origin))
		{
			Mod.Logger.Info($"No safe {biome} village site found.");
			return false;
		}

		if (structures is not null)
		{
			Rectangle plot = ForestHouse.PlotBounds(origin);
			Rectangle padded = new(plot.X - 2, plot.Y - 2, plot.Width + 4, plot.Height + 4);
			ownVillageStructures.Add(padded);
			bool prevAdding = addingOwnVillageStructure;
			addingOwnVillageStructure = true;
			try
			{
				structures.AddProtectedStructure(plot, padding: 2);
			}
			finally
			{
				addingOwnVillageStructure = prevAdding;
			}
		}

		Village village = new(id, biome);
		AddHousehold(village, new Household(1, origin, biome, biome, (byte)Main.rand.Next(256)));
		RegisterVillage(village);
		if (id >= nextVillageId)
		{
			nextVillageId = id + 1;
		}

		Mod.Logger.Info($"Village {id} ({biome}) settled at ({origin.X}, {origin.Y}), underground={village.Underground}.");
		if (!WorldGen.gen && Main.netMode == NetmodeID.Server)
		{
			SendHostilitySync();
		}

		return true;
	}

	private bool CanReserve(Point origin) => CanReserve(origin, checkStructures: true);

	private bool CanReserve(Point origin, bool checkStructures)
	{
		Rectangle rawPlot = ForestHouse.PlotBounds(origin);
		if (checkStructures && !CanPlaceInStructures(GenVars.structures, rawPlot, padding: 2))
		{
			return false;
		}

		Rectangle candidate = rawPlot;
		candidate.Inflate(2, 2);
		foreach (Rectangle reserved in GetActivePlots())
		{
			if (candidate.Intersects(reserved))
			{
				return false;
			}
		}

		return true;
	}

	internal static bool CanPlaceInStructures(StructureMap? structures, Rectangle plotBounds, int padding = 2)
	{
		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		system.SyncExternalProtectedStructures();
		Rectangle padded = new(plotBounds.X - padding, plotBounds.Y - padding,
			plotBounds.Width + padding * 2, plotBounds.Height + padding * 2);
		for (int i = 0; i < system.protectedStructures.Count; i++)
		{
			if (padded.Intersects(system.protectedStructures[i]))
			{
				return false;
			}
		}

		if (structures is not null && !ReferenceEquals(structures, GenVars.structures)
			&& !structures.CanPlace(plotBounds, padding))
		{
			return false;
		}

		return true;
	}

	private void SyncExternalProtectedStructures()
	{
		if (GenVars.structures is null || ProtectedStructuresField?.GetValue(GenVars.structures) is not List<Rectangle> external)
		{
			return;
		}

		if (!ReferenceEquals(external, lastExternalStructuresRef) || external.Count < lastExternalStructureCount)
		{
			lastExternalStructuresRef = external;
			lastExternalStructureCount = 0;
		}

		EnsureProtectedStructureSetSynced();
		for (int i = lastExternalStructureCount; i < external.Count; i++)
		{
			Rectangle rect = external[i];
			if (!ownVillageStructures.Contains(rect))
			{
				AddProtectedStructureRecord(rect);
			}
		}

		lastExternalStructureCount = external.Count;
	}

	private void EnsureProtectedStructureSetSynced()
	{
		if (lastProtectedListCount == protectedStructures.Count
			&& protectedStructureSet.Count == protectedStructures.Count)
		{
			return;
		}

		protectedStructureSet.Clear();
		for (int i = 0; i < protectedStructures.Count; i++)
		{
			protectedStructureSet.Add(protectedStructures[i]);
		}

		lastProtectedListCount = protectedStructures.Count;
	}

	private void AddProtectedStructureRecord(Rectangle rect)
	{
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return;
		}

		EnsureProtectedStructureSetSynced();
		if (protectedStructureSet.Add(rect))
		{
			protectedStructures.Add(rect);
			lastProtectedListCount = protectedStructures.Count;
		}
	}

	private List<Rectangle> GetActivePlots()
	{
		int totalHouseholds = CountTotalHouseholds();
		if (!activePlotsDirty
			&& activePlotsVillageCount == villages.Count
			&& activePlotsTotalHouseholds == totalHouseholds)
		{
			return activePlotsBuffer;
		}

		activePlotsBuffer.Clear();
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (Household household in village.Households)
			{
				activePlotsBuffer.Add(ForestHouse.PlotBounds(household.Origin));
			}
		}

		activePlotsDirty = false;
		activePlotsVillageCount = villages.Count;
		activePlotsTotalHouseholds = totalHouseholds;
		return activePlotsBuffer;
	}

	private List<RuinedHouse> GetRuinedHouses()
	{
		List<RuinedHouse> ruined = [];
		foreach (Village village in villages)
		{
			if (!village.IsRuined)
			{
				continue;
			}

			foreach (Household household in village.Households)
			{
				ruined.Add(new RuinedHouse(household.Origin, new HouseBlueprint(household.PrimaryBiome, household.AccentBiome)));
			}
		}

		return ruined;
	}

	private void AddHousehold(Village village, Household household)
	{
		Rectangle plot = ForestHouse.PlotBounds(household.Origin);
		village.Bounds = village.Households.Count == 0 ? plot : Rectangle.Union(village.Bounds, plot);
		village.Households.Add(household);
		activePlotsDirty = true;
		if (household.Occupied)
		{
			village.Occupied++;
		}
	}

	private Household ReserveHouseholdForVillage(Village village, Point origin, byte visualSeed)
	{
		// Lock blueprint at construction start: if local biome spread differs from village biome, create a mixed style!
		VillageBiome accentBiome = VillageBiomeCatalog.DetectPlotAccentBiome(origin, village.Biome);
		Household household = new(NextHouseholdId(village), origin, village.Biome, accentBiome, visualSeed);
		AddHousehold(village, household);

		// Check if expansion intrudes into another living village's alert territory -> triggers inter-village hostility.
		Rectangle plot = ForestHouse.PlotBounds(origin);
		foreach (Village other in villages)
		{
			if (other.Id != village.Id && !other.IsRuined && other.Territory.Intersects(plot))
			{
				MarkVillagesMutuallyHostile(village.Id, other.Id);
			}
		}

		return household;
	}

	private static bool HasIncompleteHousehold(Village village)
	{
		foreach (Household household in village.Households)
		{
			if (!household.Revoked && (household.Stage != HouseStage.Complete || !household.Occupied))
			{
				return true;
			}
		}

		return false;
	}

	private bool TryGrowVillage(Village village)
	{
		if (village.IsRuined || HasIncompleteHousehold(village))
		{
			return false;
		}

		List<Point> anchors = GetActiveAnchorCenters(village);
		if (anchors.Count == 0)
		{
			return false;
		}

		List<RuinedHouse> ruinedHouses = GetRuinedHouses();
		if (ForestHouse.FindNewSiteForBiomeWithPreparation(anchors, village.Biome, CanReserve, GenVars.structures,
			ruinedHouses, out bool compactClear) is Point origin)
		{
			Household household = ReserveHouseholdForVillage(village, origin, (byte)Main.rand.Next(256));
			household.AllowCompactClear = compactClear;
			Mod.Logger.Info($"Village {village.Id} ({village.Biome}) reserved a new home at ({origin.X}, {origin.Y}).");
			return true;
		}

		return false;
	}

	internal int ProcessPendingVillageGrowth(int maxCount = 1)
	{
		int grown = 0;
		int attempted = 0;
		while (pendingGrowthVillageIds.Count > 0 && attempted < maxCount)
		{
			int villageId = pendingGrowthVillageIds.Dequeue();
			Village? village = FindVillage(villageId);
			if (village is null || village.IsRuined || HasIncompleteHousehold(village))
			{
				continue;
			}

			if (village.Underground && Main.rand.Next(100) >= UndergroundGrowthChancePercent)
			{
				continue;
			}

			attempted++;
			if (TryGrowVillage(village))
			{
				grown++;
			}
		}

		return grown;
	}

	private void TryRecruitHousehold()
	{
		if (villages.Count == 0)
		{
			return;
		}

		int firstVillage = Main.rand.Next(villages.Count);
		for (int i = 0; i < villages.Count; i++)
		{
			Village village = villages[(firstVillage + i) % villages.Count];
			if (TryGrowVillage(village))
			{
				return;
			}
		}
	}

	private static List<Point> GetActiveAnchorCenters(Village village)
	{
		List<Point> anchors = [];
		foreach (Household household in village.Households)
		{
			if (!household.Revoked)
			{
				anchors.Add(new Point(household.Origin.X + ForestHouse.Width / 2,
					household.Origin.Y + ForestHouse.Height / 2));
			}
		}

		return anchors;
	}

	private static List<Point> GetActiveHouseOrigins(Village village)
	{
		List<Point> origins = [];
		foreach (Household household in village.Households)
		{
			if (!household.Revoked && household.Stage == HouseStage.Complete)
			{
				origins.Add(household.Origin);
			}
		}

		return origins;
	}

	private static bool HasActiveOrdinary(Village village)
	{
		foreach (Household household in village.Households)
		{
			if (!household.Revoked && household.Occupied && household.Role == ResidentRole.Ordinary)
			{
				return true;
			}
		}

		return false;
	}

	private static int NextHouseholdId(Village village)
	{
		int maxId = 0;
		foreach (Household household in village.Households)
		{
			if (household.Id > maxId)
			{
				maxId = household.Id;
			}
		}

		return maxId + 1;
	}

	private void UpdateConstruction(Village village, Household household)
	{
		household.TimeRemaining -= Math.Max(0, Main.dayRate);
		if (household.TimeRemaining > 0)
		{
			return;
		}

		household.TimeRemaining = RetryDelay;
		Point origin = household.Origin;
		HouseBlueprint blueprint = new(household.PrimaryBiome, household.AccentBiome);
		List<RuinedHouse> ruinedHouses = GetRuinedHouses();
		if (!ForestHouse.CanAdvanceBlueprintCompact(origin, household.Stage, blueprint, ruinedHouses, household.AllowCompactClear))
		{
			if (household.Stage == HouseStage.Frame)
			{
				Rectangle currentPlot = ForestHouse.PlotBounds(origin);
				if (VillageBiomeCatalog.IsProtectedStructureNear(currentPlot)
					|| !CanPlaceInStructures(GenVars.structures, currentPlot, padding: 2))
				{
					List<Point> otherAnchors = [];
					foreach (Household other in village.Households)
					{
						if (other.Id != household.Id && !other.Revoked)
						{
							otherAnchors.Add(new Point(other.Origin.X + ForestHouse.Width / 2,
								other.Origin.Y + ForestHouse.Height / 2));
						}
					}

					if (otherAnchors.Count > 0
						&& ForestHouse.FindNewSiteForBiomeWithPreparation(otherAnchors, village.Biome, CanReserve,
							GenVars.structures, ruinedHouses, out bool altCompactClear) is Point altOrigin)
					{
						household.Origin = altOrigin;
						household.AllowCompactClear = altCompactClear;
						household.AccentBiome = VillageBiomeCatalog.DetectPlotAccentBiome(altOrigin, village.Biome);
						household.HasCachedIndoorBottom = false;
						activePlotsDirty = true;
						Rectangle altPlot = ForestHouse.PlotBounds(altOrigin);
						village.Bounds = Rectangle.Union(village.Bounds, altPlot);
						Mod.Logger.Info($"Village {village.Id} relocated obstructed build site from ({origin.X}, {origin.Y}) to ({altOrigin.X}, {altOrigin.Y}).");
					}
				}
			}

			return;
		}

		bool completed = ForestHouse.BuildBlueprintStageCompact(origin, household.Stage, blueprint, ruinedHouses, household.AllowCompactClear);
		if (Main.netMode == NetmodeID.Server)
		{
			int postDepth = household.PrimaryBiome == VillageBiome.Ocean ? ForestHouse.OceanStiltDepth : ForestHouse.FoundationDepth;
			NetMessage.SendTileSquare(-1, origin.X - 2, origin.Y - 2, ForestHouse.Width + 4, ForestHouse.Height + postDepth + 4);
		}

		if (!completed)
		{
			return;
		}

		Mod.Logger.Info($"Village {village.Id} ({village.Biome}) finished {household.Stage} at ({origin.X}, {origin.Y}).");
		household.Stage++;
		household.TimeRemaining = household.Stage == HouseStage.Complete ? 0 : StageDelay;
		if (household.Stage == HouseStage.Complete)
		{
			household.HasCachedIndoorBottom = false;
			foreach (Household other in village.Households)
			{
				if (other.Id != household.Id && !other.Revoked && other.Stage == HouseStage.Complete
					&& !other.ConnectorBuilt)
				{
					other.ConnectorFailCount = 0;
					other.ConnectorRetryTicks = 0;
				}
			}

			TryConnectHousehold(village, household);
			TryOccupy(village, household);
		}
	}

	private static void TryConnectHousehold(Village village, Household newest)
	{
		var candidates = new List<(Household House, int DistSq)>();
		foreach (Household other in village.Households)
		{
			if (other.Id == newest.Id || other.Revoked || other.Stage != HouseStage.Complete)
			{
				continue;
			}

			int dx = other.Origin.X - newest.Origin.X;
			int dy = other.Origin.Y - newest.Origin.Y;
			if (Math.Abs(dx) > 72 || Math.Abs(dy) > 38)
			{
				continue;
			}

			candidates.Add((other, dx * dx + dy * dy));
		}

		if (candidates.Count == 0)
		{
			newest.ConnectorBuilt = true;
			newest.ConnectorRetryTicks = 0;
			newest.ConnectorFailCount = 0;
			return;
		}

		candidates.Sort(static (a, b) => a.DistSq.CompareTo(b.DistSq));
		bool connectedLeft = false;
		bool connectedRight = false;
		bool connectedAny = false;
		for (int i = 0; i < candidates.Count; i++)
		{
			Household partner = candidates[i].House;
			bool onLeft = partner.Origin.X < newest.Origin.X;
			if (connectedAny && ((onLeft && connectedLeft) || (!onLeft && connectedRight)))
			{
				continue;
			}

			if (VillageFortification.TryConnectHouses(village.Biome, partner.Origin, newest.Origin))
			{
				connectedAny = true;
				if (onLeft)
				{
					connectedLeft = true;
				}
				else
				{
					connectedRight = true;
				}

				if (connectedLeft && connectedRight)
				{
					break;
				}
			}
		}

		if (connectedAny)
		{
			newest.ConnectorBuilt = true;
			newest.ConnectorRetryTicks = 0;
			newest.ConnectorFailCount = 0;
			return;
		}

		newest.ConnectorBuilt = false;
		int shift = Math.Min(5, newest.ConnectorFailCount);
		newest.ConnectorRetryTicks = Math.Min(MaxConnectorRetryDelay, ConnectorRetryDelay << shift);
		if (newest.ConnectorFailCount < 5)
		{
			newest.ConnectorFailCount++;
		}
	}

	private void TryOccupy(Village village, Household household)
	{
		if (IsHomeUsable(household.Origin))
		{
			household.Occupied = true;
			// Lock resident's outfit/gear style upon enrollment (reflects spread biome if house is mixed style).
			household.ResidentStyle = household.AccentBiome;
			village.Occupied++;
			household.Role = ChooseRole(village, household);
			Mod.Logger.Info($"Village {village.Id}, household {household.Id}: {household.Role} ({household.ResidentStyle}), {village.Occupied} occupied homes.");
			if (village.Occupied >= 10 && !village.IsTown)
			{
				village.IsTown = true;
				Mod.Logger.Info($"Village {village.Id} became a town.");
				BroadcastMessage("Mods.NaturalVillages.Messages.VillageBecameTown", new Color(140, 236, 168),
					GetVillageDisplayName(village.Id, village.Biome));
			}

			RefillVacantRoles(village);
		}
	}

	private static void RefillVacantRoles(Village village)
	{
		if (village.Occupied <= 2)
		{
			return;
		}

		int targetCombat = 0;
		int targetLivelihood = 0;
		int targetSpecial = 0;
		for (int i = 1; i <= village.Occupied; i++)
		{
			switch (GetCareerTrack(i))
			{
				case CareerTrack.Combat:
					targetCombat++;
					break;
				case CareerTrack.Livelihood:
					targetLivelihood++;
					break;
				case CareerTrack.Special:
					targetSpecial++;
					break;
			}
		}

		int currentCombat = 0;
		int currentLivelihood = 0;
		int currentSpecial = 0;
		foreach (Household h in village.Households)
		{
			if (h.Revoked || !h.Occupied)
			{
				continue;
			}

			if (h.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier)
			{
				currentCombat++;
			}
			else if (IsLivelihood(h.Role))
			{
				currentLivelihood++;
			}
			else if (h.Role == ResidentRole.Hunter)
			{
				currentSpecial++;
			}
		}

		foreach (Household h in village.Households)
		{
			if (h.Revoked || !h.Occupied || h.Role != ResidentRole.Ordinary)
			{
				continue;
			}

			if (currentSpecial < targetSpecial)
			{
				h.Role = ResidentRole.Hunter;
				currentSpecial++;
			}
			else if (currentLivelihood < targetLivelihood)
			{
				h.Role = ChooseLivelihoodRole(village);
				currentLivelihood++;
			}
			else if (currentCombat < targetCombat)
			{
				h.Role = ChooseCombatRole(village);
				currentCombat++;
			}
			else
			{
				break;
			}
		}
	}

	private static ResidentRole ChooseRole(Village village, Household incoming)
	{
		int targetOrdinary = 0;
		int targetCombat = 0;
		int targetLivelihood = 0;
		int targetSpecial = 0;
		for (int i = 1; i <= village.Occupied; i++)
		{
			switch (GetCareerTrack(i))
			{
				case CareerTrack.Ordinary:
					targetOrdinary++;
					break;
				case CareerTrack.Livelihood:
					targetLivelihood++;
					break;
				case CareerTrack.Special:
					targetSpecial++;
					break;
				case CareerTrack.Combat:
					targetCombat++;
					break;
			}
		}

		int currentOrdinary = 0;
		int currentCombat = 0;
		int currentLivelihood = 0;
		int currentSpecial = 0;
		foreach (Household other in village.Households)
		{
			if (other.Revoked || !other.Occupied || other.Id == incoming.Id)
			{
				continue;
			}

			if (other.Role == ResidentRole.Hunter)
			{
				currentSpecial++;
			}
			else if (IsLivelihood(other.Role))
			{
				currentLivelihood++;
			}
			else if (other.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier)
			{
				currentCombat++;
			}
			else
			{
				currentOrdinary++;
			}
		}

		CareerTrack preferred = GetCareerTrack(village.Occupied);
		bool preferredHasQuota = preferred switch
		{
			CareerTrack.Special => currentSpecial < targetSpecial,
			CareerTrack.Livelihood => currentLivelihood < targetLivelihood,
			CareerTrack.Combat => currentCombat < targetCombat,
			_ => currentOrdinary < targetOrdinary,
		};
		if (preferredHasQuota)
		{
			return RoleForTrack(village, preferred);
		}

		if (currentSpecial < targetSpecial)
		{
			return ResidentRole.Hunter;
		}

		if (currentLivelihood < targetLivelihood)
		{
			return ChooseLivelihoodRole(village);
		}

		if (currentCombat < targetCombat)
		{
			return ChooseCombatRole(village);
		}

		return ResidentRole.Ordinary;
	}

	private static ResidentRole RoleForTrack(Village village, CareerTrack track) => track switch
	{
		CareerTrack.Special => ResidentRole.Hunter,
		CareerTrack.Livelihood => ChooseLivelihoodRole(village),
		CareerTrack.Ordinary => ResidentRole.Ordinary,
		_ => ChooseCombatRole(village),
	};

	private static ResidentRole ChooseLivelihoodRole(Village village) =>
		Main.rand.Next(village.Underground ? 3 : 2) switch
		{
			0 => ResidentRole.Farmer,
			1 => ResidentRole.Rancher,
			_ => ResidentRole.Miner,
		};

	private static ResidentRole ChooseCombatRole(Village village)
	{
		int melee = 0;
		int ranged = 0;
		foreach (Household other in village.Households)
		{
			if (other.Revoked)
			{
				continue;
			}

			if (other.Role == ResidentRole.MeleeSoldier)
			{
				melee++;
			}
			else if (other.Role == ResidentRole.RangedSoldier)
			{
				ranged++;
			}
		}

		int meleeWeight = 1 + Math.Max(0, ranged - melee);
		int rangedWeight = 1 + Math.Max(0, melee - ranged);
		return Main.rand.Next(meleeWeight + rangedWeight) < meleeWeight ? ResidentRole.MeleeSoldier : ResidentRole.RangedSoldier;
	}

	private static CareerTrack GetCareerTrack(int household)
	{
		if (household <= 20)
		{
			return household switch
			{
				1 or 2 or 13 or 17 => CareerTrack.Ordinary,
				4 or 8 or 10 or 16 => CareerTrack.Livelihood,
				6 or 20 => CareerTrack.Special,
				_ => CareerTrack.Combat,
			};
		}

		return ((household - 21) % 10) switch
		{
			0 or 5 => CareerTrack.Ordinary,
			2 or 6 => CareerTrack.Livelihood,
			9 => CareerTrack.Special,
			_ => CareerTrack.Combat,
		};
	}

	private static bool IsLivelihood(ResidentRole role) =>
		role is ResidentRole.Farmer or ResidentRole.Miner or ResidentRole.Rancher;

	private Vector2? FindExpeditionTarget(Village village)
	{
		Point center = village.Bounds.Center;
		Vector2 villagePos = new(center.X * 16f + 8f, center.Y * 16f);
		Vector2? best = null;
		float bestDistSq = float.PositiveInfinity;

		foreach (int enemyId in village.HostileVillages)
		{
			Village? enemy = FindVillage(enemyId);
			if (enemy is null || enemy.IsRuined)
			{
				continue;
			}

			Vector2 enemyTarget = FindVillageDoorstep(enemy, villagePos)
				?? new Vector2(enemy.Bounds.Center.X * 16f + 8f, (enemy.Bounds.Center.Y + 2) * 16f);
			float distSq = Vector2.DistanceSquared(villagePos, enemyTarget);
			if (distSq < bestDistSq)
			{
				bestDistSq = distSq;
				best = enemyTarget;
			}
		}

		if (best.HasValue)
		{
			return best;
		}

		// If no rival village, march toward nearest active hostile player on Revenge Day.
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && village.HostilePlayers.Contains(player.name))
			{
				float distSq = Vector2.DistanceSquared(player.Center, villagePos);
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					best = player.Bottom;
				}
			}
		}

		return best;
	}

	internal static void RecordHunterOuting(int villageId, int householdId, VillageBiome huntedBiome)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || villageId <= 0 || householdId <= 0)
		{
			return;
		}

		VillageSystem system = ModContent.GetInstance<VillageSystem>();
		Village? village = system.FindVillage(villageId);
		if (village is null || village.IsRuined)
		{
			return;
		}

		foreach (Household household in village.Households)
		{
			if (household.Id != householdId)
			{
				continue;
			}

			if (!household.Revoked && household.Occupied && household.RespawnTicks <= 0
				&& household.Role == ResidentRole.Hunter && household.LastWorkDay < system.gameDay)
			{
				household.WorkData["PendingHuntDay"] = system.gameDay;
				household.WorkData["PendingHuntBiome"] = (int)huntedBiome;
			}

			return;
		}
	}

	private void UpdateOfflineHunterOuting(Village village, Household household)
	{
		if (household.RespawnTicks > 0 || household.Revoked || !household.Occupied || household.GetResident() is not null)
		{
			return;
		}

		if (household.WorkData.ContainsKey("PendingHuntDay") && household.WorkData.GetInt("PendingHuntDay") >= gameDay)
		{
			return;
		}

		if (household.WorkRetryTicks > 0)
		{
			household.WorkRetryTicks--;
			return;
		}

		Point origin = household.Origin;
		Tile leftDoor = Main.tile[origin.X + ForestHouse.LeftDoorX, origin.Y + ForestHouse.DoorTop];
		Tile rightDoor = Main.tile[origin.X + ForestHouse.RightDoorX, origin.Y + ForestHouse.DoorTop];
		bool hasLeftDoor = leftDoor.HasUnactuatedTile && leftDoor.TileType is TileID.ClosedDoor or TileID.OpenDoor;
		bool hasRightDoor = rightDoor.HasUnactuatedTile && rightDoor.TileType is TileID.ClosedDoor or TileID.OpenDoor;
		Vector2? leftStart = hasLeftDoor
			? FindWorkPosition(origin, origin.X - ForestHouse.WorkAreaWidth, origin.X - 1, outwardDirection: -1)
			: null;
		Vector2? rightStart = hasRightDoor
			? FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + ForestHouse.WorkAreaWidth - 1, outwardDirection: 1)
			: null;
		if (!IsHomeUsable(origin) || (leftStart is null && rightStart is null))
		{
			household.WorkRetryTicks = (int)RetryDelay;
			return;
		}

		Rectangle territoryTiles = village.Territory;
		Rectangle territoryPixels = new(territoryTiles.X * 16, territoryTiles.Y * 16,
			territoryTiles.Width * 16, territoryTiles.Height * 16);
		Vector2? externalPoint;
		if (leftStart is Vector2 ls && rightStart is Vector2 rs)
		{
			bool preferLeft = ls.X - territoryPixels.Left <= territoryPixels.Right - rs.X;
			externalPoint = preferLeft
				? VillageResident.TryPlanExternalHuntRoute(ls, territoryPixels, -1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(rs, territoryPixels, 1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(ls, territoryPixels, 1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(rs, territoryPixels, -1, out _)
				: VillageResident.TryPlanExternalHuntRoute(rs, territoryPixels, 1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(ls, territoryPixels, -1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(rs, territoryPixels, -1, out _)
					?? VillageResident.TryPlanExternalHuntRoute(ls, territoryPixels, 1, out _);
		}
		else
		{
			Vector2 startBottom = leftStart ?? rightStart!.Value;
			int preferredDir = startBottom.X - territoryPixels.Left <= territoryPixels.Right - startBottom.X ? -1 : 1;
			externalPoint = VillageResident.TryPlanExternalHuntRoute(startBottom, territoryPixels, preferredDir, out _)
				?? VillageResident.TryPlanExternalHuntRoute(startBottom, territoryPixels, -preferredDir, out _);
		}
		if (externalPoint is Vector2 huntPos)
		{
			VillageBiome actualBiome = VillageBiomeCatalog.DetectBiomeAt((int)(huntPos.X / 16f), (int)(huntPos.Y / 16f));
			household.WorkData["PendingHuntDay"] = gameDay;
			household.WorkData["PendingHuntBiome"] = (int)actualBiome;
		}
		else
		{
			household.WorkRetryTicks = (int)RetryDelay;
		}
	}

	private void TrySettleHunterAtHome(Village village, Household household, bool villageAtWar)
	{
		if (villageAtWar || household.RespawnTicks > 0 || !household.Occupied || household.Role != ResidentRole.Hunter
			|| !household.WorkData.ContainsKey("PendingHuntDay"))
		{
			return;
		}

		int pendingDay = household.WorkData.GetInt("PendingHuntDay");
		if (pendingDay <= household.LastWorkDay)
		{
			household.WorkData.Remove("PendingHuntDay");
			household.WorkData.Remove("PendingHuntBiome");
			return;
		}

		Point origin = household.Origin;
		NPC? resident = household.GetResident();
		Rectangle housePixels = new(origin.X * 16, origin.Y * 16, ForestHouse.Width * 16, ForestHouse.Height * 16);
		bool returnedHome = resident is not null
			? housePixels.Contains((int)resident.Center.X, (int)resident.Center.Y)
			: !Main.dayTime;
		if (!returnedHome || !IsHomeUsable(origin))
		{
			return;
		}

		int rawBiome = household.WorkData.GetInt("PendingHuntBiome");
		VillageBiome huntedBiome = Enum.IsDefined((VillageBiome)rawBiome) ? (VillageBiome)rawBiome : household.PrimaryBiome;
		VillageLivelihood.TryHunterDeposit(origin, huntedBiome, household.WorkData, out bool deposited);
		if (deposited)
		{
			household.LastWorkDay = Math.Max(household.LastWorkDay, pendingDay);
			household.WorkData.Remove("PendingHuntDay");
			household.WorkData.Remove("PendingHuntBiome");
		}
	}

	private void UpdateOfflineSoldierMarch(Village village, Household household, bool villageAtWar)
	{
		bool marchingSoldier = villageAtWar && household.Occupied && household.Stage == HouseStage.Complete
			&& household.RespawnTicks <= 0
			&& household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier;
		if (!marchingSoldier)
		{
			if (household.MarchPosition is not null || household.MarchWaypoints is not null)
			{
				household.Actor?.SetMarchTarget(null);
			}

			ClearMarchRoute(household);
			household.MarchPosition = null;
			return;
		}

		if (FindExpeditionTarget(village) is not Vector2 marchTarget)
		{
			return;
		}

		if (household.MarchRepathCooldown > 0)
		{
			household.MarchRepathCooldown--;
		}

		NPC? resident = household.GetResident();
		if (resident is not null)
		{
			household.MarchPosition = resident.Bottom;
			if (household.Actor is not null)
			{
				Vector2? liveWaypoint = ResolveLiveMarchWaypoint(household, resident.Bottom, marchTarget, advanceStallTimer: true);
				household.Actor.SetMarchTarget(liveWaypoint);
			}

			return;
		}

		Vector2 current = household.MarchPosition ?? GetInitialMarchPosition(household.Origin, marchTarget);
		household.MarchPosition = AdvanceOfflineMarch(household, current, marchTarget);
	}

	private static void ClearMarchRoute(Household household)
	{
		household.MarchWaypoints = null;
		household.MarchWaypointIndex = 0;
		household.MarchRepathCooldown = 0;
		household.MarchStallTicks = 0;
		household.MarchAvoidTile = null;
		household.MarchUnreachable = false;
	}

	private static Vector2 GetInitialMarchPosition(Point origin, Vector2 marchTarget)
	{
		Point defaultHomeTile = origin + ForestHouse.Home;
		Vector2 defaultHome = new(defaultHomeTile.X * 16 + 8, defaultHomeTile.Y * 16);
		float houseCenterX = (origin.X + ForestHouse.Width / 2f) * 16f;
		if (marchTarget.X >= houseCenterX)
		{
			return FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + 2, outwardDirection: 1)
				?? FindWorkPosition(origin, origin.X - ForestHouse.WorkAreaWidth, origin.X - 1, outwardDirection: -1)
				?? defaultHome;
		}

		return FindWorkPosition(origin, origin.X - ForestHouse.WorkAreaWidth, origin.X - 1, outwardDirection: -1)
			?? FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + 2, outwardDirection: 1)
			?? defaultHome;
	}

	private Vector2 AdvanceOfflineMarch(Household household, Vector2 current, Vector2 target)
	{
		const float marchSpeed = 1.7f;
		if (Vector2.DistanceSquared(current, target) <= 12f * 12f)
		{
			return current;
		}

		Point targetTile = new((int)(target.X / 16f), (int)MathF.Round(target.Y / 16f));
		bool goalMoved = Math.Abs(targetTile.X - household.MarchGoalTile.X) > 3
			|| Math.Abs(targetTile.Y - household.MarchGoalTile.Y) > 3;
		if (household.MarchWaypoints is null || household.MarchWaypointIndex >= household.MarchWaypoints.Count || goalMoved)
		{
			if (household.MarchRepathCooldown > 0 || marchPathfindsThisTick >= MaxMarchPathfindsPerTick)
			{
				return current;
			}

			marchPathfindsThisTick++;
			List<Vector2>? planned = PlanWalkableRouteCore(current, target, allowDoorsAndHouseBypass: true,
				maxExpanded: 2400, allowPartialOnExhausted: true, avoidNearTile: household.MarchAvoidTile, out bool reached);
			if (planned is null || planned.Count == 0)
			{
				household.MarchWaypoints = null;
				household.MarchWaypointIndex = 0;
				household.MarchRepathCooldown = 120;
				household.MarchUnreachable = true;
				return current;
			}

			household.MarchUnreachable = false;
			household.MarchWaypoints = planned;
			household.MarchWaypointIndex = 0;
			household.MarchGoalTile = targetTile;
			if (!reached)
			{
				household.MarchRepathCooldown = planned.Count <= 4 ? 90 : 30;
			}
		}

		Vector2 wp = household.MarchWaypoints[household.MarchWaypointIndex];
		bool prevClosedDoorSolid = Main.tileSolid[TileID.ClosedDoor];
		bool prevTallGateSolid = Main.tileSolid[TileID.TallGateClosed];
		Main.tileSolid[TileID.ClosedDoor] = false;
		Main.tileSolid[TileID.TallGateClosed] = false;
		bool wpClear;
		try
		{
			wpClear = HasResidentClearance(wp);
		}
		finally
		{
			Main.tileSolid[TileID.ClosedDoor] = prevClosedDoorSolid;
			Main.tileSolid[TileID.TallGateClosed] = prevTallGateSolid;
		}

		if (!wpClear)
		{
			household.MarchWaypoints = null;
			household.MarchWaypointIndex = 0;
			household.MarchRepathCooldown = 10;
			return current;
		}

		Vector2 delta = wp - current;
		float dist = delta.Length();
		if (dist <= marchSpeed)
		{
			household.MarchWaypointIndex++;
			return wp;
		}

		return current + delta * (marchSpeed / dist);
	}

	private Vector2? ResolveLiveMarchWaypoint(Household household, Vector2 currentBottom, Vector2 marchTarget, bool advanceStallTimer = true)
	{
		Point targetTile = new((int)(marchTarget.X / 16f), (int)MathF.Round(marchTarget.Y / 16f));
		bool goalMoved = Math.Abs(targetTile.X - household.MarchGoalTile.X) > 3
			|| Math.Abs(targetTile.Y - household.MarchGoalTile.Y) > 3;
		if (goalMoved)
		{
			household.MarchUnreachable = false;
			household.MarchAvoidTile = null;
			household.MarchStallTicks = 0;
		}

		if (household.MarchWaypoints is not null && household.MarchWaypointIndex < household.MarchWaypoints.Count)
		{
			Vector2 activeWp = household.MarchWaypoints[household.MarchWaypointIndex];
			if (Vector2.DistanceSquared(currentBottom, activeWp) > 72f * 72f)
			{
				household.MarchWaypoints = null;
				household.MarchWaypointIndex = 0;
			}
			else if (Vector2.DistanceSquared(currentBottom, household.MarchLastProgressPos) > 12f * 12f)
			{
				household.MarchLastProgressPos = currentBottom;
				household.MarchStallTicks = 0;
				if (household.MarchAvoidTile is Point mAvoid
					&& Vector2.DistanceSquared(currentBottom, new Vector2(mAvoid.X * 16f + 8f, mAvoid.Y * 16f)) > 64f * 64f)
				{
					household.MarchAvoidTile = null;
				}
			}
			else if (advanceStallTimer && ++household.MarchStallTicks >= 90)
			{
				household.MarchAvoidTile = new Point((int)(currentBottom.X / 16f), (int)MathF.Round(currentBottom.Y / 16f));
				household.MarchWaypoints = null;
				household.MarchWaypointIndex = 0;
				household.MarchStallTicks = 0;
				household.MarchRepathCooldown = 0;
			}
		}
		else
		{
			household.MarchLastProgressPos = currentBottom;
			household.MarchStallTicks = 0;
		}

		if ((household.MarchWaypoints is null || household.MarchWaypointIndex >= household.MarchWaypoints.Count || goalMoved)
			&& household.MarchRepathCooldown <= 0
			&& marchPathfindsThisTick < MaxMarchPathfindsPerTick)
		{
			marchPathfindsThisTick++;
			List<Vector2>? planned = PlanWalkableRouteCore(currentBottom, marchTarget, allowDoorsAndHouseBypass: true,
				maxExpanded: 2400, allowPartialOnExhausted: true, avoidNearTile: household.MarchAvoidTile, out bool reached);
			if (planned is { Count: > 0 })
			{
				household.MarchWaypoints = planned;
				household.MarchWaypointIndex = 0;
				household.MarchGoalTile = targetTile;
				household.MarchUnreachable = false;
				household.MarchStallTicks = 0;
				household.MarchLastProgressPos = currentBottom;
				if (!reached)
				{
					household.MarchRepathCooldown = planned.Count <= 4 ? 90 : 30;
				}
			}
			else if (reached)
			{
				household.MarchWaypoints = [];
				household.MarchWaypointIndex = 0;
				household.MarchGoalTile = targetTile;
				household.MarchUnreachable = false;
			}
			else
			{
				household.MarchWaypoints = null;
				household.MarchWaypointIndex = 0;
				household.MarchRepathCooldown = 120;
				household.MarchUnreachable = true;
			}
		}

		if (household.MarchUnreachable)
		{
			return null;
		}

		if (household.MarchWaypoints is null)
		{
			return null;
		}

		while (household.MarchWaypointIndex < household.MarchWaypoints.Count)
		{
			Vector2 wp = household.MarchWaypoints[household.MarchWaypointIndex];
			bool isVertical = MathF.Abs(wp.Y - currentBottom.Y) > 12f;
			float tolX = isVertical ? 10f : 14f;
			float tolY = isVertical ? 12f : 20f;
			if (MathF.Abs(wp.X - currentBottom.X) <= tolX && MathF.Abs(wp.Y - currentBottom.Y) <= tolY)
			{
				household.MarchWaypointIndex++;
				continue;
			}

			return PickAheadWaypoint(household.MarchWaypoints, household.MarchWaypointIndex, currentBottom);
		}

		return Vector2.DistanceSquared(currentBottom, marchTarget) <= 32f * 32f ? marchTarget : null;
	}

	private static Vector2 PickAheadWaypoint(List<Vector2> waypoints, int index, Vector2 currentBottom)
	{
		Vector2 chosen = waypoints[index];
		int dir = Math.Sign(chosen.X - currentBottom.X);
		if (MathF.Abs(chosen.Y - currentBottom.Y) > 6f || dir == 0)
		{
			return chosen;
		}

		for (int look = 1; look <= 2 && index + look < waypoints.Count; look++)
		{
			Vector2 candidate = waypoints[index + look];
			if (MathF.Abs(candidate.Y - chosen.Y) > 4f || Math.Sign(candidate.X - chosen.X) != dir)
			{
				break;
			}

			chosen = candidate;
		}

		return chosen;
	}

	internal static bool TryConsumeCombatPathfindBudget()
	{
		if (ModContent.GetInstance<VillageSystem>() is not VillageSystem system)
		{
			return true;
		}

		if (system.combatPathfindBudgetTick != Main.GameUpdateCount)
		{
			system.combatPathfindBudgetTick = Main.GameUpdateCount;
			system.combatPathfindsThisTick = 0;
		}

		if (system.combatPathfindsThisTick >= MaxCombatPathfindsPerTick)
		{
			return false;
		}

		system.combatPathfindsThisTick++;
		return true;
	}

	private void ResetCombatPathfindBudget()
	{
		combatPathfindsThisTick = 0;
		combatPathfindBudgetTick = Main.GameUpdateCount;
	}

	private void ClearAStarWorkspaces()
	{
		astarOpen.Clear();
		astarOpenNodes.Clear();
		astarGScore.Clear();
		astarCameFrom.Clear();
		astarBottomAt.Clear();
		astarClosed.Clear();
	}

	internal static List<Vector2>? PlanCombatRoute(Vector2 startBottom, Vector2 goalBottom, Point? avoidNearTile,
		int maxExpanded, out bool reachedGoal)
	{
		if (ModContent.GetInstance<VillageSystem>() is not VillageSystem system)
		{
			reachedGoal = false;
			return null;
		}

		return system.PlanWalkableRouteCore(startBottom, goalBottom, allowDoorsAndHouseBypass: true,
			maxExpanded, allowPartialOnExhausted: false, avoidNearTile, out reachedGoal);
	}

	private List<Vector2>? PlanWalkableRoute(Vector2 startBottom, Vector2 goalBottom, bool allowDoorsAndHouseBypass,
		int maxExpanded, out bool reachedGoal) =>
		PlanWalkableRouteCore(startBottom, goalBottom, allowDoorsAndHouseBypass, maxExpanded,
			allowPartialOnExhausted: true, avoidNearTile: null, out reachedGoal);

	private List<Vector2>? PlanWalkableRouteCore(Vector2 startBottom, Vector2 goalBottom, bool allowDoorsAndHouseBypass,
		int maxExpanded, bool allowPartialOnExhausted, Point? avoidNearTile, out bool reachedGoal)
	{
		reachedGoal = false;
		bool prevClosedDoorSolid = Main.tileSolid[TileID.ClosedDoor];
		bool prevTallGateSolid = Main.tileSolid[TileID.TallGateClosed];
		if (allowDoorsAndHouseBypass)
		{
			Main.tileSolid[TileID.ClosedDoor] = false;
			Main.tileSolid[TileID.TallGateClosed] = false;
		}

		try
		{
			if (!TryFindNearestStandingTile(startBottom, out Point startTile, out Vector2 resolvedStart)
				|| !TryFindNearestStandingTile(goalBottom, out Point goalTile, out _))
			{
				return null;
			}

			if (Math.Abs(startTile.X - goalTile.X) <= 1 && Math.Abs(startTile.Y - goalTile.Y) <= 1)
			{
				reachedGoal = true;
				return [];
			}

			ClearAStarWorkspaces();
			PriorityQueue<Point, int> open = astarOpen;
			HashSet<Point> openNodes = astarOpenNodes;
			Dictionary<Point, int> gScore = astarGScore;
			Dictionary<Point, Point> cameFrom = astarCameFrom;
			Dictionary<Point, Vector2> bottomAt = astarBottomAt;
			HashSet<Point> closed = astarClosed;
			openNodes.Add(startTile);
			gScore[startTile] = 0;
			bottomAt[startTile] = resolvedStart;

			open.Enqueue(startTile, (Math.Abs(startTile.X - goalTile.X) + Math.Abs(startTile.Y - goalTile.Y)) * 3 / 2);
			int expanded = 0;

			while (open.Count > 0 && expanded < maxExpanded)
			{
				Point current = open.Dequeue();
				if (!closed.Add(current))
				{
					continue;
				}

				openNodes.Remove(current);
				expanded++;

				if (Math.Abs(current.X - goalTile.X) <= 1 && Math.Abs(current.Y - goalTile.Y) <= 1)
				{
					reachedGoal = true;
					return ReconstructWalkableRoute(cameFrom, bottomAt, current, startTile);
				}

				int curG = gScore[current];
				Vector2 curBottom = bottomAt[current];

				// 1. Horizontal, stair, slope, jump, and drop steps.
				for (int dir = -1; dir <= 1; dir += 2)
				{
					int nx = current.X + dir;
					if (nx < 40 || nx >= Main.maxTilesX - 40)
					{
						continue;
					}

					bool steppedDirectly = false;
					for (int dy = -4; dy <= 6; dy++)
					{
						int ny = current.Y + dy;
						if (ny < 20 || ny >= Main.maxTilesY - 40)
						{
							continue;
						}

						Point next = new(nx, ny);
						if (closed.Contains(next)
							|| !ResidentPhysics.TryStandOn(nx, ny, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
								allowPlatforms: true, out Vector2 nextBottom, dir))
						{
							continue;
						}

						if (dy < 0)
						{
							if (!HasVerticalDropClearance(curBottom.X, nextBottom.Y, curBottom.Y))
							{
								continue;
							}
						}
						else if (dy > 0)
						{
							if (!HasVerticalDropClearance(nextBottom.X, curBottom.Y, nextBottom.Y))
							{
								continue;
							}
						}

						steppedDirectly = true;
						Tile stepTile = Main.tile[nx, ny];
						bool isSlopedPlat = stepTile.HasUnactuatedTile && TileID.Sets.Platforms[stepTile.TileType]
							&& stepTile.Slope != SlopeType.Solid;
						int tentativeG = curG + (isSlopedPlat ? 1 : 1 + Math.Abs(dy));
						if (avoidNearTile is Point avoid && Math.Abs(nx - avoid.X) <= 2 && Math.Abs(ny - avoid.Y) <= 2)
						{
							tentativeG += 40;
						}

						if (!gScore.TryGetValue(next, out int oldG) || tentativeG < oldG)
						{
							gScore[next] = tentativeG;
							cameFrom[next] = current;
							bottomAt[next] = nextBottom;
							openNodes.Add(next);
							int h = (Math.Abs(nx - goalTile.X) + Math.Abs(ny - goalTile.Y)) * 3 / 2;
							open.Enqueue(next, tentativeG + h);
						}
					}

					// 3. Completed village house street bypass when stepping into a completed house wall.
					if (!steppedDirectly && allowDoorsAndHouseBypass
						&& TryFindVillageHouseBypass(nx, current.Y, dir, out Point bypassTile, out Vector2 bypassBottom)
						&& !closed.Contains(bypassTile))
					{
						int tentativeG = curG + ForestHouse.Width + 1;
						if (!gScore.TryGetValue(bypassTile, out int oldG) || tentativeG < oldG)
						{
							gScore[bypassTile] = tentativeG;
							cameFrom[bypassTile] = current;
							bottomAt[bypassTile] = bypassBottom;
							openNodes.Add(bypassTile);
							int h = (Math.Abs(bypassTile.X - goalTile.X) + Math.Abs(bypassTile.Y - goalTile.Y)) * 3 / 2;
							open.Enqueue(bypassTile, tentativeG + h);
						}
					}
				}

				// 2. Pure vertical platform climb / drop in the same column.
				for (int dy = -4; dy <= -1; dy++)
				{
					int ny = current.Y + dy;
					Point next = new(current.X, ny);
					if (ny < 20 || closed.Contains(next) || !IsPlatformTile(current.X, ny)
						|| !ResidentPhysics.TryStandOn(current.X, ny, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
							allowPlatforms: true, out Vector2 upBottom)
						|| !HasVerticalDropClearance(curBottom.X, upBottom.Y, curBottom.Y))
					{
						continue;
					}

					int tentativeG = curG + 1 - dy;
					if (avoidNearTile is Point avoid && Math.Abs(current.X - avoid.X) <= 2 && Math.Abs(ny - avoid.Y) <= 2)
					{
						tentativeG += 40;
					}

					if (!gScore.TryGetValue(next, out int oldG) || tentativeG < oldG)
					{
						gScore[next] = tentativeG;
						cameFrom[next] = current;
						bottomAt[next] = upBottom;
						openNodes.Add(next);
						int h = (Math.Abs(current.X - goalTile.X) + Math.Abs(ny - goalTile.Y)) * 3 / 2;
						open.Enqueue(next, tentativeG + h);
					}
				}

				if (IsPlatformTile(current.X, current.Y))
				{
					for (int dy = 1; dy <= 8; dy++)
					{
						int ny = current.Y + dy;
						Point next = new(current.X, ny);
						if (ny >= Main.maxTilesY - 40 || closed.Contains(next)
							|| !ResidentPhysics.TryStandOn(current.X, ny, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
								allowPlatforms: true, out Vector2 downBottom)
							|| !HasVerticalDropClearance(curBottom.X, curBottom.Y, downBottom.Y))
						{
							continue;
						}

						int tentativeG = curG + 1 + dy;
						if (avoidNearTile is Point avoid && Math.Abs(current.X - avoid.X) <= 2 && Math.Abs(ny - avoid.Y) <= 2)
						{
							tentativeG += 40;
						}

						if (!gScore.TryGetValue(next, out int oldG) || tentativeG < oldG)
						{
							gScore[next] = tentativeG;
							cameFrom[next] = current;
							bottomAt[next] = downBottom;
							openNodes.Add(next);
							int h = (Math.Abs(current.X - goalTile.X) + Math.Abs(ny - goalTile.Y)) * 3 / 2;
							open.Enqueue(next, tentativeG + h);
						}
					}
				}
			}

			if (allowPartialOnExhausted && openNodes.Count > 0)
			{
				Point bestFrontier = startTile;
				int bestFrontierDistSq = int.MaxValue;
				int bestFrontierG = int.MaxValue;
				foreach (Point frontier in openNodes)
				{
					int fDistSq = TileDistSq(frontier, goalTile);
					int fG = gScore[frontier];
					if (fDistSq < bestFrontierDistSq || (fDistSq == bestFrontierDistSq && fG < bestFrontierG))
					{
						bestFrontierDistSq = fDistSq;
						bestFrontierG = fG;
						bestFrontier = frontier;
					}
				}

				if (bestFrontier != startTile)
				{
					return ReconstructWalkableRoute(cameFrom, bottomAt, bestFrontier, startTile);
				}
			}

			return null;
		}
		finally
		{
			ClearAStarWorkspaces();
			if (allowDoorsAndHouseBypass)
			{
				Main.tileSolid[TileID.ClosedDoor] = prevClosedDoorSolid;
				Main.tileSolid[TileID.TallGateClosed] = prevTallGateSolid;
			}
		}
	}

	private static List<Vector2> ReconstructWalkableRoute(Dictionary<Point, Point> cameFrom,
		Dictionary<Point, Vector2> bottomAt, Point endNode, Point startNode)
	{
		var path = new List<Vector2>();
		Point node = endNode;
		while (node != startNode)
		{
			path.Add(bottomAt[node]);
			if (!cameFrom.TryGetValue(node, out node))
			{
				break;
			}
		}

		path.Reverse();
		return path;
	}

	private static bool TryFindNearestStandingTile(Vector2 bottom, out Point tile, out Vector2 resolvedBottom)
	{
		int baseX = (int)(bottom.X / 16f);
		int baseY = (int)MathF.Round(bottom.Y / 16f);
		ReadOnlySpan<int> dxOffsets = [0, -1, 1, -2, 2];
		ReadOnlySpan<int> dyOffsets = [0, 1, -1, 2, -2, 3, 4, 5, 6, -3];
		foreach (int dx in dxOffsets)
		{
			foreach (int dy in dyOffsets)
			{
				int tx = baseX + dx;
				int ty = baseY + dy;
				if (WorldGen.InWorld(tx, ty, 8)
					&& ResidentPhysics.TryStandOn(tx, ty, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
						allowPlatforms: true, out resolvedBottom))
				{
					tile = new Point(tx, ty);
					return true;
				}
			}
		}

		tile = default;
		resolvedBottom = default;
		return false;
	}

	private static bool IsPlatformTile(int x, int y)
	{
		if (!WorldGen.InWorld(x, y, 4))
		{
			return false;
		}

		Tile tile = Main.tile[x, y];
		return tile.HasUnactuatedTile
			&& (TileID.Sets.Platforms[tile.TileType] || (Main.tileSolidTop[tile.TileType] && tile.TileFrameY == 0));
	}

	private static bool HasVerticalDropClearance(float footX, float topBottomY, float lowBottomY)
	{
		float startY = MathF.Min(topBottomY, lowBottomY);
		float endY = MathF.Max(topBottomY, lowBottomY);
		float leftX = footX - VillageResident.HitboxWidth / 2f;
		int colX = (int)(footX / 16f);
		for (float y = startY; y <= endY; y += 16f)
		{
			if (!ResidentPhysics.HasClearance(new Vector2(leftX, y - VillageResident.HitboxHeight),
				VillageResident.HitboxWidth, VillageResident.HitboxHeight))
			{
				return false;
			}

			int tileY = (int)MathF.Round(y / 16f) - 1;
			if (WorldGen.InWorld(colX, tileY, 4) && Main.tile[colX, tileY].LiquidAmount != 0
				&& Main.tile[colX, tileY].LiquidType != LiquidID.Water)
			{
				return false;
			}
		}

		return ResidentPhysics.HasClearance(new Vector2(leftX, endY - VillageResident.HitboxHeight),
			VillageResident.HitboxWidth, VillageResident.HitboxHeight);
	}

	private static int TileDistSq(Point a, Point b)
	{
		int dx = a.X - b.X;
		int dy = a.Y - b.Y;
		return dx * dx + dy * dy;
	}

	private bool TryFindVillageHouseBypass(int nextTileX, int curTileY, int direction, out Point bypassTile, out Vector2 bypassBottom)
	{
		foreach (Village village in villages)
		{
			if (village.IsRuined)
			{
				continue;
			}

			foreach (Household h in village.Households)
			{
				if (h.Stage != HouseStage.Complete)
				{
					continue;
				}

				Rectangle houseBox = new(h.Origin.X, h.Origin.Y, ForestHouse.Width, ForestHouse.Height);
				if (!houseBox.Contains(nextTileX, curTileY - 1) && !houseBox.Contains(nextTileX, curTileY))
				{
					continue;
				}

				int farX = direction > 0 ? h.Origin.X + ForestHouse.Width : h.Origin.X - 1;
				if (FindWorkPosition(h.Origin, farX, farX, direction) is Vector2 farBottom)
				{
					bypassBottom = farBottom;
					bypassTile = new Point((int)(farBottom.X / 16f), (int)MathF.Round(farBottom.Y / 16f));
					return true;
				}
			}
		}

		bypassTile = default;
		bypassBottom = default;
		return false;
	}

	private void RefreshActiveHouseholdActors()
	{
		activeActorsByHousehold.Clear();
		activeActorsBuildTick = Main.GameUpdateCount;
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (npc.ModNPC is VillageResident actor && !actor.IsWild
				&& actor.VillageId > 0 && actor.HouseholdId > 0)
			{
				activeActorsByHousehold[(actor.VillageId, actor.HouseholdId)] = actor;
			}
		}
	}

	private VillageResident? FindOrphanedHouseholdActor(int villageId, int householdId)
	{
		if (activeActorsBuildTick == Main.GameUpdateCount)
		{
			if (activeActorsByHousehold.TryGetValue((villageId, householdId), out VillageResident? actor))
			{
				NPC npc = actor.NPC;
				if (npc.active && npc.ModNPC == actor && Main.npc[npc.whoAmI] == npc)
				{
					return actor;
				}
			}

			return null;
		}

		return FindExistingHouseholdActor(villageId, householdId);
	}

	private static VillageResident? FindExistingHouseholdActor(int villageId, int householdId)
	{
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (npc.ModNPC is VillageResident actor && !actor.IsWild
				&& actor.VillageId == villageId && actor.HouseholdId == householdId)
			{
				return actor;
			}
		}

		return null;
	}

	private void UpdateResident(Village village, Household household, bool villageAtWar, bool nightThreat = false)
	{
		NPC? resident = household.GetResident();
		if (resident is null && FindOrphanedHouseholdActor(village.Id, household.Id) is VillageResident orphaned)
		{
			household.Actor = orphaned;
			resident = orphaned.NPC;
		}

		if (household.Revoked)
		{
			if (resident is null)
			{
				return;
			}

			const int despawnRange = 96 * 16;
			bool nearPlayer = false;
			foreach (Player player in Main.ActivePlayers)
			{
				if (!player.dead && Vector2.DistanceSquared(player.Center, resident.Center) <= despawnRange * despawnRange)
				{
					nearPlayer = true;
					break;
				}
			}

			if (!nearPlayer)
			{
				DeactivateResident(household, resident);
				return;
			}

			if (resident.ai[3] != 0)
			{
				resident.ai[3] = 0;
				resident.netUpdate = true;
			}

			Rectangle revokedTiles = village.Territory;
			Rectangle revokedPixels = new(revokedTiles.X * 16, revokedTiles.Y * 16,
				revokedTiles.Width * 16, revokedTiles.Height * 16);
			household.Actor!.SetIdentity(village.Id, household.Id, household.ResidentStyle, household.VisualSeed, village.IsTown);
			household.Actor!.SetMarchTarget(null);
			household.Actor!.SetWork(household.Role, null, revokedPixels);
			return;
		}

		if (resident is null && household.RespawnTicks > 0)
		{
			return;
		}

		Point origin = household.Origin;
		Point defaultHomeTile = origin + ForestHouse.Home;
		Vector2 defaultHome = new(defaultHomeTile.X * 16 + 8, defaultHomeTile.Y * 16);

		bool marchingSoldier = villageAtWar && household.Occupied && household.Stage == HouseStage.Complete
			&& household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier;
		Vector2? marchTarget = marchingSoldier ? FindExpeditionTarget(village) : null;
		int range = (resident is null ? 72 : 96) * 16;
		bool nearby = false;
		if (marchingSoldier && marchTarget.HasValue)
		{
			if (resident is not null)
			{
				household.MarchPosition = resident.Bottom;
			}
			else
			{
				household.MarchPosition ??= GetInitialMarchPosition(origin, marchTarget.Value);
			}

			Vector2 marchCenter = resident?.Center
				?? (household.MarchPosition.Value - new Vector2(0f, VillageResident.HitboxHeight / 2f));
			foreach (Player player in Main.ActivePlayers)
			{
				if (!player.dead && Vector2.DistanceSquared(player.Center, marchCenter) <= range * range)
				{
					nearby = true;
					break;
				}
			}

			if (!nearby)
			{
				if (resident is not null)
				{
					household.MarchPosition = resident.Bottom;
					DeactivateResident(household, resident);
				}

				return;
			}
		}
		else
		{
			foreach (Player player in Main.ActivePlayers)
			{
				if (!player.dead && (Vector2.DistanceSquared(player.Center, defaultHome) <= range * range
					|| resident is not null && Vector2.DistanceSquared(player.Center, resident.Center) <= range * range))
				{
					nearby = true;
					break;
				}
			}

			if (!nearby)
			{
				DeactivateResident(household, resident);
				return;
			}
		}

		Vector2? indoorHome = GetCachedIndoorHomePosition(household);
		Vector2 home = indoorHome ?? defaultHome;

		Vector2? work = Main.dayTime && !villageAtWar ? household.WorkTarget : null;
		bool workingAtHome = work is Vector2 target && new Rectangle(origin.X, origin.Y, ForestHouse.Width, ForestHouse.Height)
			.Contains((int)(target.X / 16), (int)(target.Y / 16));
		bool hasThreat = nightThreat || (!Main.dayTime && !villageAtWar && GetOrRefreshNightThreat(village));
		// Daytime: Soldiers patrol, Hunters hunt, workers do outdoor tasks.
		// Nightfall / Night: all residents return indoors unless Revenge Day OR a threat enters territory (Soldiers sally out).
		bool working = (Main.dayTime && household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier)
			|| (villageAtWar && (household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter))
			|| (hasThreat && household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier)
			|| (!villageAtWar && Main.dayTime && (household.Role == ResidentRole.Hunter || (work.HasValue && !workingAtHome)));
		if (indoorHome.HasValue && (resident is null || household.PendingNightReturn
			|| Main.GameUpdateCount < household.LastHabitableCheckTick
			|| Main.GameUpdateCount - household.LastHabitableCheckTick >= 180))
		{
			household.CachedHabitable = ForestHouse.IsHabitable(origin);
			household.LastHabitableCheckTick = Main.GameUpdateCount;
		}

		bool usableHome = indoorHome.HasValue && household.CachedHabitable;
		bool housed = !working && usableHome;
		int workLeft = origin.X - ForestHouse.WorkAreaWidth + 1;
		int workRight = origin.X - 1;
		bool rightExit = false;
		Vector2? destination;
		bool leftBlocked = IsDoorwayBlocked(origin, ForestHouse.LeftDoorX);
		bool rightBlocked = IsDoorwayBlocked(origin, ForestHouse.RightDoorX);
		if (housed)
		{
			destination = home;
		}
		else if (IsLivelihood(household.Role) && work is Vector2 rightSideTarget
			&& rightSideTarget.X >= (origin.X + ForestHouse.Width) * 16
			&& !rightBlocked
			&& FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + 2, outwardDirection: 1) is Vector2 rightWork)
		{
			workLeft = origin.X + ForestHouse.Width;
			workRight = origin.X + ForestHouse.Width + 2;
			rightExit = true;
			destination = rightWork;
		}
		else
		{
			destination = !leftBlocked
				? FindWorkPosition(origin, origin.X - ForestHouse.WorkAreaWidth, workRight, outwardDirection: -1)
				: null;
			if (destination is null && !rightBlocked
				&& FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + ForestHouse.WorkAreaWidth - 1, outwardDirection: 1) is Vector2 altRight)
			{
				workLeft = origin.X + ForestHouse.Width;
				workRight = origin.X + ForestHouse.Width + ForestHouse.WorkAreaWidth - 1;
				rightExit = true;
				destination = altRight;
			}
		}

		Rectangle tiles = village.Territory;
		int lowestY = working
			? household.Role == ResidentRole.Hunter && Main.dayTime
				? Math.Min(Main.maxTilesY - 40, tiles.Bottom + VillageResident.HunterExtraDepthTiles)
				: marchingSoldier
					? Main.maxTilesY - 40
					: tiles.Bottom
			: origin.Y + ForestHouse.Height + ForestHouse.FoundationDepth;
		bool keepingCurrentPosition = false;
		if (marchingSoldier && resident is not null && resident.ai[3] == 0 && HasResidentClearance(resident.Bottom))
		{
			destination = resident.Bottom;
			keepingCurrentPosition = true;
		}
		else if (marchingSoldier && resident is null && household.MarchPosition is Vector2 marchSpawn
			&& HasResidentClearance(marchSpawn))
		{
			destination = marchSpawn;
			keepingCurrentPosition = true;
		}
		else if (destination is null && !housed)
		{
			if (resident is not null && resident.ai[3] == 0 && HasResidentClearance(resident.Bottom)
				&& resident.Bottom.Y < lowestY * 16)
			{
				destination = resident.Bottom;
				keepingCurrentPosition = true;
			}
			else if (usableHome)
			{
				housed = true;
				destination = home;
			}
		}

		if (destination is not Vector2 position)
		{
			DeactivateResident(household, resident);
			return;
		}

		int homeState = housed ? 1 : 0;
		float patrolLeft = housed ? (origin.X + 2) * 16 + 8 : workLeft * 16 + 8;
		float patrolRight = housed ? (origin.X + ForestHouse.Width - 3) * 16 + 8 : workRight * 16 + 8;
		if (!housed && (position.X < patrolLeft || position.X > patrolRight))
		{
			patrolLeft = position.X - 8f;
			patrolRight = position.X + 8f;
		}

		if (resident is null)
		{
			household.PendingNightReturn = false;
			int initialDir = marchTarget is Vector2 mt && mt.X < position.X ? -1 : 1;
			int index = NPC.NewNPC(new EntitySource_Misc("NaturalVillages"), (int)position.X, (int)position.Y,
				ModContent.NPCType<VillageResident>(), ai0: patrolLeft, ai1: patrolRight, ai2: initialDir, ai3: homeState);
			if (index < 0 || index >= Main.maxNPCs || Main.npc[index].ModNPC is not VillageResident actor)
			{
				return;
			}

			household.Actor = actor;
			resident = actor.NPC;
			NotifyActiveResident();
		}
		else
		{
			Rectangle housePixels = new(origin.X * 16, origin.Y * 16, ForestHouse.Width * 16, ForestHouse.Height * 16);
			bool outsideHouse = housed && !housePixels.Contains((int)resident.Center.X, (int)resident.Center.Y);
			bool blockedByOwnHouse = !housed && !marchingSoldier && household.Role != ResidentRole.Hunter && (rightExit
				? resident.Center.X < origin.X * 16
				: IsLivelihood(household.Role) && resident.Center.X >= (origin.X + ForestHouse.Width) * 16);
			bool nightReset = household.PendingNightReturn && housed;
			household.PendingNightReturn = false;
			if (nightReset || resident.ai[3] != homeState || outsideHouse || blockedByOwnHouse || !HasResidentClearance(resident.Bottom)
				|| (!housed && !marchingSoldier && resident.Bottom.Y >= lowestY * 16))
			{
				resident.Bottom = position;
				resident.velocity = Vector2.Zero;
				if (!keepingCurrentPosition)
				{
					resident.ai[0] = patrolLeft;
					resident.ai[1] = patrolRight;
				}
				resident.ai[3] = homeState;
				household.Actor!.OnRepositioned();
				resident.netUpdate = true;
			}
			else if (!keepingCurrentPosition
				&& !(household.Role == ResidentRole.Hunter && !housed && household.Actor is { IsHuntRoamActive: true })
				&& (resident.ai[0] != patrolLeft || resident.ai[1] != patrolRight))
			{
				resident.ai[0] = patrolLeft;
				resident.ai[1] = patrolRight;
				resident.netUpdate = true;
			}
		}

		Vector2? activeMarchTarget = null;
		if (marchingSoldier && marchTarget.HasValue)
		{
			household.MarchPosition = resident.Bottom;
			activeMarchTarget = ResolveLiveMarchWaypoint(household, resident.Bottom, marchTarget.Value, advanceStallTimer: false);
		}

		Rectangle pixels = new(tiles.X * 16, tiles.Y * 16, tiles.Width * 16, tiles.Height * 16);
		Vector2? activeWork = housed == workingAtHome ? work : null;
		if (IsLivelihood(household.Role) && !housed && !rightExit
			&& activeWork is Vector2 rightSideWork && rightSideWork.X >= (origin.X + ForestHouse.Width) * 16)
		{
			activeWork = null;
		}

		household.Actor!.SetIdentity(village.Id, household.Id, household.ResidentStyle, household.VisualSeed, village.IsTown);
		household.Actor!.SetMarchTarget(activeMarchTarget);
		household.Actor!.SetWork(household.Role, activeWork, pixels);
	}

	private static bool IsDoorwayBlocked(Point origin, int localX)
	{
		int wx = origin.X + localX;
		for (int dy = 0; dy < 3; dy++)
		{
			Tile t = Main.tile[wx, origin.Y + ForestHouse.DoorTop + dy];
			if (t.HasUnactuatedTile && t.TileType != TileID.ClosedDoor && WorldGen.SolidOrSlopedTile(t))
			{
				return true;
			}
		}

		return false;
	}

	private static bool GetOrRefreshNightThreat(Village village)
	{
		if (village.LastNightThreatTick != Main.GameUpdateCount)
		{
			village.CachedNightThreat = HasNightThreatInTerritory(village);
			village.LastNightThreatTick = Main.GameUpdateCount;
		}

		return village.CachedNightThreat;
	}

	private static bool HasNightThreatInTerritory(Village village)
	{
		Rectangle tiles = village.Territory;
		Rectangle pixels = new(tiles.X * 16, tiles.Y * 16, tiles.Width * 16, tiles.Height * 16);
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (!pixels.Contains((int)npc.Center.X, (int)npc.Center.Y))
			{
				continue;
			}

			if (VillageRaidGlobalNPC.CanMonsterDamageResident(npc))
			{
				return true;
			}

			if (npc.ModNPC is VillageResident other && other.VillageId > 0 && other.VillageId != village.Id
				&& AreVillagesHostile(village.Id, other.VillageId))
			{
				return true;
			}
		}

		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && !player.ghost && IsHostileToPlayer(village.Id, player)
				&& pixels.Contains((int)player.Center.X, (int)player.Center.Y))
			{
				return true;
			}
		}

		return false;
	}

	private static void DeactivateResident(Household household, NPC? resident)
	{
		household.Actor = null;
		if (resident is null)
		{
			return;
		}

		resident.active = false;
		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendData(MessageID.SyncNPC, number: resident.whoAmI);
		}
	}

	private static Vector2? FindWorkPosition(Point origin, int left, int right, int outwardDirection)
	{
		int firstY = Math.Max(10, origin.Y + ForestHouse.Height - 3);
		int lastY = Math.Min(Main.maxTilesY - 10, origin.Y + ForestHouse.Height + ForestHouse.FoundationDepth + 2);
		int floorY = Math.Clamp(origin.Y + ForestHouse.Height - 1, firstY, lastY);
		for (int x = outwardDirection < 0 ? right : left;
			outwardDirection < 0 ? x >= left : x <= right;
			x += outwardDirection)
		{
			if (FindStandingInColumn(x, floorY, firstY, lastY) is Vector2 bottom)
			{
				return bottom;
			}
		}

		for (int distance = 1; distance <= 6; distance++)
		{
			int x = outwardDirection < 0 ? left - distance : right + distance;
			if (FindStandingInColumn(x, floorY, firstY, lastY) is Vector2 bottom)
			{
				return bottom;
			}
		}

		return null;
	}

	private static Vector2? FindStandingInColumn(int x, int floorY, int firstY, int lastY)
	{
		for (int y = floorY; y <= lastY; y++)
		{
			if (ResidentPhysics.TryStandOn(x, y, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
				allowPlatforms: true, out Vector2 bottom))
			{
				return bottom;
			}
		}

		for (int y = floorY - 1; y >= firstY; y--)
		{
			if (ResidentPhysics.TryStandOn(x, y, VillageResident.HitboxWidth, VillageResident.HitboxHeight,
				allowPlatforms: true, out Vector2 bottom))
			{
				return bottom;
			}
		}

		return null;
	}

	private static bool HasResidentClearance(Vector2 bottom)
	{
		Vector2 topLeft = new(bottom.X - VillageResident.HitboxWidth / 2f, bottom.Y - VillageResident.HitboxHeight);
		return ResidentPhysics.HasClearance(topLeft, VillageResident.HitboxWidth, VillageResident.HitboxHeight);
	}

	private static bool IsHomeUsable(Point origin) =>
		ForestHouse.FindIndoorHomePosition(origin, VillageResident.HitboxWidth, VillageResident.HitboxHeight).HasValue
		&& ForestHouse.IsHabitable(origin);

	private static bool FilterMoveTownNpcWithBanner(On_WorldGen.orig_MoveTownNPC original, int x, int y, int n)
	{
		if (!CheckingVillageHouse && WorldGen.StartRoomCheck(x, y) && HasVillageBannerInCheckedRoom())
		{
			ModContent.GetInstance<VillageSystem>().BroadcastMessage("Mods.NaturalVillages.Messages.HousingClaimedByBanner", new Color(255, 240, 20));
			return false;
		}

		return original(x, y, n);
	}

	private static void FilterScoreRoomWithBanner(On_WorldGen.orig_ScoreRoom original, int ignoreNPC,
		int npcTypeAskingToScoreRoom)
	{
		if (!CheckingVillageHouse && HasVillageBannerInCheckedRoom())
		{
			WorldGen.hiScore = 0;
			return;
		}

		original(ignoreNPC, npcTypeAskingToScoreRoom);
	}

	private static int IgnoreEvilBiomeForVillageHouse(On_WorldGen.orig_GetTileTypeCountByCategory original,
		int[] tileTypeCounts, TileScanGroup group)
	{
		if (CheckingVillageHouse && group == TileScanGroup.TotalGoodEvil)
		{
			return 0;
		}

		return original(tileTypeCounts, group);
	}

	private static void TrackProtectedStructure(On_StructureMap.orig_AddProtectedStructure original,
		StructureMap self, Rectangle area, int padding)
	{
		original(self, area, padding);
		if (!addingOwnVillageStructure && ReferenceEquals(self, GenVars.structures))
		{
			Rectangle padded = new(area.X - padding, area.Y - padding, area.Width + padding * 2, area.Height + padding * 2);
			ModContent.GetInstance<VillageSystem>().AddProtectedStructureRecord(padded);
		}
	}

	private static void TrackStructureMapReset(On_StructureMap.orig_Reset original, StructureMap self)
	{
		original(self);
		if (ReferenceEquals(self, GenVars.structures) && WorldGen.generatingWorld)
		{
			VillageSystem system = ModContent.GetInstance<VillageSystem>();
			system.protectedStructures.Clear();
			system.protectedStructureSet.Clear();
			system.ownVillageStructures.Clear();
			system.lastExternalStructuresRef = null;
			system.lastExternalStructureCount = 0;
			system.lastProtectedListCount = 0;
		}
	}

	private static void TrackTileManipulationPlayer(On_MessageBuffer.orig_GetData original, MessageBuffer self,
		int start, int length, out int messageType)
	{
		if (Main.netMode == NetmodeID.Server && start >= 0 && start < self.readBuffer.Length
			&& self.readBuffer[start] == MessageID.TileManipulation)
		{
			int previousPlayer = activeTilePlayer;
			activeTilePlayer = self.whoAmI;
			try
			{
				original(self, start, length, out messageType);
			}
			finally
			{
				activeTilePlayer = previousPlayer;
			}

			return;
		}

		original(self, start, length, out messageType);
	}

	private static void ProtectBannerCeilingActuation(On_Wiring.orig_DeActive original, int i, int j)
	{
		if (VillageBannerAnchorGuard.IsBannerCeilingAnchor(i, j))
		{
			return;
		}

		original(i, j);
	}

	private static void ProtectVillageBannerKillTile(On_WorldGen.orig_KillTile original, int i, int j,
		bool fail, bool effectOnly, bool noItem)
	{
		if (!fail && !effectOnly && WorldGen.InWorld(i, j, 1))
		{
			Tile tile = Main.tile[i, j];
			if (tile.HasTile)
			{
				int bannerType = ModContent.TileType<VillageBanner>();
				bool blockedBanner = tile.TileType == bannerType && !CanCurrentActorBreakBanner(i, j, notify: true);
				bool blockedAnchor = !blockedBanner && tile.TileType != bannerType
					&& VillageBannerAnchorGuard.IsBannerCeilingAnchor(i, j)
					&& !CanCurrentActorBreakBanner(i, j + 1, notify: true);
				if (blockedBanner || blockedAnchor)
				{
					if (Main.netMode == NetmodeID.Server && activeTilePlayer >= 0
						&& activeTilePlayer < Netplay.Clients.Length && Netplay.Clients[activeTilePlayer].IsActive)
					{
						NetMessage.SendTileSquare(activeTilePlayer, i, j, 1, 4);
					}

					return;
				}
			}
		}

		original(i, j, fail, effectOnly, noItem);
	}

	private enum CareerTrack
	{
		Ordinary,
		Livelihood,
		Combat,
		Special,
	}

	private sealed class WildMigrant(Point tilePosition, VillageBiome biome, byte visualSeed, bool isPioneer, int direction, int lastRollDay = -1)
	{
		internal Point TilePosition = tilePosition;
		internal VillageBiome Biome { get; } = biome;
		internal byte VisualSeed { get; } = visualSeed;
		internal bool IsPioneer = isPioneer;
		internal int Direction = direction;
		internal int LastRollDay = lastRollDay;
		internal List<Vector2>? RouteWaypoints;
		internal int RouteIndex;
		internal WildResident? Actor;

		internal NPC? GetNpc()
		{
			if (Actor is not WildResident actor)
			{
				return null;
			}

			NPC npc = actor.NPC;
			return npc.active && npc.ModNPC == actor && Main.npc[npc.whoAmI] == npc ? npc : null;
		}
	}

	private sealed class Village(int id, VillageBiome biome)
	{
		internal int Id { get; } = id;
		internal VillageBiome Biome { get; } = biome;
		internal bool Underground => VillageBiomeCatalog.IsUndergroundLayer(Biome);
		internal bool IsTown;
		internal int TownFortStage;
		internal int FortRetryTicks;
		internal bool IsRuined;
		internal List<Household> Households { get; } = [];
		internal HashSet<string> HostilePlayers { get; } = new(StringComparer.OrdinalIgnoreCase);
		internal HashSet<int> HostileVillages { get; } = [];
		internal Rectangle Bounds;
		internal int Occupied;
		internal int ListIndex = -1;
		internal ulong LastNightThreatTick = ulong.MaxValue;
		internal bool CachedNightThreat;

		internal Rectangle Territory
		{
			get
			{
				if (IsRuined)
				{
					return Rectangle.Empty;
				}

				Rectangle territory = Bounds;
				territory.Inflate(32, 16);
				return territory;
			}
		}
	}

	private sealed class Household(int id, Point origin, VillageBiome primaryBiome, VillageBiome accentBiome, byte visualSeed)
	{
		internal int Id { get; } = id;
		internal Point Origin { get; set; } = origin;
		internal VillageBiome PrimaryBiome { get; } = primaryBiome;
		internal VillageBiome AccentBiome { get; set; } = accentBiome;
		internal VillageBiome ResidentStyle = accentBiome;
		internal byte VisualSeed = visualSeed;
		internal HouseStage Stage;
		internal bool Occupied;
		internal bool Revoked;
		internal bool ConnectorBuilt;
		internal bool AllowCompactClear;
		internal int ConnectorRetryTicks;
		internal int ConnectorFailCount;
		internal double TimeRemaining = FirstStageDelay;
		internal int RespawnTicks;
		internal int RespawnDay = -1;
		internal bool PendingNightReturn;
		internal ResidentRole Role;
		internal int LastWorkDay = -1;
		internal int WorkRetryTicks;
		internal TagCompound WorkData = [];
		internal Vector2? WorkTarget;
		internal Vector2? MarchPosition;
		internal List<Vector2>? MarchWaypoints;
		internal int MarchWaypointIndex;
		internal Point MarchGoalTile;
		internal int MarchRepathCooldown;
		internal int MarchStallTicks;
		internal Vector2 MarchLastProgressPos;
		internal Point? MarchAvoidTile;
		internal bool MarchUnreachable;
		internal bool CachedHabitable;
		internal ulong LastHabitableCheckTick;
		internal Point CachedIndoorOrigin;
		internal Vector2? CachedIndoorBottom;
		internal bool HasCachedIndoorBottom;
		internal VillageResident? Actor;

		internal NPC? GetResident()
		{
			if (Actor is not VillageResident actor)
			{
				return null;
			}

			NPC npc = actor.NPC;
			return npc.active && npc.ModNPC == actor && Main.npc[npc.whoAmI] == npc ? npc : null;
		}
	}
}
