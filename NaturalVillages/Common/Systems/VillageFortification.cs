using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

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
		if (!WorldGen.InWorld(deckArea.Left, deckArea.Top, 8) || !WorldGen.InWorld(deckArea.Right, deckArea.Bottom, 8)
			|| VillageBiomeCatalog.IsProtectedStructureNear(deckArea)
			|| HasPlayerIn(deckArea))
		{
			return false;
		}

		bool changed = false;
		for (int x = startX; x <= endX; x++)
		{
			Tile deck = Main.tile[x, deckY];
			if (!deck.HasTile && IsSafeAir(deck))
			{
				WorldGen.PlaceTile(x, deckY, TileID.PalmWood, mute: true);
				changed = true;
			}

			Tile rail = Main.tile[x, deckY - 1];
			if (!rail.HasTile && rail.WallType == WallID.None && IsSafeAir(rail))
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
					if (post.HasTile)
					{
						break;
					}

					if (post.LiquidAmount > 0 && post.LiquidType != LiquidID.Water)
					{
						break;
					}

					WorldGen.PlaceTile(x, y, TileID.PalmWood, mute: true);
					changed = true;
				}
			}
		}

		if (changed)
		{
			SyncArea(new Rectangle(startX, deckY - 2, span, ForestHouse.OceanStiltDepth + 3));
		}

		return changed;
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

		int topY = Math.Min(leftFloor, rightFloor) - 4;
		int bottomY = Math.Max(leftFloor, rightFloor) + 2;
		Rectangle corridor = new(startX, topY, span, bottomY - topY + 1);
		if (!WorldGen.InWorld(corridor.Left, corridor.Top, 8) || !WorldGen.InWorld(corridor.Right, corridor.Bottom, 8)
			|| VillageBiomeCatalog.IsProtectedStructureNear(corridor)
			|| HasPlayerIn(corridor))
		{
			return false;
		}

		// Verify corridor has no liquids, wires, chests, or non-natural obstacles before building platforms/tunnel.
		for (int x = corridor.Left; x < corridor.Right; x++)
		{
			for (int y = corridor.Top; y < corridor.Bottom; y++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.LiquidAmount != 0 || tile.HasActuator
					|| tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire
					|| (tile.HasTile && TileID.Sets.BasicChest[tile.TileType]))
				{
					return false;
				}
			}
		}

		bool changed = false;
		int currentY = leftFloor;
		for (int x = startX; x <= endX; x++)
		{
			if (currentY < rightFloor)
			{
				currentY++;
			}
			else if (currentY > rightFloor)
			{
				currentY--;
			}

			// Carve a short 3-tile tall natural tunnel if blocked by soft natural cave rock/dirt/mud.
			for (int dy = 1; dy <= 3; dy++)
			{
				int wy = currentY - dy;
				Tile blocker = Main.tile[x, wy];
				if (blocker.HasTile && IsCarvableNaturalBlock(blocker.TileType))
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

		if (changed)
		{
			SyncArea(corridor);
		}

		return changed;
	}

	internal static bool TryBuildTownFortificationStage(VillageBiome biome, Rectangle villageBounds,
		IReadOnlyList<Point> houseOrigins, int stage)
	{
		if (houseOrigins.Count == 0 || stage < 0 || stage >= MaxFortStage)
		{
			return false;
		}

		VillageBiomeSpec spec = VillageBiomeCatalog.Get(biome);
		return spec.FortificationKind switch
		{
			TownFortificationKind.SurfaceFort => BuildSurfaceFortStage(spec, villageBounds, houseOrigins, stage),
			TownFortificationKind.OceanHarborFort => BuildOceanHarborFortStage(spec, houseOrigins, stage),
			_ => BuildUndergroundFortressStage(spec, houseOrigins, stage),
		};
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
		if (!CanPlaceFortificationArea(area))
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
		if (!CanPlaceFortificationArea(area))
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
		if (!CanPlaceFortificationArea(area))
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
		if (!CanPlaceFortificationArea(area))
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

	private static bool CanPlaceFortificationArea(Rectangle area)
	{
		if (!WorldGen.InWorld(area.Left, area.Top, 8) || !WorldGen.InWorld(area.Right, area.Bottom, 8)
			|| VillageBiomeCatalog.IsProtectedStructureNear(area)
			|| HasPlayerIn(area))
		{
			return false;
		}

		for (int x = area.Left; x < area.Right; x++)
		{
			for (int y = area.Top; y < area.Bottom; y++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasTile || tile.LiquidAmount != 0 || tile.HasActuator
					|| tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire)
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
		}
	}

	private static void PlaceSafeWall(int x, int y, ushort wallType)
	{
		if (!WorldGen.InWorld(x, y, 4))
		{
			return;
		}

		Tile tile = Main.tile[x, y];
		if (tile.WallType == WallID.None || VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType))
		{
			tile.WallType = wallType;
			WorldGen.SquareWallFrame(x, y);
		}
	}

	private static bool IsSafeAir(Tile tile) =>
		tile.LiquidAmount == 0 && !tile.HasActuator
		&& !tile.RedWire && !tile.BlueWire && !tile.GreenWire && !tile.YellowWire;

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
