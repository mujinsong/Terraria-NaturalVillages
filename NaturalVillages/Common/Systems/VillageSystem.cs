using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Players;
using NaturalVillages.Content.NPCs;
using NaturalVillages.Content.Tiles;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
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
	private const int ResidentRespawnDelay = 60 * 60;
	private const int BannerHintDelay = 180;
	private const int GrowthChecks = 4;

	private enum PacketType : byte
	{
		RequestHostilitySync = 1,
		SyncHostility = 2,
	}

	internal static bool CheckingVillageHouse;
	private static int activeTilePlayer = -1;
	private static readonly Dictionary<int, HashSet<string>> clientHostilePlayers = [];

	private readonly List<Village> villages = [];
	private readonly List<Rectangle> plots = [];
	private bool surveyedForest;
	private bool surveyedCave;
	private bool wasDay;
	private int gameDay;
	private int growthChecksToday;

	public override void Load()
	{
		On_WorldGen.MoveTownNPC += FilterMoveTownNpcWithBanner;
		On_WorldGen.ScoreRoom += FilterScoreRoomWithBanner;
		On_WorldGen.KillTile += ProtectVillageBannerKillTile;
		On_MessageBuffer.GetData += TrackTileManipulationPlayer;
		On_Wiring.DeActive += ProtectBannerCeilingActuation;
	}

	public override void Unload()
	{
		On_WorldGen.MoveTownNPC -= FilterMoveTownNpcWithBanner;
		On_WorldGen.ScoreRoom -= FilterScoreRoomWithBanner;
		On_WorldGen.KillTile -= ProtectVillageBannerKillTile;
		On_MessageBuffer.GetData -= TrackTileManipulationPlayer;
		On_Wiring.DeActive -= ProtectBannerCeilingActuation;
		CheckingVillageHouse = false;
		activeTilePlayer = -1;
		clientHostilePlayers.Clear();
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

		MigrateVillageBanners();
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
				if (household.RespawnTicks > 0)
				{
					household.RespawnTicks--;
				}

				if (!household.Revoked)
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
					["Revoked"] = household.Revoked,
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
				["HostilePlayers"] = new List<string>(village.HostilePlayers),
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
			LoadVillage(ForestVillageId, underground: false, [tag], null);
			return;
		}

		foreach (TagCompound data in tag.GetList<TagCompound>("Villages"))
		{
			bool underground = data.GetBool("Underground");
			IList<string>? hostilePlayers = data.ContainsKey("HostilePlayers")
				? data.GetList<string>("HostilePlayers")
				: null;
			LoadVillage(underground ? CaveVillageId : ForestVillageId, underground,
				data.GetList<TagCompound>("Households"), hostilePlayers);
		}
	}

	private void LoadVillage(int id, bool underground, IList<TagCompound> residents, IList<string>? hostilePlayers)
	{
		Village village = new(id, underground);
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
			bool revoked = data.GetBool("Revoked");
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

			float workX = data.GetFloat("WorkX");
			float workY = data.GetFloat("WorkY");
			double delay = data.GetDouble("TimeRemaining");
			Household household = new(householdId, origin)
			{
				Stage = stage,
				Occupied = occupied,
				Revoked = revoked,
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

	private void MigrateVillageBanners()
	{
		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				if (household.Revoked || household.Stage != HouseStage.Complete || ForestHouse.HasBanner(household.Origin))
				{
					continue;
				}

				List<int>? temporarilyEvicted = TemporarilyEvictVanillaTownNpcs(household.Origin);
				bool migrated = ForestHouse.IsHabitable(household.Origin, requireBanner: false)
					&& ForestHouse.TryPlaceBanner(household.Origin, village.Underground);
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
		plots.Clear();
		clientHostilePlayers.Clear();
		surveyedForest = false;
		surveyedCave = false;
		gameDay = 0;
		growthChecksToday = 0;
		wasDay = false;
		CheckingVillageHouse = false;
		activeTilePlayer = -1;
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
		Player? actor = ResolveBannerActor(tileX, tileY);
		if (actor is null)
		{
			return false;
		}

		if (VillagePlayer.CanHostileVillagers(actor))
		{
			return true;
		}

		bool hasModPlayer = actor.TryGetModPlayer(out VillagePlayer? villagePlayer);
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
		if (Main.netMode == NetmodeID.MultiplayerClient)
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
			household.Revoked = true;
			if (household.Occupied)
			{
				household.Occupied = false;
				village.Occupied = Math.Max(0, village.Occupied - 1);
			}

			household.WorkTarget = null;
			household.RespawnTicks = 0;
			system.Mod.Logger.Info(
				$"Village {village.Id}, household {household.Id} banner destroyed at ({tileX}, {tileY}); house ownership revoked.");
		}

		Player? actor = ResolveBannerActor(tileX, tileY);
		if (actor is not null)
		{
			system.MarkVillageHostile(village, actor);
		}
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

	internal static void OnResidentKilled(int villageId, int householdId)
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

			household.Actor = null;
			if (!household.Revoked)
			{
				household.RespawnTicks = ResidentRespawnDelay;
				system.Mod.Logger.Info(
					$"Village {village.Id}, household {household.Id} resident killed; respawn cooldown started.");
			}

			return;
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
		}
	}

	private void SendHostilitySync(int toClient = -1)
	{
		if (Main.netMode != NetmodeID.Server)
		{
			return;
		}

		ModPacket packet = Mod.GetPacket();
		packet.Write((byte)PacketType.SyncHostility);
		packet.Write(villages.Count);
		foreach (Village village in villages)
		{
			packet.Write(village.Id);
			packet.Write(village.HostilePlayers.Count);
			foreach (string name in village.HostilePlayers)
			{
				packet.Write(name);
			}
		}

		packet.Send(toClient);
	}

	private static void ReceiveHostilitySync(BinaryReader reader)
	{
		clientHostilePlayers.Clear();
		int villageCount = reader.ReadInt32();
		for (int i = 0; i < villageCount; i++)
		{
			int villageId = reader.ReadInt32();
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
		}
	}

	private void MarkVillageHostile(Village village, Player player)
	{
		if (string.IsNullOrWhiteSpace(player.name) || !village.HostilePlayers.Add(player.name))
		{
			return;
		}

		Mod.Logger.Info($"Village {village.Id} is now permanently hostile toward '{player.name}'.");
		string messageKey = village.Underground
			? "Mods.NaturalVillages.Messages.VillageHostileCave"
			: "Mods.NaturalVillages.Messages.VillageHostileForest";
		if (Main.netMode == NetmodeID.Server)
		{
			ChatHelper.BroadcastChatMessage(NetworkText.FromKey(messageKey, player.name), new Color(255, 75, 75));
			SendHostilitySync();
		}
		else
		{
			Main.NewText(Language.GetTextValue(messageKey, player.name), 255, 75, 75);
		}
	}

	private Village? FindVillage(int villageId)
	{
		foreach (Village village in villages)
		{
			if (village.Id == villageId)
			{
				return village;
			}
		}

		return null;
	}

	private bool TryFindHouseholdForBanner(int tileX, int tileY, out Village? matchedVillage, out Household? matchedHousehold)
	{
		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				if (household.Origin.X + ForestHouse.BannerOffset.X == tileX
					&& household.Origin.Y + ForestHouse.BannerOffset.Y == tileY)
				{
					matchedVillage = village;
					matchedHousehold = household;
					return true;
				}
			}
		}

		foreach (Village village in villages)
		{
			foreach (Household household in village.Households)
			{
				Rectangle bounds = new(household.Origin.X, household.Origin.Y, ForestHouse.Width, ForestHouse.Height);
				if (bounds.Contains(tileX, tileY))
				{
					matchedVillage = village;
					matchedHousehold = household;
					return true;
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
			List<Point> anchors = [];
			foreach (Household household in village.Households)
			{
				if (!household.Revoked)
				{
					anchors.Add(new Point(household.Origin.X + ForestHouse.Width / 2,
						household.Origin.Y + ForestHouse.Height / 2));
				}
			}

			if (anchors.Count == 0 || village.Occupied != anchors.Count)
			{
				continue;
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
			household.Actor!.SetIdentity(village.Id, household.Id);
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
		household.Actor!.SetIdentity(village.Id, household.Id);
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

	private static bool FilterMoveTownNpcWithBanner(On_WorldGen.orig_MoveTownNPC original, int x, int y, int n)
	{
		if (!CheckingVillageHouse && WorldGen.StartRoomCheck(x, y) && HasVillageBannerInCheckedRoom())
		{
			Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.HousingClaimedByBanner"), 255, 240, 20);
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

	private sealed class Village(int id, bool underground)
	{
		internal int Id { get; } = id;
		internal bool Underground { get; } = underground;
		internal List<Household> Households { get; } = [];
		internal HashSet<string> HostilePlayers { get; } = new(StringComparer.OrdinalIgnoreCase);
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
		internal bool Revoked;
		internal double TimeRemaining = FirstStageDelay;
		internal int RespawnTicks;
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
