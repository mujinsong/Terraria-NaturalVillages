using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using NaturalVillages.Content.NPCs;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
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
	private const int GrowthChecks = 4;

	private static int autoTownNpcSpawnDepth;
	private static int quickFindHomeDepth;
	private readonly List<Village> villages = [];
	private readonly List<Rectangle> plots = [];
	private bool surveyedForest;
	private bool surveyedCave;
	private bool wasDay;
	private int gameDay;
	private int growthChecksToday;

	public override void Load()
	{
		On_WorldGen.TrySpawningTownNPC += TrackAutoTownNpcSpawn;
		On_WorldGen.QuickFindHome += TrackQuickFindHome;
		On_WorldGen.ScoreRoom += FilterQuickFindHomeRoomScore;
		On_WorldGen.IsThereASpawnablePrioritizedTownNPC += FilterAutoTownNpcSpawnCandidate;
	}

	public override void Unload()
	{
		On_WorldGen.TrySpawningTownNPC -= TrackAutoTownNpcSpawn;
		On_WorldGen.QuickFindHome -= TrackQuickFindHome;
		On_WorldGen.ScoreRoom -= FilterQuickFindHomeRoomScore;
		On_WorldGen.IsThereASpawnablePrioritizedTownNPC -= FilterAutoTownNpcSpawnCandidate;
		autoTownNpcSpawnDepth = 0;
		quickFindHomeDepth = 0;
	}

	public override void OnWorldLoad() => Reset();

	public override void OnWorldUnload() => Reset();

	public override void PostWorldGen()
	{
		SurveyForest(GenVars.structures);
		SurveyCave(GenVars.structures);
	}

	public override void PostWorldLoad()
	{
		// Old worlds recorded a forest survey only when a valid plot was found.
		var world = Main.ActiveWorldFileData;
		if (!surveyedForest && world.WorldGenModsRecorded && world.TryGetModVersionGeneratedWith(Mod.Name, out _))
		{
			surveyedForest = true;
		}

		if (!surveyedForest)
		{
			SurveyForest(null);
		}

		if (!surveyedCave)
		{
			SurveyCave(null);
		}

		wasDay = Main.dayTime;
	}

	public override void PostUpdateWorld()
	{
		if (Main.dayTime && !wasDay)
		{
			gameDay++;
			growthChecksToday = 0;
			foreach (Village village in villages)
			{
				foreach (Household household in village.Households)
				{
					household.WorkRetryTicks = 0;
				}
			}
		}

		wasDay = Main.dayTime;
		bool refreshResidents = Main.GameUpdateCount % 30 == 0;
		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				if (household.Stage != HouseStage.Complete)
				{
					UpdateConstruction(village, household);
				}
				else if (!household.Occupied && refreshResidents)
				{
					TryOccupy(village, household);
				}
				else if (household.Occupied && Main.dayTime && IsLivelihood(household.Role) && household.LastWorkDay < gameDay)
				{
					if (household.WorkRetryTicks > 0)
					{
						household.WorkRetryTicks--;
					}
					else
					{
						household.WorkTarget = VillageLivelihood.TryWork(household.Role, household.Origin,
							village.Underground, village.Territory, plots, household.WorkData, out bool completed);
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

				if (refreshResidents)
				{
					UpdateResident(village, household);
				}
			}
		}

		// Make the four independent roll opportunities available across the daylight hours.
		while (Main.dayTime && growthChecksToday < GrowthChecks && Main.time >= growthChecksToday * 13_500)
		{
			growthChecksToday++;
			if (Main.rand.NextBool())
			{
				TryRecruitHousehold();
			}
		}
	}

	public override void SaveWorldData(TagCompound tag)
	{
		tag["SurveyedDuringGeneration"] = surveyedForest;
		tag["SurveyedCave"] = surveyedCave;
		tag["GameDay"] = gameDay;
		tag["GrowthChecks"] = growthChecksToday;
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
					["Stage"] = (int)household.Stage,
					["Occupied"] = household.Occupied,
					["TimeRemaining"] = household.TimeRemaining,
					["Role"] = (int)household.Role,
					["LastWorkDay"] = household.LastWorkDay,
					["Work"] = household.WorkData,
				};
				if (household.WorkTarget is Vector2 target)
				{
					data["WorkX"] = target.X;
					data["WorkY"] = target.Y;
				}

				residents.Add(data);
			}

			savedVillages.Add(new TagCompound
			{
				["Id"] = village.Id,
				["Underground"] = village.Underground,
				["Households"] = residents,
			});
		}

		tag["Villages"] = savedVillages;
	}

	public override void LoadWorldData(TagCompound tag)
	{
		Reset();
		surveyedForest = tag.GetBool("SurveyedDuringGeneration");
		surveyedCave = tag.GetBool("SurveyedCave");
		gameDay = Math.Max(0, tag.GetInt("GameDay"));
		growthChecksToday = Math.Clamp(tag.GetInt("GrowthChecks"), 0, GrowthChecks);

		if (!tag.ContainsKey("Villages"))
		{
			LoadVillage(ForestVillageId, underground: false, [tag]);
			return;
		}

		foreach (TagCompound data in tag.GetList<TagCompound>("Villages"))
		{
			bool underground = data.GetBool("Underground");
			LoadVillage(underground ? CaveVillageId : ForestVillageId, underground, data.GetList<TagCompound>("Households"));
		}
	}

	private void LoadVillage(int id, bool underground, IList<TagCompound> residents)
	{
		Village village = new(id, underground);
		var usedIds = new HashSet<int>();
		foreach (TagCompound data in residents)
		{
			if (!data.ContainsKey("HouseX") || !data.ContainsKey("HouseY"))
			{
				continue;
			}

			Point origin = new(data.GetInt("HouseX"), data.GetInt("HouseY"));
			if (!WorldGen.InWorld(origin.X, origin.Y, 20) || !CanReserve(origin))
			{
				continue;
			}

			var stage = (HouseStage)Math.Clamp(data.GetInt("Stage"), (int)HouseStage.Frame, (int)HouseStage.Complete);
			bool occupied = stage == HouseStage.Complete && (!data.ContainsKey("Occupied") || data.GetBool("Occupied"));
			int storedRole = data.GetInt("Role");
			ResidentRole role = Enum.IsDefined((ResidentRole)storedRole) ? (ResidentRole)storedRole : ResidentRole.Ordinary;
			if (!occupied || !underground && role == ResidentRole.Miner)
			{
				role = ResidentRole.Ordinary;
			}

			int householdId = data.ContainsKey("Id") ? data.GetInt("Id") : 0;
			if (householdId <= 0 || !usedIds.Add(householdId))
			{
				householdId = NextHouseholdId(village);
				usedIds.Add(householdId);
			}

			float workX = data.GetFloat("WorkX");
			float workY = data.GetFloat("WorkY");
			double delay = data.GetDouble("TimeRemaining");
			Household household = new(householdId, origin)
			{
				Stage = stage,
				Occupied = occupied,
				TimeRemaining = double.IsFinite(delay) ? Math.Max(0, delay) : 0,
				Role = role,
				LastWorkDay = data.ContainsKey("LastWorkDay") ? data.GetInt("LastWorkDay") : -1,
				WorkData = data.GetCompound("Work"),
				WorkTarget = data.ContainsKey("WorkX") && data.ContainsKey("WorkY") && float.IsFinite(workX) && float.IsFinite(workY)
					? new Vector2(workX, workY) : null,
			};
			AddHousehold(village, household);
		}

		if (village.Households.Count != 0)
		{
			villages.Add(village);
			if (underground)
			{
				surveyedCave = true;
			}
			else
			{
				surveyedForest = true;
			}
		}
	}

	private void Reset()
	{
		villages.Clear();
		plots.Clear();
		surveyedForest = false;
		surveyedCave = false;
		gameDay = 0;
		growthChecksToday = 0;
		wasDay = false;
		autoTownNpcSpawnDepth = 0;
		quickFindHomeDepth = 0;
	}

	private void SurveyForest(StructureMap? structures)
	{
		surveyedForest = true;
		FoundVillage(ForestVillageId, underground: false, ForestHouse.FindSite(structures), structures);
	}

	private void SurveyCave(StructureMap? structures)
	{
		surveyedCave = true;
		FoundVillage(CaveVillageId, underground: true, ForestHouse.FindUndergroundSite(CanReserve, structures), structures);
	}

	private void FoundVillage(int id, bool underground, Point? site, StructureMap? structures)
	{
		if (site is not Point origin || !CanReserve(origin))
		{
			Mod.Logger.Info($"No safe {(underground ? "underground" : "forest")} village site found.");
			return;
		}

		structures?.AddProtectedStructure(ForestHouse.PlotBounds(origin), padding: 2);
		Village village = new(id, underground);
		AddHousehold(village, new Household(1, origin));
		villages.Add(village);
		Mod.Logger.Info($"Village {id} settled at ({origin.X}, {origin.Y}), underground={underground}.");
	}

	private bool CanReserve(Point origin)
	{
		Rectangle candidate = ForestHouse.PlotBounds(origin);
		candidate.Inflate(2, 2);
		foreach (Rectangle reserved in plots)
		{
			if (candidate.Intersects(reserved))
			{
				return false;
			}
		}

		return true;
	}

	private void AddHousehold(Village village, Household household)
	{
		Rectangle plot = ForestHouse.PlotBounds(household.Origin);
		plots.Add(plot);
		village.Bounds = village.Households.Count == 0 ? plot : Rectangle.Union(village.Bounds, plot);
		village.Households.Add(household);
		if (household.Occupied)
		{
			village.Occupied++;
		}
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
			if (village.Occupied != village.Households.Count)
			{
				continue;
			}

			var anchors = new Point[village.Households.Count];
			for (int h = 0; h < village.Households.Count; h++)
			{
				Point householdOrigin = village.Households[h].Origin;
				anchors[h] = new Point(householdOrigin.X + ForestHouse.Width / 2, householdOrigin.Y + ForestHouse.Height / 2);
			}

			if (ForestHouse.FindNewSite(anchors, village.Underground, CanReserve) is Point origin)
			{
				AddHousehold(village, new Household(NextHouseholdId(village), origin));
				Mod.Logger.Info($"Village {village.Id} reserved a new home at ({origin.X}, {origin.Y}).");
				return;
			}
		}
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
		if (!ForestHouse.CanAdvanceInSite(origin, household.Stage, village.Underground))
		{
			return;
		}

		bool completed = ForestHouse.BuildSiteStage(origin, household.Stage, village.Underground);
		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, origin.X, origin.Y, ForestHouse.Width, ForestHouse.Height + ForestHouse.FoundationDepth);
		}

		if (!completed)
		{
			return;
		}

		Mod.Logger.Info($"Village {village.Id} finished {household.Stage} at ({origin.X}, {origin.Y}).");
		household.Stage++;
		household.TimeRemaining = household.Stage == HouseStage.Complete ? 0 : StageDelay;
		if (household.Stage == HouseStage.Complete)
		{
			TryOccupy(village, household);
		}
	}

	private void TryOccupy(Village village, Household household)
	{
		if (IsHomeUsable(household.Origin))
		{
			household.Occupied = true;
			village.Occupied++;
			household.Role = ChooseRole(village);
			Mod.Logger.Info($"Village {village.Id}, household {household.Id}: {household.Role}, {village.Occupied} occupied homes.");
			if (village.Occupied == 10)
			{
				Mod.Logger.Info($"Village {village.Id} became a town.");
			}
		}
	}

	private static ResidentRole ChooseRole(Village village)
	{
		CareerTrack track = GetCareerTrack(village.Occupied);
		if (track == CareerTrack.Special)
		{
			return ResidentRole.Hunter;
		}

		if (track == CareerTrack.Livelihood)
		{
			return Main.rand.Next(village.Underground ? 3 : 2) switch
			{
				0 => ResidentRole.Farmer,
				1 => ResidentRole.Rancher,
				_ => ResidentRole.Miner,
			};
		}

		if (track == CareerTrack.Ordinary)
		{
			return ResidentRole.Ordinary;
		}

		int melee = 0;
		int ranged = 0;
		foreach (Household other in village.Households)
		{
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
		// The first twenty arrivals preserve the established twelve- and twenty-household proportions.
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

	private static void UpdateResident(Village village, Household household)
	{
		NPC? resident = household.GetResident();
		Point origin = household.Origin;
		Point defaultHomeTile = origin + ForestHouse.Home;
		Vector2 defaultHome = new(defaultHomeTile.X * 16 + 8, defaultHomeTile.Y * 16);
		Vector2? indoorHome = household.Stage == HouseStage.Complete
			? ForestHouse.FindIndoorHomePosition(origin, VillageResident.HitboxWidth, VillageResident.HitboxHeight)
			: null;
		Vector2 home = indoorHome ?? defaultHome;
		int range = (resident is null ? 72 : 96) * 16;
		bool nearby = false;
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && (Vector2.DistanceSquared(player.Center, home) <= range * range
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

		Vector2? work = Main.dayTime ? household.WorkTarget : null;
		bool workingAtHome = work is Vector2 target && new Rectangle(origin.X, origin.Y, ForestHouse.Width, ForestHouse.Height)
			.Contains((int)(target.X / 16), (int)(target.Y / 16));
		bool working = household.Role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier
			|| Main.dayTime && (household.Role == ResidentRole.Hunter || work.HasValue && !workingAtHome);
		bool usableHome = indoorHome.HasValue && ForestHouse.IsHabitable(origin);
		bool housed = !working && usableHome;
		int workLeft = origin.X - ForestHouse.WorkAreaWidth + 1;
		int workRight = origin.X - 1;
		bool rightExit = false;
		Vector2? destination;
		if (housed)
		{
			destination = home;
		}
		else if (household.Role == ResidentRole.Rancher && work is Vector2 ranchTarget
			&& ranchTarget.X >= (origin.X + ForestHouse.Width) * 16
			&& FindWorkPosition(origin, origin.X + ForestHouse.Width, origin.X + ForestHouse.Width + 2, outwardDirection: 1) is Vector2 rightWork)
		{
			workLeft = origin.X + ForestHouse.Width;
			workRight = origin.X + ForestHouse.Width + 2;
			rightExit = true;
			destination = rightWork;
		}
		else
		{
			destination = FindWorkPosition(origin, origin.X - ForestHouse.WorkAreaWidth, workRight, outwardDirection: -1);
		}

		Rectangle tiles = village.Territory;
		int lowestY = working
			? household.Role == ResidentRole.Hunter && Main.dayTime
				? Math.Min(Main.maxTilesY - 40, tiles.Bottom + VillageResident.HunterExtraDepthTiles)
				: tiles.Bottom
			: origin.Y + ForestHouse.Height + ForestHouse.FoundationDepth;
		bool keepingCurrentPosition = false;
		if (destination is null && !housed)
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
		float patrolLeft = workLeft * 16 + 8;
		float patrolRight = workRight * 16 + 8;
		if (!housed && !keepingCurrentPosition && (position.X < patrolLeft || position.X > patrolRight))
		{
			patrolLeft = position.X - 8f;
			patrolRight = position.X + 8f;
		}

		if (resident is null)
		{
			int index = NPC.NewNPC(new EntitySource_Misc("NaturalVillages"), (int)position.X, (int)position.Y,
				ModContent.NPCType<VillageResident>(), ai0: patrolLeft, ai1: patrolRight, ai2: 1, ai3: homeState);
			if (index < 0 || index >= Main.maxNPCs || Main.npc[index].ModNPC is not VillageResident actor)
			{
				return;
			}

			household.Actor = actor;
			resident = actor.NPC;
		}
		else
		{
			Rectangle housePixels = new(origin.X * 16, origin.Y * 16, ForestHouse.Width * 16, ForestHouse.Height * 16);
			bool outsideHouse = housed && !housePixels.Contains((int)resident.Center.X, (int)resident.Center.Y);
			bool blockedByOwnHouse = !housed && (rightExit
				? resident.Center.X < (origin.X + ForestHouse.Width) * 16
				: household.Role == ResidentRole.Rancher && resident.Center.X >= (origin.X + ForestHouse.Width) * 16);
			if (resident.ai[3] != homeState || outsideHouse || blockedByOwnHouse || !HasResidentClearance(resident.Bottom)
				|| (!housed && resident.Bottom.Y >= lowestY * 16))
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
			else if (!keepingCurrentPosition && (resident.ai[0] != patrolLeft || resident.ai[1] != patrolRight))
			{
				resident.ai[0] = patrolLeft;
				resident.ai[1] = patrolRight;
				resident.netUpdate = true;
			}
		}

		Rectangle pixels = new(tiles.X * 16, tiles.Y * 16, tiles.Width * 16, tiles.Height * 16);
		Vector2? activeWork = housed == workingAtHome ? work : null;
		if (household.Role == ResidentRole.Rancher && !housed && !rightExit
			&& activeWork is Vector2 ranchWork && ranchWork.X >= (origin.X + ForestHouse.Width) * 16)
		{
			activeWork = null;
		}
		household.Actor!.SetWork(household.Role, activeWork, pixels);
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

	private static void TrackAutoTownNpcSpawn(On_WorldGen.orig_TrySpawningTownNPC original, int x, int y)
	{
		autoTownNpcSpawnDepth++;
		try
		{
			original(x, y);
		}
		finally
		{
			autoTownNpcSpawnDepth--;
		}
	}

	private static void TrackQuickFindHome(On_WorldGen.orig_QuickFindHome original, int npc)
	{
		quickFindHomeDepth++;
		try
		{
			original(npc);
		}
		finally
		{
			quickFindHomeDepth--;
		}
	}

	private static void FilterQuickFindHomeRoomScore(On_WorldGen.orig_ScoreRoom original, int ignoreNPC,
		int npcTypeAskingToScoreRoom)
	{
		if (quickFindHomeDepth > 0)
		{
			int homeX = -1;
			int homeY = -1;
			if (ignoreNPC >= 0 && ignoreNPC < Main.maxNPCs && Main.npc[ignoreNPC].active)
			{
				homeX = Main.npc[ignoreNPC].homeTileX;
				homeY = Main.npc[ignoreNPC].homeTileY;
			}

			if (ModContent.GetInstance<VillageSystem>()
				.IsTestedRoomBlockedForAutoTownNpc(npcTypeAskingToScoreRoom, -1, -1, homeX, homeY))
			{
				WorldGen.hiScore = 0;
				return;
			}
		}

		original(ignoreNPC, npcTypeAskingToScoreRoom);
	}

	private static bool FilterAutoTownNpcSpawnCandidate(
		On_WorldGen.orig_IsThereASpawnablePrioritizedTownNPC original, int x, int y, ref bool canSpawnNewTownNPC)
	{
		if (autoTownNpcSpawnDepth <= 0)
		{
			return original(x, y, ref canSpawnNewTownNPC);
		}

		int savedPrioritized = WorldGen.prioritizedTownNPCType;
		bool savedCanSpawn = canSpawnNewTownNPC;
		bool result = original(x, y, ref canSpawnNewTownNPC);
		if (result && ModContent.GetInstance<VillageSystem>()
			.IsTestedRoomBlockedForAutoTownNpc(WorldGen.prioritizedTownNPCType, x, y))
		{
			WorldGen.prioritizedTownNPCType = savedPrioritized;
			canSpawnNewTownNPC = savedCanSpawn;
			return false;
		}

		return result;
	}

	private bool IsTestedRoomBlockedForAutoTownNpc(int npcType, int candidateX = -1, int candidateY = -1,
		int existingHomeX = -1, int existingHomeY = -1)
	{
		int width = Math.Max(1, WorldGen.roomX2 - WorldGen.roomX1 + 1);
		int height = Math.Max(1, WorldGen.roomY2 - WorldGen.roomY1 + 1);
		Rectangle testedRoom = new(WorldGen.roomX1, WorldGen.roomY1, width, height);
		bool intersectsVillageHouse = false;
		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				Rectangle houseInterior = new(household.Origin.X + 1, household.Origin.Y + 1,
					ForestHouse.Width - 2, ForestHouse.Height - 2);
				bool insideCandidate = candidateX >= 0 && candidateY > 0
					&& houseInterior.Contains(candidateX, candidateY - 1);
				if (!testedRoom.Intersects(houseInterior) && !insideCandidate)
				{
					continue;
				}

				intersectsVillageHouse = true;
				Rectangle houseBounds = new(household.Origin.X, household.Origin.Y,
					ForestHouse.Width, ForestHouse.Height);
				if (existingHomeX >= 0 && existingHomeY >= 0 && houseBounds.Contains(existingHomeX, existingHomeY))
				{
					return false;
				}

				if (npcType > 0 && WorldGen.TownManager.HasRoom(npcType, out Point assignedRoom)
					&& houseBounds.Contains(assignedRoom))
				{
					return false;
				}
			}
		}

		return intersectsVillageHouse;
	}

	private enum CareerTrack
	{
		Ordinary,
		Livelihood,
		Combat,
		Special,
	}

	private sealed class Village(int id, bool underground)
	{
		internal int Id { get; } = id;
		internal bool Underground { get; } = underground;
		internal List<Household> Households { get; } = [];
		internal Rectangle Bounds;
		internal int Occupied;

		internal Rectangle Territory
		{
			get
			{
				Rectangle territory = Bounds;
				territory.Inflate(32, 16);
				return territory;
			}
		}
	}

	private sealed class Household(int id, Point origin)
	{
		internal int Id { get; } = id;
		internal Point Origin { get; } = origin;
		internal HouseStage Stage;
		internal bool Occupied;
		internal double TimeRemaining = FirstStageDelay;
		internal ResidentRole Role;
		internal int LastWorkDay = -1;
		internal int WorkRetryTicks;
		internal TagCompound WorkData = [];
		internal Vector2? WorkTarget;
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
