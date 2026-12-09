using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.ObjectData;
using Terraria.WorldBuilding;

namespace NaturalVillages.Common.Systems;

internal static class VillageLivelihood
{
	private const int CageLimit = 3;
	private const int MineRadius = 40;
	private const int MineSearchLimit = 600;
	private const int WorkerWidth = 18;
	private const int WorkerHeight = 38;
	private const string OutputChestKey = "Mods.NaturalVillages.Containers.OutputChest";

	// Keep indices 0..2 stable because existing saves persist "Herb" indices.
	private static readonly (int PlaceStyle, int Harvest)[] Herbs =
	[
		(0, ItemID.Daybloom),
		(2, ItemID.Blinkroot),
		(1, ItemID.Moonglow),
		(3, ItemID.Waterleaf),
		(6, ItemID.Shiverthorn),
		(4, ItemID.Deathweed),
		(5, ItemID.Fireblossom),
	];
	private static readonly int[] Steps = [0, 1, -1, 2, -2, 3];

	internal static Vector2? Work(ResidentRole role, Point house, bool underground, Rectangle territory,
		IReadOnlyList<Rectangle> reservedPlots, TagCompound state) =>
		TryWork(role, house, underground, territory, reservedPlots, state, out _);

	internal static Vector2? TryWork(ResidentRole role, Point house, bool underground, Rectangle territory,
		IReadOnlyList<Rectangle> reservedPlots, TagCompound state, out bool completed) =>
		TryWork(role, house, underground ? VillageBiome.Cave : VillageBiome.Forest, territory, reservedPlots, state, out completed);

	internal static Vector2? TryWork(ResidentRole role, Point house, VillageBiome biome, Rectangle territory,
		IReadOnlyList<Rectangle> reservedPlots, TagCompound state, out bool completed)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			completed = false;
			return null;
		}

		bool underground = VillageBiomeCatalog.IsUndergroundLayer(biome);
		return role switch
		{
			ResidentRole.Farmer => TendCrop(house, biome, reservedPlots, state, out completed),
			ResidentRole.Miner when underground => Mine(house, territory, reservedPlots, state, out completed),
			ResidentRole.Rancher => TendCages(house, underground, territory, reservedPlots, state, out completed),
			ResidentRole.Hunter => TryHunterDeposit(house, biome, state, out completed),
			_ => CompleteWithoutTarget(out completed),
		};
	}

	internal static Vector2? TryHunterDeposit(Point house, VillageBiome huntingBiome, TagCompound state, out bool completed)
	{
		completed = false;
		int[] lootPool = VillageBiomeCatalog.Get(huntingBiome).HunterLoot;
		if (lootPool.Length == 0)
		{
			completed = true;
			return null;
		}

		int itemType = lootPool[Main.rand.Next(lootPool.Length)];
		if (TryDepositItem(house, state, itemType))
		{
			completed = true;
			return Feet(house.X + 2, house.Y + ForestHouse.Home.Y);
		}

		return null;
	}

	private static Vector2? CompleteWithoutTarget(out bool completed)
	{
		completed = true;
		return null;
	}

	private static Vector2? TendCrop(Point house, VillageBiome biome, IReadOnlyList<Rectangle> reservedPlots,
		TagCompound state, out bool completed)
	{
		completed = false;
		// Check whether an outdoor Pumpkin patch is active or should be started (on surface grassy soil).
		if (!VillageBiomeCatalog.IsUndergroundLayer(biome) && TryTendPumpkin(house, reservedPlots, state, out Vector2? pumpkinSpot, out bool pumpkinDone))
		{
			completed = pumpkinDone;
			return pumpkinSpot;
		}

		Point legacyPot = new(house.X + ForestHouse.Width - 2, house.Y + ForestHouse.Home.Y - 1);
		Tile legacyTile = Main.tile[legacyPot.X, legacyPot.Y];
		Point pot = legacyTile.HasUnactuatedTile && legacyTile.TileType == TileID.ClayPot
			? legacyPot
			: new(house.X + 4, house.Y + ForestHouse.Home.Y - 1);
		Tile potTile = Main.tile[pot.X, pot.Y];
		if (!potTile.HasTile && CanPlaceAt(pot.X, pot.Y, allowHouseWall: true) && !PlayerIn(new Rectangle(pot.X, pot.Y, 1, 1)))
		{
			using (VillageOreHistory.BeginVillagePlacement())
			{
				WorldGen.PlaceTile(pot.X, pot.Y, TileID.ClayPot, mute: true);
			}

			if (potTile.HasTile && potTile.TileType == TileID.ClayPot)
			{
				VillageOreHistory.RecordVillageTile(pot.X, pot.Y);
				state["PotPlaced"] = true;
				SyncTiles(new Rectangle(pot.X, pot.Y, 1, 1));
			}
		}

		if (!state.GetBool("PotPlaced") || !potTile.HasUnactuatedTile || potTile.TileType != TileID.ClayPot)
		{
			return null;
		}

		int cropY = pot.Y - 1;
		Tile crop = Main.tile[pot.X, cropY];
		Rectangle cropArea = new(pot.X, cropY, 1, 1);
		if (PlayerIn(cropArea))
		{
			return Feet(pot.X - 2, pot.Y + 1);
		}

		if (!crop.HasTile && CanPlaceAt(pot.X, cropY, allowHouseWall: true))
		{
			int preferred = VillageBiomeCatalog.Get(biome).PreferredHerbIndex;
			int herb = Main.rand.NextBool() ? preferred : Main.rand.Next(3);
			int style = Herbs[herb].PlaceStyle;
			bool prevPlacingCrop = VillageOreHistory.PlacingVillageCrop;
			VillageOreHistory.PlacingVillageCrop = true;
			try
			{
				using (VillageOreHistory.BeginVillagePlacement())
				{
					WorldGen.PlaceAlch(pot.X, cropY, style);
				}
			}
			finally
			{
				VillageOreHistory.PlacingVillageCrop = prevPlacingCrop;
			}

			VillageOreHistory.PlayerCrops.Remove(new Point(pot.X, cropY));
			if (IsOwnCrop(pot.X, cropY, crop, style))
			{
				VillageOreHistory.RecordVillageTile(pot.X, cropY);
				state["Herb"] = herb;
				SyncTiles(cropArea);
				completed = true;
			}
		}
		else if (state.ContainsKey("Herb"))
		{
			int herb = state.GetInt("Herb");
			if ((uint)herb >= Herbs.Length || !IsOwnCrop(pot.X, cropY, crop, Herbs[herb].PlaceStyle))
			{
				state.Remove("Herb");
				return null;
			}

			if (crop.TileType == TileID.ImmatureHerbs)
			{
				crop.TileType = TileID.MatureHerbs;
				WorldGen.SquareTileFrame(pot.X, cropY);
				SyncTiles(cropArea);
				completed = true;
			}
			else if (TryHarvest(pot.X, cropY, house, state, Herbs[herb].Harvest))
			{
				if (!crop.HasTile)
				{
					state.Remove("Herb");
				}

				completed = true;
			}
		}

		return Feet(pot.X - 2, pot.Y + 1);
	}

	private static bool TryTendPumpkin(Point house, IReadOnlyList<Rectangle> reservedPlots, TagCompound state,
		out Vector2? workPoint, out bool completed)
	{
		workPoint = null;
		completed = false;

		if (state.ContainsKey("PumpkinX") && state.ContainsKey("PumpkinY"))
		{
			int px = state.GetInt("PumpkinX");
			int py = state.GetInt("PumpkinY");
			int stage = state.GetInt("PumpkinStage");
			Rectangle patch = new(px, py - 1, 2, 2);
			if (!WorldGen.InWorld(px, py, 6) || !IsOwnPumpkin(patch))
			{
				state.Remove("PumpkinX");
				state.Remove("PumpkinY");
				state.Remove("PumpkinStage");
				return false;
			}

			bool mature = IsMaturePumpkin(patch);
			if (!mature || stage < 1)
			{
				if (!mature)
				{
					SetPumpkinMature(patch);
					SyncTiles(patch);
				}

				state["PumpkinStage"] = 1;
				completed = true;
				workPoint = Feet(px, py + 1);
				return true;
			}

			if (TryHarvestPumpkin(px, py, patch, house, state))
			{
				state.Remove("PumpkinX");
				state.Remove("PumpkinY");
				state.Remove("PumpkinStage");
				completed = true;
				workPoint = Feet(px, py + 1);
				return true;
			}

			return false;
		}

		// Once indoor ClayPot exists and no herb is active, 35% chance to plant a Pumpkin patch outside if grass is available.
		if (!state.GetBool("PotPlaced") || state.ContainsKey("Herb") || !Main.rand.NextBool(3))
		{
			return false;
		}

		int floor = house.Y + ForestHouse.Home.Y;
		for (int dx = -8; dx <= ForestHouse.Width + 6; dx++)
		{
			if (dx >= -ForestHouse.WorkAreaWidth && dx < ForestHouse.Width)
			{
				continue;
			}

			int x = house.X + dx;
			for (int y = floor - 2; y <= floor + 4; y++)
			{
				Rectangle patch = new(x, y - 1, 2, 2);
				if (!WorldGen.InWorld(x, y, 8) || IntersectsPlot(patch, reservedPlots)
					|| VillageBiomeCatalog.IsProtectedStructureNear(patch)
					|| !VillageSystem.CanPlaceInStructures(GenVars.structures, patch, padding: 2)
					|| PlayerIn(patch)
					|| !IsGrassSoil(x, y + 1) || !IsGrassSoil(x + 1, y + 1)
					|| !HasClearSpace(patch, allowHouseWall: false, allowWildGrowth: true))
				{
					continue;
				}

				for (int tx = x; tx <= x + 1; tx++)
				{
					Tile plant = Main.tile[tx, y];
					if (ForestHouse.IsWildGrowth(tx, y, plant))
					{
						WorldGen.KillTile(tx, y, noItem: true);
					}
				}

				bool placed;
				bool prevPlacingCrop = VillageOreHistory.PlacingVillageCrop;
				VillageOreHistory.PlacingVillageCrop = true;
				try
				{
					using (VillageOreHistory.BeginVillagePlacement())
					{
						placed = WorldGen.PlaceObject(x, y, TileID.Pumpkins, mute: true);
					}
				}
				finally
				{
					VillageOreHistory.PlacingVillageCrop = prevPlacingCrop;
				}

				if (placed && HasTiles(patch, TileID.Pumpkins))
				{
					for (int tx = patch.Left; tx < patch.Right; tx++)
					{
						for (int ty = patch.Top; ty < patch.Bottom; ty++)
						{
							VillageOreHistory.RecordVillageTile(tx, ty);
							VillageOreHistory.PlayerCrops.Remove(new Point(tx, ty));
						}
					}

					SyncTiles(patch);
					state["PumpkinX"] = x;
					state["PumpkinY"] = y;
					state["PumpkinStage"] = 0;
					completed = true;
					workPoint = Feet(x, y + 1);
					return true;
				}
			}
		}

		return false;
	}

	private static bool IsOwnPumpkin(Rectangle patch)
	{
		if (!HasTiles(patch, TileID.Pumpkins))
		{
			return false;
		}

		Tile topLeft = Main.tile[patch.X, patch.Y];
		if (topLeft.TileFrameX < 0 || topLeft.TileFrameX % 36 != 0 || topLeft.TileFrameY < 0 || topLeft.TileFrameY % 36 != 0)
		{
			return false;
		}

		for (int dx = 0; dx < 2; dx++)
		{
			for (int dy = 0; dy < 2; dy++)
			{
				int tx = patch.X + dx;
				int ty = patch.Y + dy;
				Tile tile = Main.tile[tx, ty];
				if (!IsUnmarked(tile)
					|| tile.TileFrameX != topLeft.TileFrameX + dx * 18
					|| tile.TileFrameY != topLeft.TileFrameY + dy * 18
					|| !VillageOreHistory.IsConfirmedVillageTile(tx, ty))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool IsMaturePumpkin(Rectangle patch) =>
		Main.tile[patch.X, patch.Y].TileFrameX >= 144;

	private static void SetPumpkinMature(Rectangle patch)
	{
		for (int dy = 0; dy < 2; dy++)
		{
			int ty = patch.Y + dy;
			Main.tile[patch.X, ty].TileFrameX = 144;
			Main.tile[patch.X + 1, ty].TileFrameX = 162;
		}
	}

	private static bool TryHarvestPumpkin(int px, int py, Rectangle patch, Point house, TagCompound state)
	{
		if (PlayerIn(patch)
			|| VillageBiomeCatalog.IsProtectedStructureNear(patch, margin: 0)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, patch, padding: 0))
		{
			return false;
		}

		int index = GetOutputChest(house, state);
		if (index < 0 || Chest.UsingChest(index) >= 0)
		{
			return false;
		}

		Item? target = FindDepositSlot(index, ItemID.Pumpkin);
		if (target is null)
		{
			return false;
		}

		WorldGen.KillTile(px, py, noItem: true);
		for (int tx = patch.Left; tx < patch.Right; tx++)
		{
			for (int ty = patch.Top; ty < patch.Bottom; ty++)
			{
				if (Main.tile[tx, ty].HasTile)
				{
					return false;
				}
			}
		}

		if (target.IsAir)
		{
			target.SetDefaults(ItemID.Pumpkin);
			target.stack = 1;
		}
		else
		{
			target.stack++;
		}

		SyncTiles(patch);
		return true;
	}

	private static Item? FindDepositSlot(int chestIndex, int itemType)
	{
		Item? empty = null;
		foreach (Item item in Main.chest[chestIndex].item)
		{
			if (!item.IsAir && item.type == itemType && item.stack < item.maxStack)
			{
				return item;
			}

			if (item.IsAir && empty is null)
			{
				empty = item;
			}
		}

		return empty;
	}

	private static bool IsGrassSoil(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasUnactuatedTile && tile.TileType is TileID.Grass or TileID.HallowedGrass or TileID.GolfGrass
			&& !tile.IsHalfBlock && tile.Slope == SlopeType.Solid;
	}

	private static bool TryDepositItem(Point house, TagCompound state, int itemType)
	{
		int index = GetOutputChest(house, state);
		if (index < 0 || Chest.UsingChest(index) >= 0)
		{
			return false;
		}

		Item? target = null;
		Item? empty = null;
		foreach (Item item in Main.chest[index].item)
		{
			if (!item.IsAir && item.type == itemType && item.stack < item.maxStack)
			{
				target = item;
				break;
			}

			if (item.IsAir && empty is null)
			{
				empty = item;
			}
		}

		target ??= empty;
		if (target is null)
		{
			return false;
		}

		if (target.IsAir)
		{
			target.SetDefaults(itemType);
			target.stack = 1;
		}
		else
		{
			target.stack++;
		}

		return true;
	}

	private static bool IsOwnCrop(int x, int y, Tile tile, int style) =>
		!VillageOreHistory.PlayerCrops.Contains(new Point(x, y))
		&& !VillageOreHistory.HasPlayerTile(x, y)
		&& tile.HasUnactuatedTile && tile.TileType is TileID.ImmatureHerbs or TileID.MatureHerbs or TileID.BloomingHerbs
		&& tile.TileFrameX / 18 == style && IsUnmarked(tile);

	private static Vector2? Mine(Point house, Rectangle territory, IReadOnlyList<Rectangle> reservedPlots, TagCompound state,
		out bool completed)
	{
		completed = false;
		Rectangle reach = Rectangle.Intersect(territory, new Rectangle(house.X - MineRadius, house.Y - MineRadius,
			MineRadius * 2, MineRadius * 2));
		var fronts = new Queue<Point>();
		var footings = new Dictionary<Point, Vector2>();
		int firstY = Math.Max(10, house.Y + ForestHouse.Height - 2);
		int lastY = Math.Min(Main.maxTilesY - 10, house.Y + ForestHouse.Height + ForestHouse.FoundationDepth + 1);
		int floorY = Math.Clamp(house.Y + ForestHouse.Height - 1, firstY, lastY);
		SeedMinerSideStarts(house, ForestHouse.LeftDoorX, house.X - 1, -1, firstY, lastY, floorY, reach, fronts, footings);
		SeedMinerSideStarts(house, ForestHouse.RightDoorX, house.X + ForestHouse.Width, 1, firstY, lastY, floorY, reach, fronts, footings);

		while (fronts.TryDequeue(out Point stand))
		{
			Vector2 standBottom = footings[stand];
			for (int side = -1; side <= 1; side += 2)
			{
				int nearX = stand.X + side;
				int farX = stand.X + side * 2;
				for (int y = stand.Y - 2; y <= stand.Y; y++)
				{
					int mineX = -1;
					int oreItem = ItemID.None;
					if (y < stand.Y)
					{
						if (reach.Contains(nearX, y) && CanMine(nearX, y, reservedPlots, out oreItem))
						{
							mineX = nearX;
						}
						else if (reach.Contains(farX, y) && !Main.tile[nearX, y].HasTile
							&& CanMine(farX, y, reservedPlots, out oreItem))
						{
							mineX = farX;
						}
					}
					else if (reach.Contains(nearX, y) && WorldGen.InWorld(nearX, y - 1, 2)
						&& !Main.tile[nearX, y - 1].HasTile && Main.tile[nearX, y - 1].LiquidAmount == 0
						&& CanMine(nearX, y, reservedPlots, out oreItem))
					{
						mineX = nearX;
					}

					if (mineX < 0)
					{
						continue;
					}

					if (TryHarvest(mineX, y, house, state, oreItem, out bool chestUnavailable))
					{
						completed = true;
						return standBottom;
					}

					if (chestUnavailable)
					{
						return null;
					}
				}

				foreach (int offset in Steps)
				{
					Point next = new(stand.X + side, stand.Y + offset);
					if (footings.Count >= MineSearchLimit || !reach.Contains(next) || footings.ContainsKey(next)
						|| !TryStand(next.X, next.Y, out Vector2 nextBottom))
					{
						continue;
					}

					if (offset < 0 && !ResidentPhysics.HasClearance(
						new Vector2(standBottom.X - WorkerWidth / 2f, nextBottom.Y - WorkerHeight), WorkerWidth, WorkerHeight))
					{
						continue;
					}

					if (offset > 0 && !ResidentPhysics.HasClearance(
						new Vector2(nextBottom.X - WorkerWidth / 2f, standBottom.Y - WorkerHeight), WorkerWidth, WorkerHeight))
					{
						continue;
					}

					if (Collision.CanHitLine(BodyTop(standBottom), WorkerWidth, WorkerHeight,
						BodyTop(nextBottom), WorkerWidth, WorkerHeight))
					{
						footings.Add(next, nextBottom);
						fronts.Enqueue(next);
					}
				}
			}
		}

		return null;
	}

	private static void SeedMinerSideStarts(Point house, int doorLocalX, int firstWorkX, int direction,
		int firstY, int lastY, int floorY, Rectangle reach, Queue<Point> fronts, Dictionary<Point, Vector2> footings)
	{
		if (IsMinerDoorBlocked(house, doorLocalX))
		{
			return;
		}

		for (int step = 0; step < ForestHouse.WorkAreaWidth; step++)
		{
			int workX = firstWorkX + direction * step;
			bool foundInColumn = false;
			for (int y = floorY; y <= lastY; y++)
			{
				Point footing = new(workX, y);
				if (reach.Contains(footing) && TryStand(workX, y, out Vector2 bottom))
				{
					foundInColumn = true;
					if (footings.TryAdd(footing, bottom))
					{
						fronts.Enqueue(footing);
					}
				}
			}

			for (int y = floorY - 1; y >= firstY; y--)
			{
				Point footing = new(workX, y);
				if (reach.Contains(footing) && TryStand(workX, y, out Vector2 bottom))
				{
					foundInColumn = true;
					if (footings.TryAdd(footing, bottom))
					{
						fronts.Enqueue(footing);
					}
				}
			}

			if (!foundInColumn)
			{
				break;
			}
		}
	}

	private static bool IsMinerDoorBlocked(Point house, int doorLocalX)
	{
		int wx = house.X + doorLocalX;
		for (int dy = 0; dy < 3; dy++)
		{
			Tile t = Main.tile[wx, house.Y + ForestHouse.DoorTop + dy];
			if (t.HasUnactuatedTile && t.TileType != TileID.ClosedDoor && WorldGen.SolidOrSlopedTile(t))
			{
				return true;
			}
		}

		return false;
	}

	private static bool CanMine(int x, int y, IReadOnlyList<Rectangle> reservedPlots, out int item)
	{
		Tile ore = Main.tile[x, y];
		item = OreItem(ore.TileType);
		Rectangle oreRect = new(x, y, 1, 1);
		if (!ore.HasUnactuatedTile || item == ItemID.None || !IsUnmarked(ore)
			|| VillageOreHistory.PlayerOre.Contains(new Point(x, y))
			|| VillageBiomeCatalog.IsProtectedStructureNear(oreRect, margin: 2)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, oreRect, padding: 0)
			|| PlayerIn(oreRect))
		{
			return false;
		}

		Rectangle surroundings = new(x - 2, y - 2, 5, 5);
		if (IntersectsPlot(surroundings, reservedPlots) || !WorldGen.InWorld(x, y, 5))
		{
			return false;
		}

		for (int tx = surroundings.Left; tx < surroundings.Right; tx++)
		{
			for (int ty = surroundings.Top; ty < surroundings.Bottom; ty++)
			{
				Tile tile = Main.tile[tx, ty];
				if (!IsUnmarked(tile) || !IsNaturalWall(tile.WallType) || (tile.HasTile && !IsNaturalGround(tile.TileType)
					&& OreItem(tile.TileType) == ItemID.None))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static Vector2? TendCages(Point house, bool underground, Rectangle territory,
		IReadOnlyList<Rectangle> reservedPlots, TagCompound state, out bool completed)
	{
		IList<TagCompound> savedCages = state.GetList<TagCompound>("Cages");
		var activeCages = new List<TagCompound>(CageLimit);
		Vector2? leftCare = null;
		Vector2? rightCare = null;
		foreach (TagCompound record in savedCages)
		{
			int x = record.GetInt("X");
			int y = record.GetInt("Y");
			int cageType = record.GetInt("Type");
			if (WorldGen.InWorld(x, y, 5) && TryGetFootprint(x, y, cageType, out Rectangle footprint)
				&& HasTiles(footprint, cageType))
			{
				activeCages.Add(record);
				Vector2 carePoint = Feet(x + footprint.Width / 2, footprint.Bottom);
				if (x < house.X)
				{
					leftCare = carePoint;
				}
				else
				{
					rightCare = carePoint;
				}
			}
		}

		Vector2? existingCare = (!HasRightSideExit(house) ? leftCare : null) ?? rightCare ?? leftCare;

		if (activeCages.Count != savedCages.Count)
		{
			if (activeCages.Count == 0)
			{
				state.Remove("Cages");
			}
			else
			{
				state["Cages"] = activeCages;
			}
		}

		if (activeCages.Count >= CageLimit)
		{
			TryDepositRancherProduce(house, activeCages, state);
			completed = true;
			return existingCare;
		}

		completed = false;
		int starterAnimals = state.GetInt("StarterAnimals");
		NPC? capture = null;
		int type;
		if (starterAnimals < CageLimit)
		{
			type = underground
				? (starterAnimals == 1 ? TileID.GlowingSnailCage : TileID.SnailCage)
				: starterAnimals == 0 ? TileID.BunnyCage : starterAnimals == 1 ? TileID.SquirrelCage : TileID.BirdCage;
		}
		else
		{
			capture = FindCritter(territory, underground);
			if (capture is null)
			{
				if (activeCages.Count > 0 && TryDepositRancherProduce(house, activeCages, state))
				{
					completed = true;
				}

				return existingCare;
			}

			type = CageTile(capture.type, underground);
		}

		if (!TryPlaceCage(house, territory, reservedPlots, type, out Rectangle pen))
		{
			if (activeCages.Count > 0 && TryDepositRancherProduce(house, activeCages, state))
			{
				completed = true;
			}

			return existingCare;
		}

		if (capture is not null)
		{
			capture.active = false;
			if (Main.netMode == NetmodeID.Server)
			{
				NetMessage.SendData(MessageID.SyncNPC, number: capture.whoAmI);
			}
		}
		else
		{
			state["StarterAnimals"] = starterAnimals + 1;
		}

		// Keep records only for cages that still exist. A destroyed cage does not return its starter animal.
		activeCages.Add(new TagCompound { ["X"] = pen.X, ["Y"] = pen.Y, ["Type"] = type });
		state["Cages"] = activeCages;
		TryDepositRancherProduce(house, activeCages, state);
		completed = true;
		return Feet(pen.X + pen.Width / 2, pen.Bottom);
	}

	private static bool TryDepositRancherProduce(Point house, IReadOnlyList<TagCompound> activeCages, TagCompound state)
	{
		if (activeCages.Count == 0)
		{
			return false;
		}

		TagCompound chosen = activeCages[Main.rand.Next(activeCages.Count)];
		int itemType = RancherProduceItem(chosen.GetInt("Type"));
		return itemType != ItemID.None && TryDepositItem(house, state, itemType);
	}

	private static int RancherProduceItem(int cageType)
	{
		bool rareGold = Main.rand.Next(25) == 0;
		return cageType switch
		{
			TileID.BunnyCage => rareGold ? ItemID.GoldBunny : ItemID.Bunny,
			TileID.SquirrelCage => rareGold ? ItemID.SquirrelGold : ItemID.Squirrel,
			TileID.BirdCage => rareGold ? ItemID.GoldBird : ItemID.Bird,
			TileID.SnailCage => rareGold ? ItemID.GoldWorm : ItemID.Snail,
			TileID.GlowingSnailCage => rareGold ? ItemID.GoldWorm : ItemID.GlowingSnail,
			_ => ItemID.None,
		};
	}

	private static NPC? FindCritter(Rectangle territory, bool underground)
	{
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (!npc.SpawnedFromStatue && CageTile(npc.type, underground) >= 0
				&& territory.Contains((int)npc.Center.X / 16, (int)npc.Center.Y / 16))
			{
				return npc;
			}
		}

		return null;
	}

	private static int CageTile(int npcType, bool underground) => (npcType, underground) switch
	{
		(NPCID.Bunny, false) => TileID.BunnyCage,
		(NPCID.Squirrel, false) => TileID.SquirrelCage,
		(NPCID.Bird, false) => TileID.BirdCage,
		(NPCID.Snail, true) => TileID.SnailCage,
		(NPCID.GlowingSnail, true) => TileID.GlowingSnailCage,
		_ => -1,
	};

	private static bool TryPlaceCage(Point house, Rectangle territory, IReadOnlyList<Rectangle> reservedPlots,
		int type, out Rectangle pen)
	{
		TileObjectData? data = TileObjectData.GetTileData(type, 0);
		if (data is not null)
		{
			int floor = house.Y + ForestHouse.Home.Y;
			for (int side = -1; side <= 1; side += 2)
			{
				if (side > 0 && !HasRightSideExit(house))
				{
					continue;
				}

				for (int distance = 1; distance <= 34; distance++)
				{
					int x = side < 0 ? house.X - ForestHouse.WorkAreaWidth - data.Width - distance
						: house.X + ForestHouse.Width + distance;
					for (int y = floor - 6; y <= floor + 12; y++)
					{
						pen = new Rectangle(x, y - data.Height, data.Width, data.Height);
						if (!WorldGen.InWorld(pen.Left, pen.Top, 8) || !WorldGen.InWorld(pen.Right, pen.Bottom, 8)
							|| !territory.Contains(pen) || IntersectsPlot(pen, reservedPlots)
							|| VillageBiomeCatalog.IsProtectedStructureNear(pen)
							|| !VillageSystem.CanPlaceInStructures(GenVars.structures, pen, padding: 2)
							|| IsBlockedByOtherHouse(house, pen, side, reservedPlots)
							|| !HasClearSpace(pen, allowHouseWall: false, allowWildGrowth: true)
							|| !HasCageFloor(pen))
						{
							continue;
						}

						int originX = x + data.Origin.X;
						int originY = pen.Y + data.Origin.Y;
						if (!TileObject.CanPlace(originX, originY, type, 0, 0, out _, onlyCheck: true))
						{
							continue;
						}

						bool trimmedGrowth = false;
						for (int tx = pen.Left; tx < pen.Right; tx++)
						{
							Tile plant = Main.tile[tx, pen.Bottom - 1];
							if (ForestHouse.IsWildGrowth(tx, pen.Bottom - 1, plant))
							{
								WorldGen.KillTile(tx, pen.Bottom - 1, noItem: true);
								trimmedGrowth = true;
							}
						}

						bool placedCage;
						using (VillageOreHistory.BeginVillagePlacement())
						{
							placedCage = WorldGen.PlaceObject(originX, originY, type, mute: true);
						}

						if (placedCage && HasTiles(pen, type))
						{
							for (int cx = pen.Left; cx < pen.Right; cx++)
							{
								for (int cy = pen.Top; cy < pen.Bottom; cy++)
								{
									VillageOreHistory.RecordVillageTile(cx, cy);
								}
							}

							SyncTiles(pen);
							return true;
						}

						if (trimmedGrowth)
						{
							SyncTiles(pen);
						}
					}
				}
			}
		}

		pen = Rectangle.Empty;
		return false;
	}

	private static bool HasRightSideExit(Point house)
	{
		int firstY = Math.Max(10, house.Y + ForestHouse.Height - 3);
		int lastY = Math.Min(Main.maxTilesY - 10, house.Y + ForestHouse.Height + ForestHouse.FoundationDepth + 2);
		for (int x = house.X + ForestHouse.Width; x <= house.X + ForestHouse.Width + 2; x++)
		{
			for (int y = firstY; y <= lastY; y++)
			{
				if (ResidentPhysics.TryStandOn(x, y, WorkerWidth, WorkerHeight, allowPlatforms: true, out _))
				{
					return true;
				}
			}
		}

		return false;
	}

	private static bool IsBlockedByOtherHouse(Point house, Rectangle pen, int side, IReadOnlyList<Rectangle> reservedPlots)
	{
		Rectangle ownPlot = ForestHouse.PlotBounds(house);
		int left = side < 0 ? pen.Right : house.X + ForestHouse.Width;
		int right = side < 0 ? ownPlot.Left : pen.Left;
		if (right <= left)
		{
			return false;
		}

		int top = Math.Min(pen.Top, house.Y);
		int bottom = Math.Max(pen.Bottom, house.Y + ForestHouse.Height);
		Rectangle corridor = new(left, top, right - left, bottom - top);
		foreach (Rectangle plot in reservedPlots)
		{
			if (plot != ownPlot && plot.Intersects(corridor))
			{
				return true;
			}
		}

		return false;
	}

	private static bool TryGetFootprint(int x, int y, int type, out Rectangle footprint)
	{
		if (type is not (TileID.BunnyCage or TileID.SquirrelCage or TileID.BirdCage or TileID.SnailCage or TileID.GlowingSnailCage))
		{
			footprint = Rectangle.Empty;
			return false;
		}

		TileObjectData? data = TileObjectData.GetTileData(type, 0);
		footprint = data is null ? Rectangle.Empty : new Rectangle(x, y, data.Width, data.Height);
		return data is not null;
	}

	private static bool HasTiles(Rectangle area, int type)
	{
		for (int x = area.Left; x < area.Right; x++)
		{
			for (int y = area.Top; y < area.Bottom; y++)
			{
				Tile tile = Main.tile[x, y];
				if (!tile.HasUnactuatedTile || tile.TileType != type)
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool TryHarvest(int x, int y, Point house, TagCompound state, int itemType) =>
		TryHarvest(x, y, house, state, itemType, out _);

	private static bool TryHarvest(int x, int y, Point house, TagCompound state, int itemType, out bool chestUnavailable)
	{
		int index = GetOutputChest(house, state);
		if (index < 0 || Chest.UsingChest(index) >= 0)
		{
			chestUnavailable = true;
			return false;
		}

		chestUnavailable = false;

		Item? target = null;
		Item? empty = null;
		foreach (Item item in Main.chest[index].item)
		{
			if (!item.IsAir && item.type == itemType && item.stack < item.maxStack)
			{
				target = item;
				break;
			}

			if (item.IsAir && empty is null)
			{
				empty = item;
			}
		}

		target ??= empty;
		if (target is null)
		{
			return false;
		}

		Rectangle tileRect = new(x, y, 1, 1);
		if (VillageBiomeCatalog.IsProtectedStructureNear(tileRect, margin: 0)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, tileRect, padding: 0))
		{
			return false;
		}

		WorldGen.KillTile(x, y, noItem: true);
		if (Main.tile[x, y].HasTile)
		{
			return false;
		}

		if (target.IsAir)
		{
			target.SetDefaults(itemType);
			target.stack = 1;
		}
		else
		{
			target.stack++;
		}

		SyncTiles(new Rectangle(x, y, 1, 1));
		return true;
	}

	private static int GetOutputChest(Point house, TagCompound state)
	{
		int preferredX = house.X + 2;
		int fallbackRightX = house.X + 9;
		int legacyX = house.X + 1;
		int floor = house.Y + ForestHouse.Home.Y;
		string localizedName = Language.GetTextValue(OutputChestKey);

		if (state.GetBool("ChestPlaced"))
		{
			int savedX = state.ContainsKey("ChestX") ? state.GetInt("ChestX") : -1;
			ReadOnlySpan<int> candidates = savedX >= 0
				? [savedX]
				: [preferredX, fallbackRightX, house.X + 3, legacyX];
			foreach (int candidateX in candidates)
			{
				Rectangle existingBounds = new(candidateX, floor - 2, 2, 2);
				int existing = Chest.FindChest(existingBounds.X, existingBounds.Y);
				if (existing >= 0 && HasTiles(existingBounds, TileID.Containers)
					&& !VillageOreHistory.PlayerChests.Contains(existingBounds.Location))
				{
					state["ChestX"] = candidateX;
					return existing;
				}
			}
		}

		ReadOnlySpan<int> placementCandidates = [preferredX, fallbackRightX, house.X + 3, legacyX];
		foreach (int candidateX in placementCandidates)
		{
			Rectangle bounds = new(candidateX, floor - 2, 2, 2);
			if (Chest.FindChest(bounds.X, bounds.Y) >= 0 || !HasSolidFloor(bounds, naturalOnly: false))
			{
				continue;
			}

			if (!HasClearSpace(bounds, allowHouseWall: true))
			{
				if (candidateX != fallbackRightX || !TryRelocateFloorTorchForFallbackChest(house, floor, bounds))
				{
					continue;
				}
			}

			int index;
			bool prevPlacingChest = VillageOreHistory.PlacingVillageChest;
			VillageOreHistory.PlacingVillageChest = true;
			try
			{
				using (VillageOreHistory.BeginVillagePlacement())
				{
					index = WorldGen.PlaceChest(candidateX, floor - 1);
				}
			}
			finally
			{
				VillageOreHistory.PlacingVillageChest = prevPlacingChest;
			}

			if (index >= 0)
			{
				VillageOreHistory.PlayerChests.Remove(bounds.Location);
				Main.chest[index].name = localizedName;
				state["ChestPlaced"] = true;
				state["ChestX"] = candidateX;
				state["ChestName"] = localizedName;
				if (Main.netMode == NetmodeID.Server)
				{
					NetMessage.SendData(MessageID.ChestUpdates, number: 0, number2: candidateX, number3: floor - 1, number5: index);
					NetMessage.SendData(MessageID.ChestName, number: index, number2: bounds.X, number3: bounds.Y);
				}
				SyncTiles(bounds);
				return index;
			}
		}

		return -1;
	}

	private static bool TryRelocateFloorTorchForFallbackChest(Point house, int floor, Rectangle bounds)
	{
		if (PlayerIn(bounds))
		{
			return false;
		}

		int torchX = house.X + 10;
		int torchY = floor - 1;
		int elevatedY = floor - 3;
		if (!WorldGen.InWorld(torchX, elevatedY, 4))
		{
			return false;
		}

		Tile floorTorch = Main.tile[torchX, torchY];
		if (!floorTorch.HasUnactuatedTile || floorTorch.TileType != TileID.Torches
			|| floorTorch.TileFrameY != 0 || !IsUnmarked(floorTorch)
			|| VillageOreHistory.HasPlayerTile(torchX, torchY))
		{
			return false;
		}

		Tile elevated = Main.tile[torchX, elevatedY];
		if (elevated.HasTile || !IsUnmarked(elevated) || !IsVillageHouseWall(elevated.WallType))
		{
			return false;
		}

		for (int x = bounds.Left; x < bounds.Right; x++)
		{
			for (int y = bounds.Top; y < bounds.Bottom; y++)
			{
				if (x == torchX && y == torchY)
				{
					continue;
				}

				if (!CanPlaceAt(x, y, allowHouseWall: true))
				{
					return false;
				}
			}
		}

		WorldGen.KillTile(torchX, torchY, noItem: true);
		if (Main.tile[torchX, torchY].HasTile)
		{
			return false;
		}

		using (VillageOreHistory.BeginVillagePlacement())
		{
			WorldGen.PlaceTile(torchX, elevatedY, TileID.Torches, mute: true);
		}

		if (!Main.tile[torchX, elevatedY].HasTile || Main.tile[torchX, elevatedY].TileType != TileID.Torches)
		{
			using (VillageOreHistory.BeginVillagePlacement())
			{
				WorldGen.PlaceTile(torchX, torchY, TileID.Torches, mute: true);
			}

			if (Main.tile[torchX, torchY].HasTile && Main.tile[torchX, torchY].TileType == TileID.Torches)
			{
				VillageOreHistory.RecordVillageTile(torchX, torchY);
			}

			return false;
		}

		VillageOreHistory.RecordVillageTile(torchX, elevatedY);
		SyncTiles(new Rectangle(torchX, elevatedY, 1, 3));
		return HasClearSpace(bounds, allowHouseWall: true);
	}

	private static bool TryStand(int x, int y, out Vector2 bottom) =>
		ResidentPhysics.TryStandOn(x, y, WorkerWidth, WorkerHeight, allowPlatforms: true, out bottom);

	private static Vector2 Feet(int x, int y) => new(x * 16 + 8, y * 16);

	private static Vector2 BodyTop(Vector2 bottom) => bottom - new Vector2(WorkerWidth / 2f, WorkerHeight);

	private static bool HasClearSpace(Rectangle area, bool allowHouseWall, bool allowWildGrowth = false)
	{
		if (PlayerIn(area))
		{
			return false;
		}

		for (int x = area.Left; x < area.Right; x++)
		{
			for (int y = area.Top; y < area.Bottom; y++)
			{
				if (!CanPlaceAt(x, y, allowHouseWall, allowWildGrowth && y == area.Bottom - 1))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool HasCageFloor(Rectangle area)
	{
		for (int x = area.Left; x < area.Right; x++)
		{
			Tile tile = Main.tile[x, area.Bottom];
			if (!WorldGen.SolidTile(x, area.Bottom) || !IsUnmarked(tile) || tile.IsHalfBlock
				|| tile.Slope != SlopeType.Solid || VillageOreHistory.HasPlayerTile(x, area.Bottom))
			{
				return false;
			}
		}

		return true;
	}

	private static bool HasSolidFloor(Rectangle area, bool naturalOnly)
	{
		for (int x = area.Left; x < area.Right; x++)
		{
			Tile tile = Main.tile[x, area.Bottom];
			if (!WorldGen.SolidTile(x, area.Bottom) || !IsUnmarked(tile)
				|| (naturalOnly && !IsNaturalGround(tile.TileType)))
			{
				return false;
			}
		}
		return true;
	}

	private static bool CanPlaceAt(int x, int y, bool allowHouseWall, bool allowWildGrowth = false)
	{
		Tile tile = Main.tile[x, y];
		bool open = !tile.HasTile || (allowWildGrowth && ForestHouse.IsWildGrowth(x, y, tile));
		return open && IsUnmarked(tile) && (IsNaturalWall(tile.WallType) || allowHouseWall && IsVillageHouseWall(tile.WallType));
	}

	private static bool IsVillageHouseWall(ushort wall) => wall is WallID.Wood or WallID.BorealWood or WallID.PalmWood
		or WallID.RichMaogany or WallID.Ebonwood or WallID.Shadewood or WallID.Pearlwood
		or WallID.SmoothSandstone or WallID.SandstoneBrick or WallID.SnowBrick or WallID.GrayBrick or WallID.RedBrick
		or WallID.EbonstoneBrick or WallID.CrimstoneBrick or WallID.PearlstoneBrick
		or WallID.Mushroom or WallID.GraniteBlock or WallID.MarbleBlock or WallID.ObsidianBrick or WallID.HellstoneBrick;

	private static bool IsUnmarked(Tile tile) =>
		tile.LiquidAmount == 0 && !tile.HasActuator && !tile.RedWire && !tile.BlueWire && !tile.GreenWire && !tile.YellowWire
		&& tile.TileColor == PaintID.None && tile.WallColor == PaintID.None && !tile.IsTileInvisible && !tile.IsTileFullbright;

	private static bool IsNaturalWall(ushort wall) => VillageBiomeCatalog.IsNaturalUndergroundWall(wall);

	private static bool IsNaturalGround(ushort type) =>
		type is TileID.Grass or TileID.Dirt or TileID.Stone or TileID.ClayBlock or TileID.Mud or TileID.Silt or TileID.Slush
			or TileID.Sand or TileID.HardenedSand or TileID.Sandstone or TileID.SnowBlock or TileID.IceBlock
			or TileID.JungleGrass or TileID.MushroomGrass or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass
			or TileID.Ebonstone or TileID.Crimstone or TileID.Pearlstone
			or TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand
			or TileID.CorruptHardenedSand or TileID.CrimsonHardenedSand or TileID.HallowHardenedSand
			or TileID.CorruptSandstone or TileID.CrimsonSandstone or TileID.HallowSandstone
			or TileID.CorruptIce or TileID.FleshIce or TileID.HallowedIce
			or TileID.Granite or TileID.Marble or TileID.Ash or TileID.AshGrass or TileID.Coralstone or TileID.GolfGrass;

	private static bool IntersectsPlot(Rectangle area, IReadOnlyList<Rectangle> reservedPlots)
	{
		foreach (Rectangle plot in reservedPlots)
		{
			if (plot.Intersects(area))
			{
				return true;
			}
		}
		return false;
	}

	private static bool PlayerIn(Rectangle area)
	{
		Rectangle pixels = new(area.X * 16, area.Y * 16, area.Width * 16, area.Height * 16);
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && player.Hitbox.Intersects(pixels))
			{
				return true;
			}
		}
		return false;
	}

	private static void SyncTiles(Rectangle area)
	{
		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, area.X, area.Y, area.Width, area.Height);
		}
	}

	internal static int OreItem(ushort type) => type switch
	{
		TileID.Copper => ItemID.CopperOre,
		TileID.Tin => ItemID.TinOre,
		TileID.Iron => ItemID.IronOre,
		TileID.Lead => ItemID.LeadOre,
		TileID.Silver => ItemID.SilverOre,
		TileID.Tungsten => ItemID.TungstenOre,
		TileID.Gold => ItemID.GoldOre,
		TileID.Platinum => ItemID.PlatinumOre,
		_ => ItemID.None,
	};
}

public sealed class VillageOreHistory : ModSystem
{
	internal static readonly HashSet<Point> PlayerOre = new();
	internal static readonly HashSet<Point> PlayerCrops = new();
	internal static readonly HashSet<Point> PlayerChests = new();
	internal static readonly HashSet<Point> PlayerTiles = new();
	internal static readonly HashSet<Point> PlayerWalls = new();
	internal static readonly HashSet<Point> VillageTiles = new();
	internal static readonly HashSet<Point> VillageWalls = new();
	internal static bool PlacingVillageCrop;
	internal static bool PlacingVillageChest;
	internal static bool PlacingVillageContent;
	internal static bool NeedsLegacyOwnershipSeed;

	internal readonly struct VillagePlacementScope(bool previous) : IDisposable
	{
		public void Dispose() => PlacingVillageContent = previous;
	}

	internal static VillagePlacementScope BeginVillagePlacement()
	{
		bool previous = PlacingVillageContent;
		PlacingVillageContent = true;
		return new VillagePlacementScope(previous);
	}

	internal static bool HasPlayerTile(int x, int y)
	{
		if (!WorldGen.InWorld(x, y))
		{
			return false;
		}

		Point pt = new(x, y);
		if (!Main.tile[x, y].HasTile)
		{
			PlayerTiles.Remove(pt);
			return false;
		}

		return PlayerTiles.Contains(pt);
	}

	internal static bool HasPlayerWall(int x, int y)
	{
		if (!WorldGen.InWorld(x, y))
		{
			return false;
		}

		Point pt = new(x, y);
		if (Main.tile[x, y].WallType == WallID.None)
		{
			PlayerWalls.Remove(pt);
			return false;
		}

		return PlayerWalls.Contains(pt);
	}

	internal static bool IsConfirmedVillageTile(int x, int y)
	{
		if (!WorldGen.InWorld(x, y) || !Main.tile[x, y].HasTile)
		{
			return false;
		}

		Point pt = new(x, y);
		return VillageTiles.Contains(pt)
			&& !HasPlayerTile(x, y)
			&& !PlayerOre.Contains(pt)
			&& !PlayerCrops.Contains(pt)
			&& !PlayerChests.Contains(pt);
	}

	internal static bool IsConfirmedVillageWall(int x, int y)
	{
		if (!WorldGen.InWorld(x, y) || Main.tile[x, y].WallType == WallID.None)
		{
			return false;
		}

		Point pt = new(x, y);
		return VillageWalls.Contains(pt) && !HasPlayerWall(x, y);
	}

	internal static bool IsPlayerModifiedTileOrWall(int x, int y)
	{
		if (HasPlayerTile(x, y) || HasPlayerWall(x, y))
		{
			return true;
		}

		if (!WorldGen.InWorld(x, y) || !Main.tile[x, y].HasTile)
		{
			return false;
		}

		Point pt = new(x, y);
		return PlayerOre.Contains(pt) || PlayerCrops.Contains(pt) || PlayerChests.Contains(pt);
	}

	internal static void RecordVillageTile(int x, int y)
	{
		Point pt = new(x, y);
		VillageTiles.Add(pt);
		PlayerTiles.Remove(pt);
	}

	internal static void RecordVillageWall(int x, int y)
	{
		Point pt = new(x, y);
		VillageWalls.Add(pt);
		PlayerWalls.Remove(pt);
	}

	internal static void RecordPlayerWall(int x, int y)
	{
		Point pt = new(x, y);
		PlayerWalls.Add(pt);
		VillageWalls.Remove(pt);
	}

	internal static void ClearWallRecord(int x, int y)
	{
		Point pt = new(x, y);
		PlayerWalls.Remove(pt);
		VillageWalls.Remove(pt);
	}

	public override void Load()
	{
		// PlaceInWorld runs only for the local client, so observe the authoritative tile mutations.
		On_WorldGen.PlaceTile += TrackPlacedOre;
		On_WorldGen.PlaceObject += TrackPlacedObject;
		On_WorldGen.PlacePumpkin += TrackPlacedPumpkin;
		On_WorldGen.PlaceAlch += TrackPlacedAlch;
		On_WorldGen.ReplaceTile += TrackReplacedOre;
		On_WorldGen.KillTile += TrackKilledOre;
		On_WorldGen.PlaceWall += TrackPlacedWall;
		On_WorldGen.ReplaceWall += TrackReplacedWall;
		On_WorldGen.KillWall += TrackKilledWall;
		On_Chest.CreateChest += TrackCreatedChest;
		On_Chest.DestroyChest += TrackDestroyedChest;
		On_Chest.DestroyChestDirect += TrackDestroyedChestDirect;
	}

	public override void Unload()
	{
		On_WorldGen.PlaceTile -= TrackPlacedOre;
		On_WorldGen.PlaceObject -= TrackPlacedObject;
		On_WorldGen.PlacePumpkin -= TrackPlacedPumpkin;
		On_WorldGen.PlaceAlch -= TrackPlacedAlch;
		On_WorldGen.ReplaceTile -= TrackReplacedOre;
		On_WorldGen.KillTile -= TrackKilledOre;
		On_WorldGen.PlaceWall -= TrackPlacedWall;
		On_WorldGen.ReplaceWall -= TrackReplacedWall;
		On_WorldGen.KillWall -= TrackKilledWall;
		On_Chest.CreateChest -= TrackCreatedChest;
		On_Chest.DestroyChest -= TrackDestroyedChest;
		On_Chest.DestroyChestDirect -= TrackDestroyedChestDirect;
		ResetAll();
	}

	public override void OnWorldLoad() => ResetAll();

	public override void OnWorldUnload() => ResetAll();

	private static void ResetAll()
	{
		PlayerOre.Clear();
		PlayerCrops.Clear();
		PlayerChests.Clear();
		PlayerTiles.Clear();
		PlayerWalls.Clear();
		VillageTiles.Clear();
		VillageWalls.Clear();
		PlacingVillageCrop = false;
		PlacingVillageChest = false;
		PlacingVillageContent = false;
		NeedsLegacyOwnershipSeed = false;
	}

	public override void SaveWorldData(TagCompound tag)
	{
		PlayerOre.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || !HasOre(point.X, point.Y));
		SavePointSet(tag, "PlayerOre", PlayerOre);

		PlayerCrops.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || !HasCrop(point.X, point.Y));
		SavePointSet(tag, "PlayerCrops", PlayerCrops);

		PlayerChests.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || Chest.FindChest(point.X, point.Y) < 0);
		SavePointSet(tag, "PlayerChests", PlayerChests);

		PlayerTiles.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || !Main.tile[point.X, point.Y].HasTile);
		SavePointSet(tag, "PlayerTiles", PlayerTiles);

		PlayerWalls.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || Main.tile[point.X, point.Y].WallType == WallID.None);
		SavePointSet(tag, "PlayerWalls", PlayerWalls);

		VillageTiles.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || !Main.tile[point.X, point.Y].HasTile);
		SavePointSet(tag, "VillageTiles", VillageTiles);

		VillageWalls.RemoveWhere(static point => !WorldGen.InWorld(point.X, point.Y) || Main.tile[point.X, point.Y].WallType == WallID.None);
		SavePointSet(tag, "VillageWalls", VillageWalls);

		tag["HasOwnershipV2"] = true;
	}

	public override void LoadWorldData(TagCompound tag)
	{
		ResetAll();
		if (Main.maxTilesX <= 0)
		{
			return;
		}

		LoadPointSet(tag, "PlayerOre", PlayerOre, static (x, y) => HasOre(x, y));
		LoadPointSet(tag, "PlayerCrops", PlayerCrops, static (x, y) => HasCrop(x, y));
		LoadPointSet(tag, "PlayerChests", PlayerChests, static (x, y) => Chest.FindChest(x, y) >= 0);
		LoadPointSet(tag, "PlayerTiles", PlayerTiles, static (x, y) => Main.tile[x, y].HasTile);
		LoadPointSet(tag, "PlayerWalls", PlayerWalls, static (x, y) => Main.tile[x, y].WallType != WallID.None);
		LoadPointSet(tag, "VillageTiles", VillageTiles, static (x, y) => Main.tile[x, y].HasTile);
		LoadPointSet(tag, "VillageWalls", VillageWalls, static (x, y) => Main.tile[x, y].WallType != WallID.None);
		NeedsLegacyOwnershipSeed = !tag.GetBool("HasOwnershipV2");
	}

	private static void SavePointSet(TagCompound tag, string key, HashSet<Point> points)
	{
		if (points.Count == 0)
		{
			return;
		}

		var tiles = new int[points.Count];
		int index = 0;
		foreach (Point point in points)
		{
			tiles[index++] = point.Y * Main.maxTilesX + point.X;
		}

		tag[key] = tiles;
	}

	private static void LoadPointSet(TagCompound tag, string key, HashSet<Point> target, Func<int, int, bool> validator)
	{
		foreach (int coordinate in tag.GetIntArray(key))
		{
			if (coordinate < 0)
			{
				continue;
			}

			Point tile = new(coordinate % Main.maxTilesX, coordinate / Main.maxTilesX);
			if (WorldGen.InWorld(tile.X, tile.Y) && validator(tile.X, tile.Y))
			{
				target.Add(tile);
			}
		}
	}

	private static bool TrackPlacedAlch(On_WorldGen.orig_PlaceAlch original, int x, int y, int style)
	{
		bool placed = original(x, y, style);
		if (placed && Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y) && HasHerb(x, y))
		{
			Point pt = new(x, y);
			if (PlacingVillageCrop || PlacingVillageContent)
			{
				PlayerCrops.Remove(pt);
				RecordVillageTile(x, y);
			}
			else
			{
				PlayerCrops.Add(pt);
				PlayerTiles.Add(pt);
				VillageTiles.Remove(pt);
			}
		}

		return placed;
	}

	private static bool TrackPlacedObject(On_WorldGen.orig_PlaceObject original, int x, int y, int type, bool mute,
		int style, int alternate, int random, int direction)
	{
		bool observe = Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y);
		const int halfW = 4;
		const int halfH = 5;
		const int spanW = halfW * 2 + 1;
		const int spanH = halfH * 2 + 1;
		Span<bool> hadBefore = stackalloc bool[spanW * spanH];
		if (observe)
		{
			int idx = 0;
			for (int dy = -halfH; dy <= halfH; dy++)
			{
				for (int dx = -halfW; dx <= halfW; dx++)
				{
					int tx = x + dx;
					int ty = y + dy;
					hadBefore[idx++] = WorldGen.InWorld(tx, ty) && Main.tile[tx, ty].HasTile;
				}
			}
		}

		bool placed = original(x, y, type, mute, style, alternate, random, direction);
		if (observe)
		{
			bool villageOwned = PlacingVillageContent || PlacingVillageCrop || PlacingVillageChest;
			int idx = 0;
			for (int dy = -halfH; dy <= halfH; dy++)
			{
				for (int dx = -halfW; dx <= halfW; dx++)
				{
					bool wasTile = hadBefore[idx++];
					int tx = x + dx;
					int ty = y + dy;
					if (wasTile || !WorldGen.InWorld(tx, ty))
					{
						continue;
					}

					Tile tile = Main.tile[tx, ty];
					if (!tile.HasTile)
					{
						continue;
					}

					Point pt = new(tx, ty);
					if (villageOwned)
					{
						VillageTiles.Add(pt);
						PlayerTiles.Remove(pt);
						if (IsCropTileType(tile.TileType))
						{
							PlayerCrops.Remove(pt);
						}
					}
					else
					{
						PlayerTiles.Add(pt);
						VillageTiles.Remove(pt);
						if (IsCropTileType(tile.TileType))
						{
							PlayerCrops.Add(pt);
						}
					}
				}
			}
		}

		return placed;
	}

	private static void TrackPlacedPumpkin(On_WorldGen.orig_PlacePumpkin original, int x, int superY)
	{
		bool observe = Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, superY);
		Span<bool> hadBefore = stackalloc bool[25];
		if (observe)
		{
			int idx = 0;
			for (int dy = -2; dy <= 2; dy++)
			{
				for (int dx = -2; dx <= 2; dx++)
				{
					int tx = x + dx;
					int ty = superY + dy;
					hadBefore[idx++] = WorldGen.InWorld(tx, ty) && Main.tile[tx, ty].HasTile;
				}
			}
		}

		original(x, superY);
		if (!observe)
		{
			return;
		}

		bool villageOwned = PlacingVillageContent || PlacingVillageCrop;
		int pos = 0;
		for (int dy = -2; dy <= 2; dy++)
		{
			for (int dx = -2; dx <= 2; dx++)
			{
				bool wasTile = hadBefore[pos++];
				int tx = x + dx;
				int ty = superY + dy;
				if (wasTile || !WorldGen.InWorld(tx, ty))
				{
					continue;
				}

				Tile tile = Main.tile[tx, ty];
				if (!tile.HasTile || tile.TileType != TileID.Pumpkins)
				{
					continue;
				}

				Point pt = new(tx, ty);
				if (villageOwned)
				{
					VillageTiles.Add(pt);
					PlayerTiles.Remove(pt);
					PlayerCrops.Remove(pt);
				}
				else
				{
					PlayerTiles.Add(pt);
					PlayerCrops.Add(pt);
					VillageTiles.Remove(pt);
				}
			}
		}
	}

	private static bool TrackPlacedOre(On_WorldGen.orig_PlaceTile original, int x, int y, int type, bool mute, bool forced,
		int player, int style)
	{
		bool trackOre = ShouldTrack(x, y, type);
		bool trackCrop = ShouldTrackCrop(x, y, type);
		bool observe = Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y);
		bool hadBefore = observe && Main.tile[x, y].HasTile;
		ushort prevType = hadBefore ? Main.tile[x, y].TileType : (ushort)0;
		bool placed = original(x, y, type, mute, forced, player, style);
		if (trackOre)
		{
			MarkOre(x, y, type);
		}

		if (trackCrop && HasCrop(x, y))
		{
			PlayerCrops.Add(new Point(x, y));
		}

		if (observe && Main.tile[x, y].HasTile && (!hadBefore || Main.tile[x, y].TileType != prevType))
		{
			Point pt = new(x, y);
			if (PlacingVillageContent || PlacingVillageCrop || PlacingVillageChest)
			{
				VillageTiles.Add(pt);
				PlayerTiles.Remove(pt);
				if (HasCrop(x, y))
				{
					PlayerCrops.Remove(pt);
				}
			}
			else
			{
				PlayerTiles.Add(pt);
				VillageTiles.Remove(pt);
			}
		}

		return placed;
	}

	private static bool TrackReplacedOre(On_WorldGen.orig_ReplaceTile original, int x, int y, ushort type, int style)
	{
		bool trackOre = ShouldTrack(x, y, type);
		bool trackCrop = ShouldTrackCrop(x, y, type);
		bool observe = Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y);
		bool hadBefore = observe && Main.tile[x, y].HasTile;
		ushort prevType = hadBefore ? Main.tile[x, y].TileType : (ushort)0;
		bool replaced = original(x, y, type, style);
		bool changedTile = observe && Main.tile[x, y].HasTile && (!hadBefore || Main.tile[x, y].TileType != prevType);
		if (trackOre)
		{
			MarkOre(x, y, type);
		}
		else if ((replaced || changedTile) && observe && PlayerOre.Count != 0 && !HasOre(x, y))
		{
			PlayerOre.Remove(new Point(x, y));
		}

		if (trackCrop && HasCrop(x, y))
		{
			PlayerCrops.Add(new Point(x, y));
		}
		else if ((replaced || changedTile) && observe && PlayerCrops.Count != 0 && !HasCrop(x, y))
		{
			PlayerCrops.Remove(new Point(x, y));
		}

		if ((replaced || changedTile) && observe && Main.tile[x, y].HasTile)
		{
			Point pt = new(x, y);
			if (PlacingVillageContent)
			{
				VillageTiles.Add(pt);
				PlayerTiles.Remove(pt);
			}
			else
			{
				PlayerTiles.Add(pt);
				VillageTiles.Remove(pt);
			}
		}

		return replaced;
	}

	private static void TrackPlacedWall(On_WorldGen.orig_PlaceWall original, int i, int j, int type, bool mute)
	{
		original(i, j, type, mute);
		if (Main.netMode == NetmodeID.MultiplayerClient || WorldGen.gen || !WorldGen.InWorld(i, j))
		{
			return;
		}

		if (Main.tile[i, j].WallType != WallID.None)
		{
			if (PlacingVillageContent)
			{
				RecordVillageWall(i, j);
			}
			else
			{
				RecordPlayerWall(i, j);
			}
		}
	}

	private static bool TrackReplacedWall(On_WorldGen.orig_ReplaceWall original, int x, int y, ushort targetWall)
	{
		bool replaced = original(x, y, targetWall);
		if (replaced && Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y)
			&& Main.tile[x, y].WallType != WallID.None)
		{
			if (PlacingVillageContent)
			{
				RecordVillageWall(x, y);
			}
			else
			{
				RecordPlayerWall(x, y);
			}
		}

		return replaced;
	}

	private static void TrackKilledWall(On_WorldGen.orig_KillWall original, int i, int j, bool fail)
	{
		original(i, j, fail);
		if (Main.netMode == NetmodeID.MultiplayerClient || WorldGen.gen || !WorldGen.InWorld(i, j))
		{
			return;
		}

		if (Main.tile[i, j].WallType == WallID.None)
		{
			ClearWallRecord(i, j);
		}
	}

	private static void TrackKilledOre(On_WorldGen.orig_KillTile original, int i, int j, bool fail, bool effectOnly, bool noItem)
	{
		original(i, j, fail, effectOnly, noItem);
		if (fail || effectOnly || Main.netMode == NetmodeID.MultiplayerClient || WorldGen.gen || !WorldGen.InWorld(i, j))
		{
			return;
		}

		if (PlayerTiles.Count == 0 && VillageTiles.Count == 0 && PlayerOre.Count == 0 && PlayerCrops.Count == 0)
		{
			return;
		}

		for (int cx = i - 3; cx <= i + 3; cx++)
		{
			for (int cy = j - 3; cy <= j + 3; cy++)
			{
				if (!WorldGen.InWorld(cx, cy))
				{
					continue;
				}

				Point pt = new(cx, cy);
				if (!Main.tile[cx, cy].HasTile)
				{
					PlayerTiles.Remove(pt);
					VillageTiles.Remove(pt);
				}

				if (PlayerOre.Count != 0 && !HasOre(cx, cy))
				{
					PlayerOre.Remove(pt);
				}

				if (PlayerCrops.Count != 0 && !HasCrop(cx, cy))
				{
					PlayerCrops.Remove(pt);
				}
			}
		}

		if (PlayerChests.Count != 0)
		{
			for (int cx = i - 1; cx <= i; cx++)
			{
				for (int cy = j - 1; cy <= j; cy++)
				{
					Point candidate = new(cx, cy);
					if (PlayerChests.Contains(candidate) && Chest.FindChest(cx, cy) < 0)
					{
						PlayerChests.Remove(candidate);
					}
				}
			}
		}
	}

	private static int TrackCreatedChest(On_Chest.orig_CreateChest original, int x, int y, int id)
	{
		int index = original(x, y, id);
		if (index >= 0 && Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen && WorldGen.InWorld(x, y))
		{
			Point topLeft = new(x, y);
			if (PlacingVillageChest)
			{
				PlayerChests.Remove(topLeft);
			}
			else
			{
				PlayerChests.Add(topLeft);
			}
		}

		return index;
	}

	private static bool TrackDestroyedChest(On_Chest.orig_DestroyChest original, int x, int y)
	{
		bool destroyed = original(x, y);
		if (destroyed && Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen)
		{
			PlayerChests.Remove(new Point(x, y));
		}

		return destroyed;
	}

	private static void TrackDestroyedChestDirect(On_Chest.orig_DestroyChestDirect original, int x, int y, int id)
	{
		original(x, y, id);
		if (Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen)
		{
			PlayerChests.Remove(new Point(x, y));
		}
	}

	private static bool HasOre(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && VillageLivelihood.OreItem(tile.TileType) != ItemID.None;
	}

	private static bool IsHerbTileType(int type) =>
		type is TileID.ImmatureHerbs or TileID.MatureHerbs or TileID.BloomingHerbs;

	private static bool IsCropTileType(int type) =>
		IsHerbTileType(type) || type == TileID.Pumpkins;

	private static bool HasHerb(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && IsHerbTileType(tile.TileType);
	}

	private static bool HasCrop(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && IsCropTileType(tile.TileType);
	}

	private static bool ShouldTrackCrop(int x, int y, int type) =>
		!PlacingVillageCrop && !PlacingVillageContent && Main.netMode != NetmodeID.MultiplayerClient && !WorldGen.gen
		&& IsCropTileType(type) && WorldGen.InWorld(x, y);

	private static bool ShouldTrack(int x, int y, int type)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || WorldGen.gen || VillageLivelihood.OreItem((ushort)type) == ItemID.None
			|| !WorldGen.InWorld(x, y))
		{
			return false;
		}

		Tile tile = Main.tile[x, y];
		return !tile.HasTile || tile.TileType != type;
	}

	private static void MarkOre(int x, int y, int type)
	{
		Tile tile = Main.tile[x, y];
		if (tile.HasTile && tile.TileType == type)
		{
			PlayerOre.Add(new Point(x, y));
		}
	}
}
