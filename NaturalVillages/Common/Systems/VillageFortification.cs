using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.WorldBuilding;

namespace NaturalVillages.Common.Systems;

internal static class VillageFortification
{
	internal const int MaxFortStage = 3;

	internal static bool TryConnectHouses(VillageBiome biome, Point originA, Point originB)
	{
		if (originA == originB)
		{
			return false;
		}

		if (biome == VillageBiome.Ocean)
		{
			return TryBuildOceanPier(originA, originB);
		}

		if (VillageBiomeCatalog.IsUndergroundLayer(biome))
		{
			return TryBuildUndergroundConnector(biome, originA, originB);
		}

		return false;
	}

	private static bool TryBuildOceanPier(Point originA, Point originB)
	{
		Point leftHouse = originA.X <= originB.X ? originA : originB;
		Point rightHouse = originA.X <= originB.X ? originB : originA;
		int startX = leftHouse.X + ForestHouse.Width;
		int endX = rightHouse.X - 1;
		int span = endX - startX + 1;
		if (span < 1 || span > 28)
		{
			return false;
		}

		int deckY = Math.Min(leftHouse.Y + ForestHouse.Height - 1, rightHouse.Y + ForestHouse.Height - 1);
		Rectangle deckArea = new(startX, deckY - 3, span, 5);
		if (!WorldGen.InWorld(deckArea.Left, deckArea.Top, 8) || !WorldGen.InWorld(deckArea.Right, deckArea.Bottom, 8))
		{
			return false;
		}

		if (IsOceanPierAlreadyPassable(startX, endX, deckY))
		{
			return true;
		}

		if (VillageBiomeCatalog.IsProtectedStructureNear(deckArea)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, deckArea, padding: 2)
			|| HasPlayerIn(deckArea))
		{
			return false;
		}

		for (int x = startX; x <= endX; x++)
		{
			Tile deck = Main.tile[x, deckY];
			if (!IsSafeAir(deck) || !IsUnmarked(deck) || VillageOreHistory.IsPlayerModifiedTileOrWall(x, deckY))
			{
				return false;
			}

			if (deck.HasTile && !WorldGen.SolidOrSlopedTile(deck) && !TileID.Sets.Platforms[deck.TileType])
			{
				return false;
			}

			for (int dy = 1; dy <= 3; dy++)
			{
				int wy = deckY - dy;
				Tile air = Main.tile[x, wy];
				if (!IsSafeAir(air) || !IsUnmarked(air) || VillageOreHistory.IsPlayerModifiedTileOrWall(x, wy)
					|| (air.HasTile && WorldGen.SolidOrSlopedTile(air)))
				{
					return false;
				}
			}
		}

		bool changed = false;
		using (VillageOreHistory.BeginVillagePlacement())
		{
			for (int x = startX; x <= endX; x++)
			{
				Tile deck = Main.tile[x, deckY];
				if (!deck.HasTile)
				{
					WorldGen.PlaceTile(x, deckY, TileID.PalmWood, mute: true);
					changed = true;
				}

				Tile rail = Main.tile[x, deckY - 1];
				if (!rail.HasTile && rail.WallType == WallID.None && IsSafeAir(rail) && IsUnmarked(rail))
				{
					WorldGen.PlaceWall(x, deckY - 1, WallID.WoodenFence, mute: true);
					changed = true;
				}

				// Drop pilings every 4 tiles down to the seabed (passing safely through water).
				if ((x - startX) % 4 == 0)
				{
					for (int y = deckY + 1; y < Math.Min(Main.maxTilesY - 10, deckY + ForestHouse.OceanStiltDepth); y++)
					{
						Tile post = Main.tile[x, y];
						if (post.HasTile
							|| (post.LiquidAmount > 0 && post.LiquidType != LiquidID.Water)
							|| !IsUnmarked(post)
							|| VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
							|| !VillageSystem.CanPlaceInStructures(GenVars.structures, new Rectangle(x, y, 1, 1), padding: 0))
						{
							break;
						}

						WorldGen.PlaceTile(x, y, TileID.PalmWood, mute: true);
						changed = true;
					}
				}
			}
		}

		if (changed)
		{
			SyncArea(new Rectangle(startX, deckY - 2, span, ForestHouse.OceanStiltDepth + 3));
		}

		return true;
	}

	private static bool TryBuildUndergroundConnector(VillageBiome biome, Point originA, Point originB)
	{
		Point leftHouse = originA.X <= originB.X ? originA : originB;
		Point rightHouse = originA.X <= originB.X ? originB : originA;
		int startX = leftHouse.X + ForestHouse.Width;
		int endX = rightHouse.X - 1;
		int span = endX - startX + 1;
		int leftFloor = leftHouse.Y + ForestHouse.Height - 1;
		int rightFloor = rightHouse.Y + ForestHouse.Height - 1;
		if (span < 1 || span > 26 || Math.Abs(rightFloor - leftFloor) > 12)
		{
			return false;
		}

		ReadOnlySpan<int> shifts = [0, -2, 2, -4, 4];
		int[] pathY = new int[span];
		if (IsUndergroundConnectorAlreadyPassable(startX, leftFloor, rightFloor, shifts, pathY))
		{
			return true;
		}

		bool foundValidPath = false;
		foreach (int shift in shifts)
		{
			if (!BuildConnectorProfile(leftFloor, rightFloor, shift, pathY))
			{
				continue;
			}

			if (CanBuildConnectorProfile(startX, pathY))
			{
				foundValidPath = true;
				break;
			}
		}

		if (!foundValidPath)
		{
			return false;
		}

		int minY = int.MaxValue;
		int maxY = int.MinValue;
		bool changed = false;
		using (VillageOreHistory.BeginVillagePlacement())
		{
			for (int i = 0; i < span; i++)
			{
				int x = startX + i;
				int currentY = pathY[i];
				minY = Math.Min(minY, currentY - 3);
				maxY = Math.Max(maxY, currentY);

				// Carve only validated natural cave rock/dirt/mud along the 3-tile tall tunnel.
				for (int dy = 1; dy <= 3; dy++)
				{
					int wy = currentY - dy;
					Tile blocker = Main.tile[x, wy];
					if (blocker.HasTile && IsSafeCarvableNaturalTile(x, wy, blocker, dy == 3))
					{
						WorldGen.KillTile(x, wy, noItem: true);
						changed = true;
					}
				}

				// Place platform bridge where there is open air below the walkway.
				Tile floor = Main.tile[x, currentY];
				if (!floor.HasTile)
				{
					WorldGen.PlaceTile(x, currentY, TileID.Platforms, mute: true);
					changed = true;
				}
			}
		}

		if (changed)
		{
			SyncArea(new Rectangle(startX, minY - 1, span, maxY - minY + 3));
		}

		return true;
	}

	private static bool IsOceanPierAlreadyPassable(int startX, int endX, int deckY)
	{
		int prevWalkY = deckY;
		for (int x = startX; x <= endX; x++)
		{
			int walkY = -1;
			for (int dy = -1; dy <= 1; dy++)
			{
				int y = deckY + dy;
				if (!WorldGen.InWorld(x, y - 3, 2) || Math.Abs(y - prevWalkY) > 1)
				{
					continue;
				}

				if (HasWalkablePassableColumn(x, y))
				{
					walkY = y;
					break;
				}
			}

			if (walkY < 0)
			{
				return false;
			}

			prevWalkY = walkY;
		}

		return true;
	}

	private static bool IsUndergroundConnectorAlreadyPassable(int startX, int leftFloor, int rightFloor,
		ReadOnlySpan<int> shifts, int[] pathY)
	{
		foreach (int shift in shifts)
		{
			if (!BuildConnectorProfile(leftFloor, rightFloor, shift, pathY))
			{
				continue;
			}

			bool passable = true;
			for (int i = 0; i < pathY.Length; i++)
			{
				if (!HasWalkablePassableColumn(startX + i, pathY[i]))
				{
					passable = false;
					break;
				}
			}

			if (passable)
			{
				return true;
			}
		}

		return false;
	}

	private static bool HasWalkablePassableColumn(int x, int walkY)
	{
		if (!WorldGen.InWorld(x, walkY - 3, 2))
		{
			return false;
		}

		Tile floor = Main.tile[x, walkY];
		if (!floor.HasUnactuatedTile || (!WorldGen.SolidOrSlopedTile(floor) && !TileID.Sets.Platforms[floor.TileType]))
		{
			return false;
		}

		for (int dy = 1; dy <= 3; dy++)
		{
			Tile air = Main.tile[x, walkY - dy];
			if (air.LiquidAmount != 0 || (air.HasTile && WorldGen.SolidOrSlopedTile(air)))
			{
				return false;
			}
		}

		return true;
	}

	private static bool BuildConnectorProfile(int leftFloor, int rightFloor, int shift, int[] pathY)
	{
		int span = pathY.Length;
		if (span == 0)
		{
			return false;
		}

		if (shift == 0)
		{
			int currentY = leftFloor;
			for (int i = 0; i < span; i++)
			{
				if (currentY < rightFloor)
				{
					currentY++;
				}
				else if (currentY > rightFloor)
				{
					currentY--;
				}

				pathY[i] = currentY;
			}

			return Math.Abs(pathY[span - 1] - rightFloor) <= 2;
		}

		int midTarget = (leftFloor + rightFloor) / 2 + shift;
		int current = leftFloor;
		for (int i = 0; i < span; i++)
		{
			int remaining = span - 1 - i;
			int goal = Math.Abs(rightFloor - current) >= remaining ? rightFloor : midTarget;
			if (current < goal)
			{
				current++;
			}
			else if (current > goal)
			{
				current--;
			}

			pathY[i] = current;
		}

		return Math.Abs(pathY[span - 1] - rightFloor) <= 2;
	}

	private static bool CanBuildConnectorProfile(int startX, int[] pathY)
	{
		for (int i = 0; i < pathY.Length; i++)
		{
			int x = startX + i;
			int walkY = pathY[i];
			if (!WorldGen.InWorld(x, walkY - 4, 8) || !WorldGen.InWorld(x, walkY + 1, 8))
			{
				return false;
			}

			Rectangle stepRect = new(x, walkY - 3, 1, 4);
			if (VillageBiomeCatalog.IsProtectedStructureNear(stepRect)
				|| !VillageSystem.CanPlaceInStructures(GenVars.structures, stepRect, padding: 2)
				|| HasPlayerIn(stepRect))
			{
				return false;
			}

			Tile floor = Main.tile[x, walkY];
			if (!IsSafeConnectorSpace(x, walkY, floor))
			{
				return false;
			}

			if (floor.HasTile && !WorldGen.SolidOrSlopedTile(floor) && !TileID.Sets.Platforms[floor.TileType])
			{
				return false;
			}

			for (int dy = 1; dy <= 3; dy++)
			{
				int wy = walkY - dy;
				Tile blocker = Main.tile[x, wy];
				if (!IsSafeConnectorSpace(x, wy, blocker))
				{
					return false;
				}

				if (blocker.HasTile && !IsSafeCarvableNaturalTile(x, wy, blocker, dy == 3))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool IsSafeConnectorSpace(int x, int y, Tile tile) =>
		IsSafeAir(tile)
		&& IsUnmarked(tile)
		&& VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType)
		&& !VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
		&& (!tile.HasTile || (!TileID.Sets.BasicChest[tile.TileType] && Chest.FindChestByGuessing(x, y) < 0));

	private static bool IsSafeCarvableNaturalTile(int x, int y, Tile tile, bool checkCeilingAbove)
	{
		if (!tile.HasUnactuatedTile
			|| !IsCarvableNaturalBlock(tile.TileType)
			|| !IsUnmarked(tile)
			|| !IsSafeAir(tile)
			|| !VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType)
			|| VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
			|| VillageOreHistory.VillageTiles.Contains(new Point(x, y)))
		{
			return false;
		}

		Tile above = Main.tile[x, y - 1];
		if (above.HasTile && (TileID.Sets.BasicChest[above.TileType] || Chest.FindChestByGuessing(x, y - 1) >= 0))
		{
			return false;
		}

		if (checkCeilingAbove)
		{
			if (above.LiquidAmount != 0 || (above.HasTile && TileID.Sets.Falling[above.TileType]))
			{
				return false;
			}
		}

		return true;
	}

	internal static bool TryBuildTownFortificationStage(VillageBiome biome, Rectangle villageBounds,
		IReadOnlyList<Point> houseOrigins, int stage)
	{
		if (houseOrigins.Count == 0 || stage < 0 || stage >= MaxFortStage)
		{
			return false;
		}

		VillageBiomeSpec spec = VillageBiomeCatalog.Get(biome);
		using (VillageOreHistory.BeginVillagePlacement())
		{
			return spec.FortificationKind switch
			{
				TownFortificationKind.SurfaceFort => BuildSurfaceFortStage(spec, villageBounds, houseOrigins, stage),
				TownFortificationKind.OceanHarborFort => BuildOceanHarborFortStage(spec, houseOrigins, stage),
				_ => BuildUndergroundFortressStage(spec, houseOrigins, stage),
			};
		}
	}

	private static bool BuildSurfaceFortStage(VillageBiomeSpec spec, Rectangle villageBounds,
		IReadOnlyList<Point> houseOrigins, int stage)
	{
		Point anchor = houseOrigins[0];
		int groundY = anchor.Y + ForestHouse.Height - 1;
		return stage switch
		{
			// Stage 0: West Perimeter Wall + Tall Gate (城墙 + 城门)
			0 => BuildGateAndWall(spec, Math.Max(40, villageBounds.Left - 4), groundY),
			// Stage 1: East Perimeter Wall + Arrow Watchtower (城墙 + 箭楼)
			1 => BuildWatchtower(spec, Math.Min(Main.maxTilesX - 46, villageBounds.Right + 2), groundY),
			// Stage 2: Central Keep / Main Hall Crown (主堡)
			_ => BuildKeepBannerHall(spec, anchor.X, anchor.Y - 6),
		};
	}

	private static bool BuildOceanHarborFortStage(VillageBiomeSpec spec, IReadOnlyList<Point> houseOrigins, int stage)
	{
		Point anchor = houseOrigins[0];
		int floorY = anchor.Y + ForestHouse.Height - 1;
		return stage switch
		{
			// Stage 0: Harbor Fort pier bastion
			0 => BuildWatchtower(spec, Math.Clamp(anchor.X - 9, 40, Main.maxTilesX - 46), floorY),
			// Stage 1: Harbor Fort gate & railing wall
			1 => BuildGateAndWall(spec, Math.Clamp(anchor.X + ForestHouse.Width + 3, 40, Main.maxTilesX - 46), floorY),
			// Stage 2: Harbor Keep / Lighthouse tower atop central house
			_ => BuildKeepBannerHall(spec, anchor.X, anchor.Y - 6),
		};
	}

	private static bool BuildUndergroundFortressStage(VillageBiomeSpec spec, IReadOnlyList<Point> houseOrigins, int stage)
	{
		Point anchor = houseOrigins[0];
		int floorY = anchor.Y + ForestHouse.Height - 1;
		return stage switch
		{
			// Stage 0: Tiered fortress west watch bulkhead + platform embrasure
			0 => BuildTieredBastion(spec, Math.Clamp(anchor.X - 7, 40, Main.maxTilesX - 46), floorY),
			// Stage 1: Tiered fortress east gate + rampart
			1 => BuildGateAndWall(spec, Math.Clamp(anchor.X + ForestHouse.Width + 2, 40, Main.maxTilesX - 46), floorY),
			// Stage 2: Upper fortress hall crown
			_ => BuildKeepBannerHall(spec, anchor.X, anchor.Y - 6),
		};
	}

	private static bool BuildGateAndWall(VillageBiomeSpec spec, int x, int baseFloorY)
	{
		int ground = FindSolidBelow(x, baseFloorY - 6, baseFloorY + 8);
		if (ground < 0)
		{
			return false;
		}

		Rectangle area = new(x - 1, ground - 7, 4, 7);
		Rectangle fullBounds = new(x - 1, ground - 8, 4, 8);
		if (!CanPlaceFortificationArea(area, fullBounds))
		{
			return false;
		}

		// Build solid lintel & pillar + Tall Gate (5 tiles tall: ground-5..ground-1) + battlements.
		for (int dy = 1; dy <= 7; dy++)
		{
			PlaceSafeBlock(x - 1, ground - dy, spec.TrimTile);
			PlaceSafeBlock(x + 1, ground - dy, spec.TrimTile);
		}

		PlaceSafeBlock(x, ground - 6, spec.TrimTile);
		PlaceSafeBlock(x, ground - 7, spec.FrameTile);
		WorldGen.PlaceObject(x, ground - 1, TileID.TallGateClosed, mute: true);
		PlaceSafeWall(x, ground - 5, spec.WallTile);
		PlaceSafeWall(x, ground - 4, spec.WallTile);
		WorldGen.PlaceObject(x - 1, ground - 8, TileID.Torches, mute: true);
		SyncArea(new Rectangle(x - 2, ground - 9, 5, 10));
		return true;
	}

	private static bool BuildWatchtower(VillageBiomeSpec spec, int leftX, int baseFloorY)
	{
		int ground = FindSolidBelow(leftX + 2, baseFloorY - 6, baseFloorY + 8);
		if (ground < 0)
		{
			return false;
		}

		const int towerWidth = 5;
		const int towerHeight = 9;
		Rectangle area = new(leftX, ground - towerHeight, towerWidth, towerHeight);
		Rectangle fullBounds = new(leftX, ground - towerHeight, towerWidth, towerHeight + 1);
		if (!CanPlaceFortificationArea(area, fullBounds))
		{
			return false;
		}

		for (int dx = 0; dx < towerWidth; dx++)
		{
			PlaceSafeBlock(leftX + dx, ground, spec.TrimTile);
			PlaceSafeBlock(leftX + dx, ground - towerHeight + 1, spec.FrameTile);
			if (dx % 2 == 0)
			{
				PlaceSafeBlock(leftX + dx, ground - towerHeight, spec.TrimTile);
			}
		}

		for (int dy = 1; dy < towerHeight - 1; dy++)
		{
			int wy = ground - dy;
			if (dy != 1 && dy != 2 && dy != 3)
			{
				PlaceSafeBlock(leftX, wy, spec.FrameTile);
				PlaceSafeBlock(leftX + towerWidth - 1, wy, spec.FrameTile);
			}

			for (int dx = 1; dx < towerWidth - 1; dx++)
			{
				PlaceSafeWall(leftX + dx, wy, dy >= towerHeight - 3 ? spec.FenceWall : spec.WallTile);
				if (dy == 4)
				{
					PlaceSafeBlock(leftX + dx, wy, TileID.Platforms);
				}
			}
		}

		WorldGen.PlaceObject(leftX + 2, ground - towerHeight, TileID.Torches, mute: true);
		SyncArea(new Rectangle(leftX - 1, ground - towerHeight - 1, towerWidth + 2, towerHeight + 2));
		return true;
	}

	private static bool BuildTieredBastion(VillageBiomeSpec spec, int leftX, int baseFloorY)
	{
		int ground = FindSolidBelow(leftX + 2, baseFloorY - 6, baseFloorY + 8);
		if (ground < 0)
		{
			return false;
		}

		const int width = 5;
		const int height = 7;
		Rectangle area = new(leftX, ground - height, width, height);
		Rectangle fullBounds = new(leftX, ground - height, width, height + 1);
		if (!CanPlaceFortificationArea(area, fullBounds))
		{
			return false;
		}

		for (int dx = 0; dx < width; dx++)
		{
			PlaceSafeBlock(leftX + dx, ground, spec.TrimTile);
			PlaceSafeBlock(leftX + dx, ground - 3, TileID.Platforms);
			PlaceSafeBlock(leftX + dx, ground - 6, spec.TrimTile);
		}

		for (int dy = 1; dy <= 5; dy++)
		{
			PlaceSafeWall(leftX + 1, ground - dy, spec.WallTile);
			PlaceSafeWall(leftX + 2, ground - dy, spec.WallTile);
			PlaceSafeWall(leftX + 3, ground - dy, spec.WallTile);
		}

		WorldGen.PlaceObject(leftX + 2, ground - 4, TileID.Torches, mute: true);
		SyncArea(new Rectangle(leftX - 1, ground - height - 1, width + 2, height + 2));
		return true;
	}

	private static bool BuildKeepBannerHall(VillageBiomeSpec spec, int leftX, int topY)
	{
		const int keepWidth = 9;
		const int keepHeight = 6;
		int startX = leftX + 2;
		Rectangle area = new(startX, topY, keepWidth, keepHeight);
		Rectangle fullBounds = new(startX, topY - 1, keepWidth, keepHeight + 1);
		if (!CanPlaceFortificationArea(area, fullBounds))
		{
			return false;
		}

		// Build upper Keep / Main Hall crown directly atop the founding house roof.
		for (int dx = 0; dx < keepWidth; dx++)
		{
			PlaceSafeBlock(startX + dx, topY, spec.TrimTile);
			if (dx % 2 == 0)
			{
				PlaceSafeBlock(startX + dx, topY - 1, spec.TrimTile);
			}
		}

		for (int dy = 1; dy < keepHeight; dy++)
		{
			int wy = topY + dy;
			PlaceSafeBlock(startX, wy, spec.FrameTile);
			PlaceSafeBlock(startX + keepWidth - 1, wy, spec.FrameTile);
			for (int dx = 1; dx < keepWidth - 1; dx++)
			{
				PlaceSafeWall(startX + dx, wy, spec.WallTile);
			}
		}

		WorldGen.PlaceObject(startX + keepWidth / 2, topY + keepHeight - 1, TileID.Torches, mute: true);
		SyncArea(new Rectangle(startX - 1, topY - 2, keepWidth + 2, keepHeight + 3));
		return true;
	}

	private static bool CanPlaceFortificationArea(Rectangle area, Rectangle fullBounds)
	{
		if (!WorldGen.InWorld(fullBounds.Left, fullBounds.Top, 8) || !WorldGen.InWorld(fullBounds.Right, fullBounds.Bottom, 8)
			|| VillageBiomeCatalog.IsProtectedStructureNear(fullBounds)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, fullBounds, padding: 2)
			|| HasPlayerIn(fullBounds))
		{
			return false;
		}

		for (int x = area.Left; x < area.Right; x++)
		{
			for (int y = area.Top; y < area.Bottom; y++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasTile || !IsSafeAir(tile) || !IsUnmarked(tile) || VillageOreHistory.IsPlayerModifiedTileOrWall(x, y))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static int FindSolidBelow(int x, int minY, int maxY)
	{
		int start = Math.Max(10, minY);
		int end = Math.Min(Main.maxTilesY - 10, maxY);
		for (int y = start; y <= end; y++)
		{
			if (WorldGen.SolidTile(x, y))
			{
				return y;
			}
		}

		return -1;
	}

	private static void PlaceSafeBlock(int x, int y, ushort tileType)
	{
		if (!WorldGen.InWorld(x, y, 4))
		{
			return;
		}

		Tile tile = Main.tile[x, y];
		if (!tile.HasTile)
		{
			WorldGen.PlaceTile(x, y, tileType, mute: true);
			if (VillageOreHistory.PlacingVillageContent && Main.tile[x, y].HasTile)
			{
				VillageOreHistory.RecordVillageTile(x, y);
			}
		}
	}

	private static void PlaceSafeWall(int x, int y, ushort wallType)
	{
		if (!WorldGen.InWorld(x, y, 4))
		{
			return;
		}

		Tile tile = Main.tile[x, y];
		if (!VillageOreHistory.HasPlayerWall(x, y)
			&& (tile.WallType == WallID.None || VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType)))
		{
			tile.WallType = wallType;
			VillageOreHistory.RecordVillageWall(x, y);
			WorldGen.SquareWallFrame(x, y);
		}
	}

	private static bool IsSafeAir(Tile tile) =>
		tile.LiquidAmount == 0 && !tile.HasActuator
		&& !tile.RedWire && !tile.BlueWire && !tile.GreenWire && !tile.YellowWire;

	private static bool IsUnmarked(Tile tile) =>
		tile.TileColor == PaintID.None && tile.WallColor == PaintID.None
		&& !tile.IsTileInvisible && !tile.IsTileFullbright
		&& !tile.IsWallInvisible && !tile.IsWallFullbright;

	private static bool IsCarvableNaturalBlock(ushort type) =>
		type is TileID.Dirt or TileID.Stone or TileID.Mud or TileID.ClayBlock or TileID.Silt or TileID.Slush
			or TileID.SnowBlock or TileID.IceBlock or TileID.Sand or TileID.HardenedSand or TileID.Sandstone
			or TileID.JungleGrass or TileID.MushroomGrass or TileID.Ash or TileID.AshGrass
			or TileID.Ebonstone or TileID.Crimstone or TileID.Pearlstone
			or TileID.Granite or TileID.Marble;

	private static bool HasPlayerIn(Rectangle area)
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

	private static void SyncArea(Rectangle area)
	{
		if (Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, area.X, area.Y, area.Width, area.Height);
		}
	}
}
