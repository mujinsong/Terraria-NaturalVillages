using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using NaturalVillages.Content.Tiles;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.WorldBuilding;

namespace NaturalVillages.Common.Systems;

internal enum HouseStage
{
	Frame,
	Walls,
	Furnishings,
	Complete
}

internal readonly record struct HouseBlueprint(VillageBiome Primary, VillageBiome Accent)
{
	internal static HouseBlueprint For(VillageBiome primary, VillageBiome? accent = null) =>
		new(primary, accent ?? primary);

	internal bool IsMixed => Primary != Accent;
}

internal readonly record struct RuinedHouse(Point Origin, HouseBlueprint Blueprint);

internal static class ForestHouse
{
	internal const int Width = 13;
	internal const int Height = 8;
	internal const int WorkAreaWidth = 3;
	internal const int RightDoorClearance = 2;
	internal const int FoundationDepth = 12;
	internal const int OceanStiltDepth = 14;
	internal const int BannerHeight = 3;
	internal const int LeftDoorX = 0;
	internal const int RightDoorX = Width - 1;
	internal const int DoorTop = Height - 4;
	internal static readonly Point Home = new(3, Height - 1);
	internal static readonly Point BannerOffset = new(6, 1);

	private const int MaximumRelief = 10;
	private static readonly int[] PostColumns = [2, Width - 3];
	private static readonly Furnishing[] Furniture =
	[
		new(TileID.WorkBenches, new Rectangle(5, Height - 2, 2, 1)),
		new(TileID.Chairs, new Rectangle(8, Height - 3, 1, 2)),
		new(TileID.Torches, new Rectangle(3, Height - 4, 1, 1)),
		new(TileID.Torches, new Rectangle(10, Height - 2, 1, 1)),
		new(TileID.ClosedDoor, new Rectangle(LeftDoorX, DoorTop, 1, 3)),
		new(TileID.ClosedDoor, new Rectangle(RightDoorX, DoorTop, 1, 3)),
	];

	internal static Point? FindSite(StructureMap? structures) =>
		FindSiteForBiome(VillageBiome.Forest, null, structures);

	internal static Point? FindUndergroundSite(Func<Point, bool> canReserve, StructureMap? structures = null) =>
		FindSiteForBiome(VillageBiome.Cave, canReserve, structures);

	internal static Point? FindSiteForBiome(VillageBiome biome, Func<Point, bool>? canReserve,
		StructureMap? structures = null, IReadOnlyList<RuinedHouse>? ruinedHouses = null)
	{
		VillageLayer layer = VillageBiomeCatalog.Get(biome).Layer;
		if (biome == VillageBiome.Forest)
		{
			const int minimumDistance = 110;
			const int maximumDistance = 720;
			int surface = (int)Main.worldSurface;
			for (int distance = minimumDistance; distance <= maximumDistance; distance++)
			{
				Point? site = FindSurfaceSite(Main.spawnTileX + distance, surface, biome, canReserve, structures, ruinedHouses)
					?? FindSurfaceSite(Main.spawnTileX - distance, surface, biome, canReserve, structures, ruinedHouses);
				if (site.HasValue)
				{
					return site;
				}
			}

			return null;
		}

		if (biome == VillageBiome.Ocean)
		{
			return FindOceanSite(canReserve, structures, ruinedHouses);
		}

		if (layer == VillageLayer.Surface)
		{
			return FindBiomeSurfaceSite(biome, canReserve, structures, ruinedHouses);
		}

		if (layer == VillageLayer.Underworld)
		{
			return FindUnderworldSite(canReserve, structures, ruinedHouses);
		}

		return FindBiomeUndergroundSite(biome, canReserve, structures, ruinedHouses);
	}

	internal static Rectangle PlotBounds(Point origin) =>
		new(origin.X - WorkAreaWidth, origin.Y, Width + WorkAreaWidth, Height + FoundationDepth);

	internal static Point? FindNewSite(Point around, bool underground, Func<Point, bool> canReserve, StructureMap? structures = null) =>
		FindNewSite([around], underground, canReserve, structures);

	internal static Point? FindNewSite(IReadOnlyList<Point> anchors, bool underground, Func<Point, bool> canReserve,
		StructureMap? structures = null) =>
		FindNewSiteForBiome(anchors, underground ? VillageBiome.Cave : VillageBiome.Forest, canReserve, structures);

	internal static Point? FindNewSiteForBiome(IReadOnlyList<Point> anchors, VillageBiome biome,
		Func<Point, bool> canReserve, StructureMap? structures = null, IReadOnlyList<RuinedHouse>? ruinedHouses = null) =>
		FindNewSiteForBiomeWithPreparation(anchors, biome, canReserve, structures, ruinedHouses, out _);

	internal static Point? FindNewSiteForBiomeWithPreparation(IReadOnlyList<Point> anchors, VillageBiome biome,
		Func<Point, bool> canReserve, StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses, out bool usedCompactClear)
	{
		usedCompactClear = false;
		if (anchors.Count == 0)
		{
			return null;
		}

		Point coreAnchor = anchors[0];
		var orderedAnchors = new List<Point>(anchors);
		orderedAnchors.Sort((a, b) =>
		{
			int da = (a.X - coreAnchor.X) * (a.X - coreAnchor.X) + (a.Y - coreAnchor.Y) * (a.Y - coreAnchor.Y);
			int db = (b.X - coreAnchor.X) * (b.X - coreAnchor.X) + (b.Y - coreAnchor.Y) * (b.Y - coreAnchor.Y);
			return da.CompareTo(db);
		});

		int surface = (int)Main.worldSurface;
		VillageLayer layer = VillageBiomeCatalog.Get(biome).Layer;
		if (layer == VillageLayer.Surface)
		{
			// Pass 1: tight clearings around coreAnchor without clearing trees.
			ReadOnlySpan<(int BandRadius, int CoreLimitX)> gentleTiers =
			[
				(28, 42),
				(48, 68),
			];
			if (SearchSurfaceTiers(orderedAnchors, coreAnchor, surface, biome, canReserve, structures, ruinedHouses, gentleTiers, allowCompactClear: false) is Point gentle)
			{
				return gentle;
			}

			// Pass 2: compact neighborhood settlement (allows trimming unowned natural surface trees/shrubs).
			ReadOnlySpan<(int BandRadius, int CoreLimitX)> compactClearTiers =
			[
				(42, 60),
				(80, 110),
				(130, 165),
				(180, 220),
			];
			if (SearchSurfaceTiers(orderedAnchors, coreAnchor, surface, biome, canReserve, structures, ruinedHouses, compactClearTiers, allowCompactClear: true) is Point cleared)
			{
				usedCompactClear = true;
				return cleared;
			}

			return null;
		}

		int layerFirstY = layer == VillageLayer.Underworld
			? Math.Max(surface + Height + 16, Main.maxTilesY - 195)
			: surface + Height + 8;
		int layerLastY = layer == VillageLayer.Underworld
			? Main.maxTilesY - 52
			: Main.maxTilesY - 220;

		// Pass 1: tight natural cave pockets around coreAnchor.
		ReadOnlySpan<(int HorizontalRadius, int VerticalRadius, int CoreLimitX, int CoreLimitY)> gentleCaveTiers =
		[
			(32, 16, 56, 26),
			(60, 28, 92, 42),
		];
		if (SearchCaveTiers(orderedAnchors, coreAnchor, layerFirstY, layerLastY, biome, canReserve, structures, ruinedHouses, gentleCaveTiers, allowCompactClear: false) is Point gentleCave)
		{
			return gentleCave;
		}

		// Pass 2: compact cavern cluster (safely carves unowned natural rock/dirt/mud pockets when open shelves are scarce).
		ReadOnlySpan<(int HorizontalRadius, int VerticalRadius, int CoreLimitX, int CoreLimitY)> compactCaveTiers =
		[
			(42, 20, 76, 36),
			(84, 38, 136, 60),
			(136, 60, 196, 86),
			(200, 86, 260, 110),
		];
		if (SearchCaveTiers(orderedAnchors, coreAnchor, layerFirstY, layerLastY, biome, canReserve, structures, ruinedHouses, compactCaveTiers, allowCompactClear: true) is Point carvedCave)
		{
			usedCompactClear = true;
			return carvedCave;
		}

		return null;
	}

	private static Point? SearchSurfaceTiers(List<Point> orderedAnchors, Point coreAnchor, int surface, VillageBiome biome,
		Func<Point, bool> canReserve, StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses,
		ReadOnlySpan<(int BandRadius, int CoreLimitX)> tiers, bool allowCompactClear)
	{
		var visitedColumns = new HashSet<int>();
		foreach ((int maxDistance, int coreLimitX) in tiers)
		{
			for (int distance = 0; distance <= maxDistance; distance++)
			{
				foreach (Point anchor in orderedAnchors)
				{
					int rightColumn = anchor.X + distance;
					if (Math.Abs(rightColumn - coreAnchor.X) <= coreLimitX
						&& visitedColumns.Add(rightColumn)
						&& FindSurfaceSiteForExpansion(rightColumn, surface, biome, canReserve, structures, ruinedHouses, allowCompactClear) is Point rightSite)
					{
						return rightSite;
					}

					if (distance > 0)
					{
						int leftColumn = anchor.X - distance;
						if (Math.Abs(leftColumn - coreAnchor.X) <= coreLimitX
							&& visitedColumns.Add(leftColumn)
							&& FindSurfaceSiteForExpansion(leftColumn, surface, biome, canReserve, structures, ruinedHouses, allowCompactClear) is Point leftSite)
						{
							return leftSite;
						}
					}
				}
			}
		}

		return null;
	}

	private static Point? SearchCaveTiers(List<Point> orderedAnchors, Point coreAnchor, int layerFirstY, int layerLastY,
		VillageBiome biome, Func<Point, bool> canReserve, StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses,
		ReadOnlySpan<(int HorizontalRadius, int VerticalRadius, int CoreLimitX, int CoreLimitY)> tiers, bool allowCompactClear)
	{
		foreach ((int horizontalRadius, int verticalRadius, int coreLimitX, int coreLimitY) in tiers)
		{
			var visited = new HashSet<(int Column, int BandAnchorY)>();
			for (int distance = 0; distance <= horizontalRadius; distance++)
			{
				foreach (Point anchor in orderedAnchors)
				{
					int firstGround = Math.Max(layerFirstY, Math.Max(anchor.Y - verticalRadius, coreAnchor.Y - coreLimitY));
					int lastGround = Math.Min(layerLastY, Math.Min(anchor.Y + verticalRadius, coreAnchor.Y + coreLimitY));
					if (firstGround > lastGround)
					{
						continue;
					}

					int anchorBucket = anchor.Y / 8;
					int rightColumn = anchor.X + distance;
					if (Math.Abs(rightColumn - coreAnchor.X) <= coreLimitX
						&& visited.Add((rightColumn, anchorBucket))
						&& FindCaveSite(rightColumn, firstGround, lastGround, biome, canReserve, structures, anchor.Y, ruinedHouses, allowCompactClear) is Point rightSite)
					{
						return rightSite;
					}

					if (distance > 0)
					{
						int leftColumn = anchor.X - distance;
						if (Math.Abs(leftColumn - coreAnchor.X) <= coreLimitX
							&& visited.Add((leftColumn, anchorBucket))
							&& FindCaveSite(leftColumn, firstGround, lastGround, biome, canReserve, structures, anchor.Y, ruinedHouses, allowCompactClear) is Point leftSite)
						{
							return leftSite;
						}
					}
				}
			}
		}

		return null;
	}

	private static Point? FindSurfaceSiteForExpansion(int column, int surface, VillageBiome villageBiome,
		Func<Point, bool>? canReserve, StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses, bool allowCompactClear = false)
	{
		if (villageBiome == VillageBiome.Ocean)
		{
			return FindOceanSiteInColumn(column, surface, canReserve, structures, ruinedHouses);
		}

		// Allow expansion onto spread-biome ground too (e.g. Desert village expanding into Crimson sand).
		if (FindSurfaceSite(column, surface, villageBiome, canReserve, structures, ruinedHouses, allowCompactClear) is Point nativeSite)
		{
			return nativeSite;
		}

		if (!CanSearchColumn(column))
		{
			return null;
		}

		int firstY = Math.Max(20 + Height + MaximumRelief + 2, surface - 180);
		int ground = FindSurface(column, firstY, surface, ruinedHouses);
		if (ground < 0)
		{
			return null;
		}

		VillageBiome local = VillageBiomeCatalog.DetectBiomeAt(column, ground);
		if (local != villageBiome && VillageBiomeCatalog.Get(local).Layer == VillageLayer.Surface
			&& local is VillageBiome.Corruption or VillageBiome.Crimson or VillageBiome.Hallow or VillageBiome.Graveyard)
		{
			return FindSiteAboveGround(column, ground, local, canReserve, structures, ruinedHouses, allowCompactClear);
		}

		return null;
	}

	private static Point? FindBiomeSurfaceSite(VillageBiome biome, Func<Point, bool>? canReserve,
		StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		int surface = (int)Main.worldSurface;
		int step = 8;
		int leftBound = 80;
		int rightBound = Main.maxTilesX - 80;
		for (int x = leftBound; x <= rightBound; x += step)
		{
			if (!CanSearchColumn(x))
			{
				continue;
			}

			int firstY = Math.Max(20 + Height + MaximumRelief + 2, surface - 180);
			int ground = FindSurface(x, firstY, surface, ruinedHouses);
			if (ground < 0 || !VillageBiomeCatalog.IsGroundForBiome(Main.tile[x, ground], biome))
			{
				continue;
			}

			if (VillageBiomeCatalog.DetectBiomeAt(x, ground) != biome)
			{
				continue;
			}

			if (FindSiteAboveGround(x, ground, biome, canReserve, structures, ruinedHouses) is Point site)
			{
				return site;
			}
		}

		return null;
	}

	private static Point? FindOceanSite(Func<Point, bool>? canReserve, StructureMap? structures,
		IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		int surface = (int)Main.worldSurface;
		// Check both west and east ocean coastlines.
		for (int offset = 60; offset <= 340; offset += 6)
		{
			Point? west = FindOceanSiteInColumn(offset, surface, canReserve, structures, ruinedHouses);
			if (west.HasValue)
			{
				return west;
			}

			Point? east = FindOceanSiteInColumn(Main.maxTilesX - offset, surface, canReserve, structures, ruinedHouses);
			if (east.HasValue)
			{
				return east;
			}
		}

		return null;
	}

	private static Point? FindOceanSiteInColumn(int center, int surface, Func<Point, bool>? canReserve,
		StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (!CanSearchColumn(center) || !VillageBiomeCatalog.IsOceanColumn(center))
		{
			return null;
		}

		int firstY = Math.Max(20 + Height + MaximumRelief + 2, surface - 160);
		int ground = FindSurface(center, firstY, surface + 35, ruinedHouses);
		if (ground < 0 || !VillageBiomeCatalog.IsGroundForBiome(Main.tile[center, ground], VillageBiome.Ocean))
		{
			return null;
		}

		// Find highest water surface above ground so stilt houses sit safely dry above the waves.
		int waterSurface = ground;
		for (int y = ground - 1; y >= Math.Max(20, ground - OceanStiltDepth); y--)
		{
			if (Main.tile[center, y].LiquidAmount > 0 && Main.tile[center, y].LiquidType == LiquidID.Water)
			{
				waterSurface = y;
			}
			else if (waterSurface < ground)
			{
				break;
			}
		}

		int left = center - Width / 2;
		int highestFloorSupport = waterSurface;
		int lowestSeabed = ground;
		for (int x = left - WorkAreaWidth; x < left + Width + RightDoorClearance; x++)
		{
			int colGround = FindSurface(x, ground - MaximumRelief, ground + OceanStiltDepth, ruinedHouses);
			if (colGround < 0 || !VillageBiomeCatalog.IsGroundForBiome(Main.tile[x, colGround], VillageBiome.Ocean))
			{
				return null;
			}

			lowestSeabed = Math.Max(lowestSeabed, colGround);
			highestFloorSupport = Math.Min(highestFloorSupport, colGround);
		}

		if (lowestSeabed - highestFloorSupport > OceanStiltDepth)
		{
			return null;
		}

		int floorTop = Math.Min(highestFloorSupport, waterSurface) - 1;
		Point origin = new(left, floorTop - (Height - 1));
		if (WorldGen.InWorld(origin.X, origin.Y, 20)
			&& !VillageBiomeCatalog.IsProtectedStructureNear(PlotBounds(origin))
			&& (canReserve is null || canReserve(origin))
			&& CanReserve(origin, VillageBiome.Ocean, trimGrowth: true, ruinedHouses)
			&& VillageSystem.CanPlaceInStructures(structures, PlotBounds(origin), padding: 2))
		{
			return origin;
		}

		return null;
	}

	private static Point? FindBiomeUndergroundSite(VillageBiome biome, Func<Point, bool>? canReserve,
		StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		int firstGround = (int)Main.worldSurface + Height + 16;
		int lastGround = Main.maxTilesY - 220;
		if (biome == VillageBiome.Cave)
		{
			const int searchRadius = 720;
			int center = Main.maxTilesX / 2;
			Point? site = FindCaveSite(center, firstGround, lastGround, biome, canReserve, structures, null, ruinedHouses);
			for (int distance = 1; !site.HasValue && distance <= searchRadius; distance++)
			{
				site = FindCaveSite(center + distance, firstGround, lastGround, biome, canReserve, structures, null, ruinedHouses)
					?? FindCaveSite(center - distance, firstGround, lastGround, biome, canReserve, structures, null, ruinedHouses);
			}

			return site;
		}

		// Scan across the world at stride 10 for specific underground biomes.
		for (int x = 100; x < Main.maxTilesX - 100; x += 10)
		{
			if (FindCaveSite(x, firstGround, lastGround, biome, canReserve, structures, null, ruinedHouses) is Point found)
			{
				return found;
			}
		}

		return null;
	}

	private static Point? FindUnderworldSite(Func<Point, bool>? canReserve, StructureMap? structures,
		IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		int firstGround = Main.maxTilesY - 190;
		int lastGround = Main.maxTilesY - 52;
		int center = Main.maxTilesX / 2;
		for (int distance = 0; distance <= Main.maxTilesX / 2 - 120; distance += 8)
		{
			Point? right = FindCaveSite(center + distance, firstGround, lastGround, VillageBiome.Underworld,
				canReserve, structures, null, ruinedHouses);
			if (right.HasValue)
			{
				return right;
			}

			if (distance > 0)
			{
				Point? left = FindCaveSite(center - distance, firstGround, lastGround, VillageBiome.Underworld,
					canReserve, structures, null, ruinedHouses);
				if (left.HasValue)
				{
					return left;
				}
			}
		}

		return null;
	}

	private static bool CanSearchColumn(int center)
	{
		int left = center - Width / 2;
		return left >= 36 && left + Width + RightDoorClearance < Main.maxTilesX - 36;
	}

	private static Point? FindSurfaceSite(int center, int surface, VillageBiome biome, Func<Point, bool>? canReserve,
		StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses, bool allowCompactClear = false)
	{
		if (!CanSearchColumn(center))
		{
			return null;
		}

		int firstY = Math.Max(20 + Height + MaximumRelief + 2, surface - 180);
		if (firstY > surface)
		{
			return null;
		}

		int ground = FindSurface(center, firstY, surface, ruinedHouses);
		return ground < 0 ? null : FindSiteAboveGround(center, ground, biome, canReserve, structures, ruinedHouses, allowCompactClear);
	}

	private static Point? FindCaveSite(int center, int firstGround, int lastGround, VillageBiome biome,
		Func<Point, bool>? canReserve, StructureMap? structures, int? preferredY = null,
		IReadOnlyList<RuinedHouse>? ruinedHouses = null, bool allowCompactClear = false)
	{
		if (!CanSearchColumn(center) || firstGround > lastGround)
		{
			return null;
		}

		Point? bestSite = null;
		int bestVerticalDistance = int.MaxValue;
		int openHeight = 0;
		for (int y = Math.Max(20, firstGround - Height - MaximumRelief); y <= lastGround; y++)
		{
			Tile tile = Main.tile[center, y];
			bool removableTile = IsRemovableRuinTile(center, y, ruinedHouses);
			bool removableWall = IsRemovableRuinWall(center, y, ruinedHouses);
			bool canClearCaveTile = allowCompactClear && tile.HasTile && !removableTile
				&& VillageFortification.IsCarvableNaturalTile(center, y, tile);
			if ((!tile.HasTile || removableTile || canClearCaveTile)
				&& (removableWall || VillageBiomeCatalog.IsBackgroundForBiome(tile, biome))
				&& !HasOtherObstruction(tile))
			{
				if (canClearCaveTile && VillageBiomeCatalog.IsGroundForBiome(tile, biome)
					&& y >= firstGround && openHeight == 0
					&& (biome == VillageBiome.Cave || biome == VillageBiome.Underworld || VillageBiomeCatalog.DetectBiomeAt(center, y) == biome)
					&& FindSiteAboveGround(center, y, biome, canReserve, structures, ruinedHouses, allowCompactClear: true) is Point carvedSite)
				{
					int dist = preferredY is int pY ? Math.Abs(carvedSite.Y + Height / 2 - pY) : 0;
					if (dist < bestVerticalDistance)
					{
						bestVerticalDistance = dist;
						bestSite = carvedSite;
						if (preferredY is null)
						{
							return carvedSite;
						}
					}
				}

				if (!canClearCaveTile)
				{
					openHeight++;
					continue;
				}
			}

			if (y >= firstGround && (openHeight >= Height || allowCompactClear) && VillageBiomeCatalog.IsGroundForBiome(tile, biome)
				&& (biome == VillageBiome.Cave || biome == VillageBiome.Underworld || VillageBiomeCatalog.DetectBiomeAt(center, y) == biome)
				&& FindSiteAboveGround(center, y, biome, canReserve, structures, ruinedHouses, allowCompactClear) is Point site)
			{
				if (preferredY is not int targetY)
				{
					return site;
				}

				int verticalDistance = Math.Abs(site.Y + Height / 2 - targetY);
				if (verticalDistance < bestVerticalDistance)
				{
					bestVerticalDistance = verticalDistance;
					bestSite = site;
				}
			}

			openHeight = 0;
		}

		return bestSite;
	}

	private static Point? FindSiteAboveGround(int center, int ground, VillageBiome biome, Func<Point, bool>? canReserve,
		StructureMap? structures, IReadOnlyList<RuinedHouse>? ruinedHouses = null, bool allowCompactClear = false)
	{
		int left = center - Width / 2;
		int highest = ground;
		int lowest = ground;
		for (int x = left - WorkAreaWidth; x < left + Width + RightDoorClearance; x++)
		{
			int groundY = FindSurface(x, ground - MaximumRelief, ground + MaximumRelief, ruinedHouses);
			if (groundY < 0 || !VillageBiomeCatalog.IsGroundForBiome(Main.tile[x, groundY], biome))
			{
				return null;
			}

			highest = Math.Min(highest, groundY);
			lowest = Math.Max(lowest, groundY);
		}

		if (lowest - highest > MaximumRelief)
		{
			return null;
		}

		for (int clearance = 1; clearance <= 2; clearance++)
		{
			Point origin = new(left, highest - (Height - 1) - clearance);
			if (WorldGen.InWorld(origin.X, origin.Y, 20)
				&& !VillageBiomeCatalog.IsProtectedStructureNear(PlotBounds(origin))
				&& (canReserve is null || canReserve(origin))
				&& CanReserve(origin, biome, trimGrowth: true, ruinedHouses, allowCompactClear)
				&& VillageSystem.CanPlaceInStructures(structures, PlotBounds(origin), padding: 2))
			{
				return origin;
			}
		}

		return null;
	}

	private static int FindSurface(int x, int firstY, int lastY, IReadOnlyList<RuinedHouse>? ruinedHouses = null)
	{
		int start = Math.Max(10, firstY);
		int end = Math.Min(Main.maxTilesY - 10, lastY);
		for (int y = start; y <= end; y++)
		{
			Tile tile = Main.tile[x, y];
			if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
				&& !IsRemovableRuinTile(x, y, ruinedHouses))
			{
				return y;
			}
		}

		return -1;
	}

	internal static int FindGroundY(int x, Point origin) => FindSiteGroundY(x, origin, VillageBiome.Forest);

	internal static int FindSiteGroundY(int x, Point origin, bool underground) =>
		FindSiteGroundY(x, origin, underground ? VillageBiome.Cave : VillageBiome.Forest);

	internal static int FindSiteGroundY(int x, Point origin, VillageBiome biome)
	{
		int maxDepth = biome == VillageBiome.Ocean ? OceanStiltDepth : FoundationDepth;
		int firstY = origin.Y + Height;
		int endY = Math.Min(Main.maxTilesY - 8, firstY + maxDepth);
		for (int y = firstY; y < endY; y++)
		{
			if (VillageBiomeCatalog.IsGroundForBiome(Main.tile[x, y], biome))
			{
				return y;
			}
		}

		return -1;
	}

	internal static int FindSiteGroundY(int x, Point origin, HouseBlueprint blueprint)
	{
		int maxDepth = blueprint.Primary == VillageBiome.Ocean ? OceanStiltDepth : FoundationDepth;
		int firstY = origin.Y + Height;
		int endY = Math.Min(Main.maxTilesY - 8, firstY + maxDepth);
		for (int y = firstY; y < endY; y++)
		{
			if (VillageBiomeCatalog.IsConstructionGroundForBlueprint(Main.tile[x, y], blueprint))
			{
				return y;
			}
		}

		return -1;
	}

	private static bool CanReserve(Point origin, VillageBiome biome, bool trimGrowth, IReadOnlyList<RuinedHouse>? ruinedHouses,
		bool allowCompactClear = false)
	{
		bool underground = VillageBiomeCatalog.IsUndergroundLayer(biome);
		HouseBlueprint blueprint = HouseBlueprint.For(biome);
		if (!HasFoundation(origin, blueprint, strictGround: true, requireGrass: biome == VillageBiome.Forest)
			|| !CanUseFootings(origin, HouseStage.Frame, blueprint, existingPosts: false, trimGrowth, ruinedHouses, strictGround: true, allowCompactClear))
		{
			return false;
		}

		for (int x = -WorkAreaWidth; x < Width + RightDoorClearance; x++)
		{
			int firstRow = x < 0 || x >= Width ? Height - 3 : 0;
			for (int y = firstRow; y < Height; y++)
			{
				int worldX = origin.X + x;
				int worldY = origin.Y + y;
				Tile tile = Main.tile[worldX, worldY];
				bool isPlayerWall = VillageOreHistory.HasPlayerWall(worldX, worldY);
				bool isPlayerTile = VillageOreHistory.HasPlayerTile(worldX, worldY);
				bool removableTile = IsRemovableRuinTile(worldX, worldY, ruinedHouses)
					|| (x >= 0 && x < Width && IsReplaceableVillageConnectorTile(worldX, worldY, tile));
				bool removableWall = IsRemovableRuinWall(worldX, worldY, ruinedHouses);
				bool canTrim = trimGrowth && (x >= 0 && x < Width ? IsFrame(x, y) || allowCompactClear : allowCompactClear)
					&& (IsWildGrowth(worldX, worldY, tile) || (allowCompactClear && !underground && IsTrimmableNaturalVegetation(worldX, worldY, tile)));
				bool canCarveCave = allowCompactClear && underground && !isPlayerTile && !isPlayerWall && tile.HasTile
					&& VillageFortification.IsCarvableNaturalTile(worldX, worldY, tile);
				if (isPlayerWall
					|| (!removableWall && !VillageBiomeCatalog.IsBackgroundForBiome(tile, biome))
					|| HasOtherObstruction(tile)
					|| (tile.HasTile && !canTrim && !removableTile && !canCarveCave))
				{
					return false;
				}
			}
		}

		if (underground)
		{
			Rectangle bounds = PlotBounds(origin);
			for (int x = bounds.Left; x < bounds.Right; x++)
			{
				for (int y = bounds.Top; y < bounds.Bottom; y++)
				{
					if (VillageOreHistory.HasPlayerWall(x, y)
						|| (!IsRemovableRuinWall(x, y, ruinedHouses)
							&& !VillageBiomeCatalog.IsBackgroundForBiome(Main.tile[x, y], biome)))
					{
						return false;
					}
				}
			}
		}

		return true;
	}

	private static bool HasFoundation(Point origin, HouseBlueprint blueprint, bool strictGround = false, bool requireGrass = false)
	{
		int grassTiles = 0;
		for (int x = 0; x < Width; x++)
		{
			int worldX = origin.X + x;
			int ground = strictGround
				? FindSiteGroundY(worldX, origin, blueprint.Primary)
				: FindSiteGroundY(worldX, origin, blueprint);
			if (ground < 0)
			{
				return false;
			}

			if (Main.tile[worldX, ground].TileType == TileID.Grass)
			{
				grassTiles++;
			}
		}

		return !requireGrass || grassTiles >= 2;
	}

	private static bool CanUseFootings(Point origin, HouseStage stage, HouseBlueprint blueprint,
		bool existingPosts, bool trimGrowth, IReadOnlyList<RuinedHouse>? ruinedHouses, bool strictGround = false,
		bool allowCompactClear = false)
	{
		VillageBiome biome = blueprint.Primary;
		bool underground = VillageBiomeCatalog.IsUndergroundLayer(biome);
		ushort postTile = VillageBiomeCatalog.Get(biome).FrameTile;
		bool allowWaterBelow = biome == VillageBiome.Ocean;

		foreach (int postColumn in PostColumns)
		{
			int x = origin.X + postColumn;
			int ground = strictGround ? FindSiteGroundY(x, origin, biome) : FindSiteGroundY(x, origin, blueprint);
			if (ground < 0)
			{
				return false;
			}

			for (int y = origin.Y + Height; y < ground; y++)
			{
				Tile tile = Main.tile[x, y];
				bool isPlayerWall = VillageOreHistory.HasPlayerWall(x, y);
				bool isPlayerTile = VillageOreHistory.HasPlayerTile(x, y);
				bool plannedPost = existingPosts && !isPlayerTile && IsSolidFrameBlock(tile, postTile);
				bool removableTile = stage == HouseStage.Frame && (IsRemovableRuinTile(x, y, ruinedHouses)
					|| IsReplaceableVillageConnectorTile(x, y, tile));
				bool removableWall = stage == HouseStage.Frame && IsRemovableRuinWall(x, y, ruinedHouses);
				bool canTrim = trimGrowth && stage == HouseStage.Frame
					&& (IsWildGrowth(x, y, tile) || (allowCompactClear && !underground && IsTrimmableNaturalVegetation(x, y, tile)));
				bool canCarveCave = allowCompactClear && underground && stage == HouseStage.Frame && !isPlayerTile && !isPlayerWall
					&& tile.HasTile && VillageFortification.IsCarvableNaturalTile(x, y, tile);
				bool obstruction = allowWaterBelow ? HasNonWaterObstruction(tile) : HasOtherObstruction(tile);
				bool validBackground = strictGround
					? VillageBiomeCatalog.IsBackgroundForBiome(tile, biome)
					: VillageBiomeCatalog.IsConstructionBackgroundForBlueprint(tile, blueprint);
				if (isPlayerWall
					|| (!removableWall && !validBackground)
					|| obstruction
					|| (tile.HasTile && !plannedPost && !canTrim && !removableTile && !canCarveCave)
					|| (stage > HouseStage.Frame && !plannedPost))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool HasOtherObstruction(Tile tile)
	{
		return tile.LiquidAmount != 0 || tile.HasActuator
			|| tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire;
	}

	private static bool HasNonWaterObstruction(Tile tile)
	{
		return (tile.LiquidAmount != 0 && tile.LiquidType != LiquidID.Water) || tile.HasActuator
			|| tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire;
	}

	private static bool IsSolidFrameBlock(Tile tile, ushort expectedTile) =>
		tile.HasUnactuatedTile && tile.TileType == expectedTile && !tile.IsHalfBlock && tile.Slope == SlopeType.Solid;

	internal static bool IsTrimmableNaturalVegetation(int x, int y, Tile tile)
	{
		if (!tile.HasUnactuatedTile || tile.TileColor != PaintID.None || tile.IsTileInvisible || tile.IsTileFullbright
			|| VillageOreHistory.HasPlayerTile(x, y) || VillageBiomeCatalog.IsProtectedStructureTile(x, y, tile))
		{
			return false;
		}

		return tile.TileType is TileID.Trees or TileID.VanityTreeSakura or TileID.VanityTreeYellowWillow
			or TileID.PalmTree or TileID.Cactus or TileID.Vines or TileID.CrimsonVines or TileID.JungleVines
			or TileID.HallowedVines or TileID.MushroomVines or TileID.AshVines
			or TileID.Saplings or TileID.LargePiles or TileID.LargePiles2 or TileID.SmallPiles
			|| IsWildGrowth(x, y, tile);
	}

	internal static bool IsWildGrowth(int x, int y, Tile tile)
	{
		if (!tile.HasUnactuatedTile || tile.TileColor != PaintID.None || tile.IsTileInvisible || tile.IsTileFullbright
			|| tile.TileType is not (TileID.Plants or TileID.Plants2 or TileID.JunglePlants or TileID.JunglePlants2
				or TileID.CorruptPlants or TileID.CrimsonPlants or TileID.HallowedPlants or TileID.HallowedPlants2
				or TileID.MushroomPlants or TileID.AshPlants))
		{
			return false;
		}

		Tile ground = Main.tile[x, y + 1];
		return ground.HasUnactuatedTile && Main.tileSolid[ground.TileType];
	}

	internal static bool CanAdvance(Point origin, HouseStage stage) =>
		CanAdvanceBlueprint(origin, stage, HouseBlueprint.For(VillageBiome.Forest));

	internal static bool CanAdvanceInSite(Point origin, HouseStage stage, bool underground) =>
		CanAdvanceBlueprint(origin, stage, HouseBlueprint.For(underground ? VillageBiome.Cave : VillageBiome.Forest));

	internal static bool CanAdvanceBlueprint(Point origin, HouseStage stage, HouseBlueprint blueprint,
		IReadOnlyList<RuinedHouse>? ruinedHouses = null) =>
		CanAdvanceBlueprintCompact(origin, stage, blueprint, ruinedHouses, allowCompactClear: false);

	internal static bool CanAdvanceBlueprintCompact(Point origin, HouseStage stage, HouseBlueprint blueprint,
		IReadOnlyList<RuinedHouse>? ruinedHouses, bool allowCompactClear)
	{
		Rectangle plot = PlotBounds(origin);
		if (VillageBiomeCatalog.IsProtectedStructureNear(plot)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, plot, padding: 2))
		{
			return false;
		}

		VillageBiome biome = blueprint.Primary;
		bool underground = VillageBiomeCatalog.IsUndergroundLayer(biome);
		bool trimGrowth = !underground;
		bool compactFrame = allowCompactClear && stage == HouseStage.Frame;
		if (!HasFoundation(origin, blueprint)
			|| !CanUseFootings(origin, stage, blueprint, existingPosts: true, trimGrowth, ruinedHouses, strictGround: false, allowCompactClear: compactFrame))
		{
			return false;
		}

		bool allowWaterBelow = blueprint.Primary == VillageBiome.Ocean;
		int maxPostDepth = allowWaterBelow ? OceanStiltDepth : FoundationDepth;
		Rectangle work = new(origin.X * 16, origin.Y * 16, Width * 16, (Height + maxPostDepth) * 16);
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && player.Hitbox.Intersects(work))
			{
				return false;
			}
		}

		Rectangle openLeftDoor = stage == HouseStage.Furnishings ? GetOpenDoorBounds(origin, LeftDoorX) : Rectangle.Empty;
		Rectangle openRightDoor = stage == HouseStage.Furnishings ? GetOpenDoorBounds(origin, RightDoorX) : Rectangle.Empty;
		int minX = compactFrame ? -WorkAreaWidth : 0;
		int maxX = compactFrame ? Width + RightDoorClearance : Width;
		for (int y = 0; y < Height; y++)
		{
			for (int x = minX; x < maxX; x++)
			{
				if (x < 0 || x >= Width)
				{
					if (y < Height - 3)
					{
						continue;
					}
				}

				int worldX = origin.X + x;
				int worldY = origin.Y + y;
				Tile tile = Main.tile[worldX, worldY];
				if (HasOtherObstruction(tile))
				{
					return false;
				}

				if (x < 0 || x >= Width)
				{
					if (tile.HasTile && !(trimGrowth && IsTrimmableNaturalVegetation(worldX, worldY, tile))
						&& !(underground && !VillageOreHistory.HasPlayerTile(worldX, worldY) && VillageFortification.IsCarvableNaturalTile(worldX, worldY, tile)))
					{
						return false;
					}

					continue;
				}

				bool frame = IsFrame(x, y);
				int plannedTile = frame ? GetPlannedFrameTile(x, y, blueprint) : GetFurnitureTile(x, y, stage);
				if (openLeftDoor.Contains(worldX, worldY) || openRightDoor.Contains(worldX, worldY))
				{
					plannedTile = TileID.OpenDoor;
				}

				ushort plannedWall = IsInterior(x, y) ? GetPlannedWall(x, y, blueprint) : WallID.None;
				bool isPlayerTile = VillageOreHistory.HasPlayerTile(worldX, worldY);
				bool isPlayerWall = VillageOreHistory.HasPlayerWall(worldX, worldY);
				bool removableTile = stage == HouseStage.Frame && (IsRemovableRuinTile(worldX, worldY, ruinedHouses)
					|| IsReplaceableVillageConnectorTile(worldX, worldY, tile));
				bool removableWall = stage == HouseStage.Frame && IsRemovableRuinWall(worldX, worldY, ruinedHouses);
				bool canTrim = trimGrowth && stage == HouseStage.Frame
					&& ((frame && IsWildGrowth(worldX, worldY, tile)) || (compactFrame && IsTrimmableNaturalVegetation(worldX, worldY, tile)));
				bool canCarveCave = compactFrame && underground && !isPlayerTile && !isPlayerWall
					&& tile.HasTile && VillageFortification.IsCarvableNaturalTile(worldX, worldY, tile);
				bool validPlannedTile = !isPlayerTile && (frame
					? IsSolidFrameBlock(tile, (ushort)plannedTile)
					: tile.HasUnactuatedTile && tile.TileType == plannedTile);
				bool wallAllowed = !isPlayerWall && (stage == HouseStage.Furnishings && plannedWall != WallID.None
					? tile.WallType == plannedWall
					: removableWall || VillageBiomeCatalog.IsConstructionBackgroundForBlueprint(tile, blueprint)
						|| stage >= HouseStage.Walls && tile.WallType == plannedWall);
				if ((tile.HasTile && !validPlannedTile && !canTrim && !removableTile && !canCarveCave)
					|| (frame && stage > HouseStage.Frame && !validPlannedTile)
					|| !wallAllowed)
				{
					return false;
				}
			}
		}

		return true;
	}

	internal static bool BuildStage(Point origin, HouseStage stage) =>
		BuildBlueprintStage(origin, stage, HouseBlueprint.For(VillageBiome.Forest));

	internal static bool BuildSiteStage(Point origin, HouseStage stage, bool underground) =>
		BuildBlueprintStage(origin, stage, HouseBlueprint.For(underground ? VillageBiome.Cave : VillageBiome.Forest));

	internal static bool BuildBlueprintStage(Point origin, HouseStage stage, HouseBlueprint blueprint,
		IReadOnlyList<RuinedHouse>? ruinedHouses = null) =>
		BuildBlueprintStageCompact(origin, stage, blueprint, ruinedHouses, allowCompactClear: false);

	internal static bool BuildBlueprintStageCompact(Point origin, HouseStage stage, HouseBlueprint blueprint,
		IReadOnlyList<RuinedHouse>? ruinedHouses, bool allowCompactClear) => stage switch
	{
		HouseStage.Frame => BuildFrame(origin, blueprint, ruinedHouses, allowCompactClear),
		HouseStage.Walls => BuildWalls(origin, blueprint, ruinedHouses),
		HouseStage.Furnishings => BuildFurnishings(origin, blueprint, ruinedHouses),
		_ => false,
	};

	private static bool BuildFrame(Point origin, HouseBlueprint blueprint, IReadOnlyList<RuinedHouse>? ruinedHouses,
		bool allowCompactClear = false)
	{
		if (!CanAdvanceBlueprintCompact(origin, HouseStage.Frame, blueprint, ruinedHouses, allowCompactClear))
		{
			return false;
		}

		VillageBiome biome = blueprint.Primary;
		bool underground = VillageBiomeCatalog.IsUndergroundLayer(biome);
		bool trimGrowth = !underground;
		ushort postTile = VillageBiomeCatalog.Get(biome).FrameTile;

		// Demolish only confirmed ruined village house components or village bridge platforms inside this footprint.
		if (ruinedHouses is { Count: > 0 })
		{
			DemolishRuinsInFootprint(origin, blueprint, ruinedHouses);
		}

		ClearVillageConnectorOverlap(origin, blueprint);

		if (allowCompactClear)
		{
			ClearCompactArea(origin, blueprint);
		}

		using (VillageOreHistory.BeginVillagePlacement())
		{
			foreach (int postColumn in PostColumns)
			{
				int x = origin.X + postColumn;
				int ground = FindSiteGroundY(x, origin, blueprint);
				if (ground < 0)
				{
					return false;
				}

				for (int y = ground - 1; y >= origin.Y + Height; y--)
				{
					if (!PlaceSolidBlock(x, y, postTile, trimGrowth))
					{
						return false;
					}
				}
			}

			for (int y = Height - 1; y >= 0; y--)
			{
				for (int x = 0; x < Width; x++)
				{
					if (IsFrame(x, y) && !PlaceSolidBlock(origin.X + x, origin.Y + y, GetPlannedFrameTile(x, y, blueprint), trimGrowth))
					{
						return false;
					}
				}
			}
		}

		return true;
	}

	private static bool IsReplaceableVillageConnectorTile(int x, int y, Tile tile) =>
		tile.HasUnactuatedTile
		&& (TileID.Sets.Platforms[tile.TileType] || tile.TileType == TileID.Torches)
		&& !VillageOreHistory.HasPlayerTile(x, y)
		&& !VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
		&& VillageOreHistory.IsConfirmedVillageTile(x, y);

	private static void ClearVillageConnectorOverlap(Point origin, HouseBlueprint blueprint)
	{
		for (int x = 0; x < Width; x++)
		{
			int worldX = origin.X + x;
			int groundY = x is 2 or Width - 3 ? FindSiteGroundY(worldX, origin, blueprint) : -1;
			int maxY = groundY > origin.Y + Height ? groundY - origin.Y : Height;
			for (int y = maxY - 1; y >= 0; y--)
			{
				int worldY = origin.Y + y;
				if (!WorldGen.InWorld(worldX, worldY, 4))
				{
					continue;
				}

				Tile tile = Main.tile[worldX, worldY];
				if (IsReplaceableVillageConnectorTile(worldX, worldY, tile))
				{
					WorldGen.KillTile(worldX, worldY, noItem: true);
				}
			}
		}
	}

	private static void ClearCompactArea(Point origin, HouseBlueprint blueprint)
	{
		bool underground = VillageBiomeCatalog.IsUndergroundLayer(blueprint.Primary);
		for (int x = -WorkAreaWidth; x < Width + RightDoorClearance; x++)
		{
			int worldX = origin.X + x;
			int firstY = x < 0 || x >= Width ? Height - 3 : 0;
			int groundY = x is 2 or Width - 3 ? FindSiteGroundY(worldX, origin, blueprint) : -1;
			int maxY = groundY > origin.Y + Height ? groundY - origin.Y : Height;
			for (int y = maxY - 1; y >= firstY; y--)
			{
				int worldY = origin.Y + y;
				if (!WorldGen.InWorld(worldX, worldY, 4))
				{
					continue;
				}

				Tile tile = Main.tile[worldX, worldY];
				if (!tile.HasTile || HasOtherObstruction(tile) || VillageOreHistory.HasPlayerTile(worldX, worldY))
				{
					continue;
				}

				if (!underground && IsTrimmableNaturalVegetation(worldX, worldY, tile))
				{
					WorldGen.KillTile(worldX, worldY, noItem: true);
				}
				else if (underground && !VillageOreHistory.HasPlayerWall(worldX, worldY)
					&& VillageFortification.IsCarvableNaturalTile(worldX, worldY, tile))
				{
					WorldGen.KillTile(worldX, worldY, noItem: true);
				}
			}
		}
	}

	private static void DemolishRuinsInFootprint(Point origin, HouseBlueprint blueprint, IReadOnlyList<RuinedHouse> ruinedHouses)
	{
		int maxDepth = blueprint.Primary == VillageBiome.Ocean ? OceanStiltDepth : FoundationDepth;
		int minX = origin.X - 1;
		int maxX = origin.X + Width;
		int minY = origin.Y;
		int maxY = origin.Y + Height + maxDepth - 1;
		bool prevDemolish = VillageSystem.DemolishingRuin;
		VillageSystem.DemolishingRuin = true;
		try
		{
			// Pass 1: remove all non-structural ruin attachments (herbs, pots, banners, furniture, closed/open doors) first
			// so Terraria's WorldGen.KillTile anchor checks never block removing structural lintels or floors in Pass 2.
			for (int y = minY; y <= maxY; y++)
			{
				for (int x = minX; x <= maxX; x++)
				{
					if (!WorldGen.InWorld(x, y, 4))
					{
						continue;
					}

					if ((x == origin.X - 1 || x == origin.X + Width) && !IsRemovableRuinOpenDoor(x, y, ruinedHouses))
					{
						continue;
					}

					if (IsRemovableRuinAttachment(x, y, ruinedHouses))
					{
						WorldGen.KillTile(x, y, noItem: true);
					}
				}
			}

			// Pass 2: remove confirmed ruin frame blocks, posts (strictly above new ground), and ruin walls.
			for (int x = origin.X; x <= maxX; x++)
			{
				int newGround = FindSiteGroundY(x, origin, blueprint);
				int stopY = newGround >= 0 ? Math.Min(maxY, newGround - 1) : maxY;
				for (int y = minY; y <= stopY; y++)
				{
					if (!WorldGen.InWorld(x, y, 4))
					{
						continue;
					}

					if (IsRemovableRuinStructure(x, y, ruinedHouses))
					{
						WorldGen.KillTile(x, y, noItem: true);
					}

					if (IsRemovableRuinWall(x, y, ruinedHouses))
					{
						Tile tile = Main.tile[x, y];
						tile.WallType = WallID.None;
						VillageOreHistory.ClearWallRecord(x, y);
						WorldGen.SquareWallFrame(x, y);
					}
				}
			}
		}
		finally
		{
			VillageSystem.DemolishingRuin = prevDemolish;
		}
	}

	private static bool PlaceSolidBlock(int x, int y, ushort blockType, bool trimGrowth)
	{
		Tile tile = Main.tile[x, y];
		if (trimGrowth && IsWildGrowth(x, y, tile))
		{
			WorldGen.KillTile(x, y, noItem: true);
		}

		if (!tile.HasTile)
		{
			Rectangle tileRect = new(x * 16, y * 16, 16, 16);
			foreach (NPC npc in Main.ActiveNPCs)
			{
				if (npc.Hitbox.Intersects(tileRect))
				{
					Vector2 lifted = new(npc.position.X, y * 16f - npc.height);
					if (ResidentPhysics.HasClearance(lifted, npc.width, npc.height))
					{
						npc.position = lifted;
						npc.velocity.Y = 0f;
						npc.netUpdate = true;
					}
				}
			}

			WorldGen.PlaceTile(x, y, blockType, mute: true, forced: true);
		}

		if (IsSolidFrameBlock(tile, blockType))
		{
			if (VillageOreHistory.PlacingVillageContent && !VillageOreHistory.HasPlayerTile(x, y))
			{
				VillageOreHistory.RecordVillageTile(x, y);
			}

			return true;
		}

		return false;
	}

	private static bool BuildWalls(Point origin, HouseBlueprint blueprint, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (!CanAdvanceBlueprint(origin, HouseStage.Walls, blueprint, ruinedHouses))
		{
			return false;
		}

		using (VillageOreHistory.BeginVillagePlacement())
		{
			for (int y = 1; y < Height - 1; y++)
			{
				for (int x = 1; x < Width - 1; x++)
				{
					int worldX = origin.X + x;
					int worldY = origin.Y + y;
					ushort targetWall = GetPlannedWall(x, y, blueprint);
					if (Main.tile[worldX, worldY].WallType == WallID.None)
					{
						WorldGen.PlaceWall(worldX, worldY, targetWall, mute: true);
					}
					else if (!VillageOreHistory.HasPlayerWall(worldX, worldY)
						&& VillageBiomeCatalog.IsConstructionBackgroundForBlueprint(Main.tile[worldX, worldY], blueprint))
					{
						Tile tile = Main.tile[worldX, worldY];
						tile.WallType = targetWall;
						tile.WallColor = PaintID.None;
						tile.IsWallInvisible = false;
						tile.IsWallFullbright = false;
						VillageOreHistory.RecordVillageWall(worldX, worldY);
						WorldGen.SquareWallFrame(worldX, worldY);
					}

					if (Main.tile[worldX, worldY].WallType != targetWall)
					{
						return false;
					}

					if (!VillageOreHistory.HasPlayerWall(worldX, worldY))
					{
						VillageOreHistory.RecordVillageWall(worldX, worldY);
					}
				}
			}
		}

		return true;
	}

	private static bool BuildFurnishings(Point origin, HouseBlueprint blueprint, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (!CanAdvanceBlueprint(origin, HouseStage.Furnishings, blueprint, ruinedHouses))
		{
			return false;
		}

		bool leftDoorOpen = !GetOpenDoorBounds(origin, LeftDoorX).IsEmpty;
		bool rightDoorOpen = !GetOpenDoorBounds(origin, RightDoorX).IsEmpty;
		using (VillageOreHistory.BeginVillagePlacement())
		{
			foreach (Furnishing furnishing in Furniture)
			{
				if (furnishing.Type == TileID.ClosedDoor
					&& ((furnishing.Bounds.X == LeftDoorX && leftDoorOpen)
						|| (furnishing.Bounds.X == RightDoorX && rightDoorOpen)))
				{
					continue;
				}

				if (!PlaceFurniture(origin, furnishing))
				{
					return false;
				}
			}

			return TryPlaceBanner(origin, blueprint.Primary);
		}
	}

	internal static bool TryRepairHouse(Point origin, HouseBlueprint blueprint)
	{
		if (!WorldGen.InWorld(origin.X, origin.Y, 20) || !HasBanner(origin))
		{
			return false;
		}

		Rectangle plot = PlotBounds(origin);
		if (VillageBiomeCatalog.IsProtectedStructureNear(plot)
			|| !VillageSystem.CanPlaceInStructures(GenVars.structures, plot, padding: 2))
		{
			return false;
		}

		bool allowWaterBelow = blueprint.Primary == VillageBiome.Ocean;
		int maxPostDepth = allowWaterBelow ? OceanStiltDepth : FoundationDepth;
		Rectangle work = new(origin.X * 16, origin.Y * 16, Width * 16, (Height + maxPostDepth) * 16);
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && player.Hitbox.Intersects(work))
			{
				return false;
			}
		}

		bool repaired = false;
		ushort postTile = VillageBiomeCatalog.Get(blueprint.Primary).FrameTile;
		using (VillageOreHistory.BeginVillagePlacement())
		{
			foreach (int postColumn in PostColumns)
			{
				int x = origin.X + postColumn;
				int ground = FindSiteGroundY(x, origin, blueprint);
				if (ground < 0)
				{
					continue;
				}

				for (int y = ground - 1; y >= origin.Y + Height; y--)
				{
					Tile tile = Main.tile[x, y];
					bool postObstruction = allowWaterBelow ? HasNonWaterObstruction(tile) : HasOtherObstruction(tile);
					if (!tile.HasTile && !postObstruction && !VillageOreHistory.HasPlayerTile(x, y)
						&& PlaceSolidBlock(x, y, postTile, trimGrowth: false))
					{
						repaired = true;
					}
				}
			}

			for (int y = Height - 1; y >= 0; y--)
			{
				for (int x = 0; x < Width; x++)
				{
					if (!IsFrame(x, y))
					{
						continue;
					}

					int wx = origin.X + x;
					int wy = origin.Y + y;
					Tile tile = Main.tile[wx, wy];
					if (!tile.HasTile && !HasOtherObstruction(tile) && !VillageOreHistory.HasPlayerTile(wx, wy)
						&& PlaceSolidBlock(wx, wy, GetPlannedFrameTile(x, y, blueprint), trimGrowth: false))
					{
						repaired = true;
					}
				}
			}

			for (int y = 1; y < Height - 1; y++)
			{
				for (int x = 1; x < Width - 1; x++)
				{
					int wx = origin.X + x;
					int wy = origin.Y + y;
					Tile tile = Main.tile[wx, wy];
					if (tile.WallType == WallID.None && !HasOtherObstruction(tile) && !VillageOreHistory.HasPlayerWall(wx, wy))
					{
						ushort targetWall = GetPlannedWall(x, y, blueprint);
						WorldGen.PlaceWall(wx, wy, targetWall, mute: true);
						if (tile.WallType == targetWall)
						{
							VillageOreHistory.RecordVillageWall(wx, wy);
							WorldGen.SquareWallFrame(wx, wy);
							repaired = true;
						}
					}
				}
			}

			bool leftDoorOpen = !GetOpenDoorBounds(origin, LeftDoorX).IsEmpty;
			bool rightDoorOpen = !GetOpenDoorBounds(origin, RightDoorX).IsEmpty;
			bool hasLeftLight = HasInteriorLightInRange(origin, 1, 5);
			bool hasRightLight = HasInteriorLightInRange(origin, 6, Width - 2);
			foreach (Furnishing furniture in Furniture)
			{
				if (furniture.Type == TileID.ClosedDoor
					&& ((furniture.Bounds.X == LeftDoorX && leftDoorOpen)
						|| (furniture.Bounds.X == RightDoorX && rightDoorOpen)))
				{
					continue;
				}

				if (furniture.Type == TileID.Torches)
				{
					if (furniture.Bounds.X < 6 && hasLeftLight)
					{
						continue;
					}

					if (furniture.Bounds.X >= 6 && hasRightLight)
					{
						continue;
					}

					Furnishing lightSpot = furniture.Bounds.X >= 6 && Chest.FindChest(origin.X + 9, origin.Y + Height - 3) >= 0
						? new Furnishing(TileID.Torches, new Rectangle(10, Height - 4, 1, 1))
						: furniture;
					Rectangle lightArea = lightSpot.Bounds;
					lightArea.Offset(origin.X, origin.Y);
					if (IsAreaClearForRepair(lightArea) && PlaceFurniture(origin, lightSpot))
					{
						repaired = true;
					}

					continue;
				}

				Rectangle area = furniture.Bounds;
				area.Offset(origin.X, origin.Y);
				if (IsAreaClearForRepair(area) && PlaceFurniture(origin, furniture))
				{
					repaired = true;
				}
			}
		}

		return repaired;
	}

	private static bool HasInteriorLightInRange(Point origin, int minRelX, int maxRelX)
	{
		for (int x = origin.X + minRelX; x <= origin.X + maxRelX; x++)
		{
			for (int y = origin.Y + 1; y < origin.Y + Height - 1; y++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasUnactuatedTile && (TileID.Sets.Torch[tile.TileType]
					|| tile.TileType is TileID.Torches or TileID.HangingLanterns or TileID.Chandeliers or TileID.Campfire))
				{
					return true;
				}
			}
		}

		return false;
	}

	private static bool IsAreaClearForRepair(Rectangle area)
	{
		for (int y = area.Top; y < area.Bottom; y++)
		{
			for (int x = area.Left; x < area.Right; x++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasTile || HasOtherObstruction(tile) || VillageOreHistory.HasPlayerTile(x, y))
				{
					return false;
				}
			}
		}

		return true;
	}

	internal static ushort GetPlannedFrameTile(int x, int y, HouseBlueprint blueprint)
	{
		VillageBiomeSpec primary = VillageBiomeCatalog.Get(blueprint.Primary);
		if (!blueprint.IsMixed)
		{
			return primary.FrameTile;
		}

		// Mixed style (e.g. Desert flat sandstone roof + Crimson red-brick doorway arch & side columns).
		VillageBiomeSpec accent = VillageBiomeCatalog.Get(blueprint.Accent);
		if (y == 0 || y == Height - 1)
		{
			return primary.FrameTile;
		}

		return accent.TrimTile;
	}

	internal static ushort GetPlannedWall(int x, int y, HouseBlueprint blueprint)
	{
		VillageBiomeSpec primary = VillageBiomeCatalog.Get(blueprint.Primary);
		if (!blueprint.IsMixed)
		{
			return primary.WallTile;
		}

		VillageBiomeSpec accent = VillageBiomeCatalog.Get(blueprint.Accent);
		bool borderAccent = x == 1 || x == Width - 2 || y == 1;
		return borderAccent ? accent.WallTile : primary.WallTile;
	}

	internal static bool HasBanner(Point origin)
	{
		int bannerType = ModContent.TileType<VillageBanner>();
		int x = origin.X + BannerOffset.X;
		int topY = origin.Y + BannerOffset.Y;
		for (int dy = 0; dy < BannerHeight; dy++)
		{
			int y = topY + dy;
			if (!WorldGen.InWorld(x, y, 1))
			{
				return false;
			}

			Tile tile = Main.tile[x, y];
			if (!tile.HasUnactuatedTile || tile.TileType != bannerType)
			{
				return false;
			}
		}

		return true;
	}

	internal static bool TryPlaceBanner(Point origin, bool underground) =>
		TryPlaceBanner(origin, underground ? VillageBiome.Cave : VillageBiome.Forest);

	internal static bool TryPlaceBanner(Point origin, VillageBiome biome)
	{
		if (HasBanner(origin))
		{
			return true;
		}

		int x = origin.X + BannerOffset.X;
		int topY = origin.Y + BannerOffset.Y;
		if (!WorldGen.InWorld(x, topY - 1, 2) || !WorldGen.SolidTile(x, topY - 1))
		{
			return false;
		}

		for (int dy = 0; dy < BannerHeight; dy++)
		{
			Tile tile = Main.tile[x, topY + dy];
			if (tile.HasTile || HasOtherObstruction(tile))
			{
				return false;
			}
		}

		int style = VillageBanner.StyleForBiome(biome);
		using (VillageOreHistory.BeginVillagePlacement())
		{
			WorldGen.PlaceObject(x, topY, ModContent.TileType<VillageBanner>(), mute: true, style: style);
		}

		if (HasBanner(origin))
		{
			for (int dy = 0; dy < BannerHeight; dy++)
			{
				VillageOreHistory.RecordVillageTile(x, topY + dy);
			}

			return true;
		}

		return false;
	}

	private static Rectangle GetOpenDoorBounds(Point origin, int doorLocalX)
	{
		const int frameStep = 18;
		const int openDoorHeight = 3;
		int doorWorldX = origin.X + doorLocalX;
		int top = origin.Y + DoorTop;
		Tile hinge = Main.tile[doorWorldX, top];
		if (!hinge.HasUnactuatedTile || hinge.TileType != TileID.OpenDoor
			|| hinge.TileFrameX < 0 || hinge.TileFrameY < 0 || hinge.TileFrameY % (openDoorHeight * frameStep) != 0)
		{
			return Rectangle.Empty;
		}

		int hingeFrameX = hinge.TileFrameX % (4 * frameStep);
		if (hingeFrameX != 0 && hingeFrameX != 3 * frameStep)
		{
			return Rectangle.Empty;
		}

		int left = hingeFrameX == 0 ? doorWorldX : doorWorldX - 1;
		int leftFrameX = hinge.TileFrameX - (doorWorldX - left) * frameStep;
		for (int x = 0; x < 2; x++)
		{
			for (int y = 0; y < openDoorHeight; y++)
			{
				Tile part = Main.tile[left + x, top + y];
				if (!part.HasUnactuatedTile || part.TileType != TileID.OpenDoor
					|| part.TileFrameX != leftFrameX + x * frameStep || part.TileFrameY != hinge.TileFrameY + y * frameStep)
				{
					return Rectangle.Empty;
				}
			}
		}

		return new Rectangle(left, top, 2, openDoorHeight);
	}

	internal static Vector2? FindIndoorHomePosition(Point origin, int width, int height)
	{
		int floorY = origin.Y + Height - 1;
		int defaultX = origin.X + Home.X;
		if (WorldGen.InWorld(defaultX, floorY, 5)
			&& WorldGen.SolidTile(defaultX, floorY)
			&& Main.tile[defaultX, floorY - 1].LiquidAmount == 0
			&& Main.tile[defaultX, floorY - 2].LiquidAmount == 0)
		{
			Vector2 defaultBottom = new(defaultX * 16 + 8, floorY * 16);
			Vector2 defaultTopLeft = new(defaultBottom.X - width / 2f, defaultBottom.Y - height);
			if (ResidentPhysics.HasClearance(defaultTopLeft, width, height))
			{
				return defaultBottom;
			}
		}

		ReadOnlySpan<int> fallbackColumns = [4, 7, 9, 2, 5, 6, 8, 10, 11, 1];
		foreach (int relX in fallbackColumns)
		{
			if (ResidentPhysics.TryStandOn(origin.X + relX, floorY, width, height, allowPlatforms: false, out Vector2 bottom))
			{
				return bottom;
			}
		}

		return null;
	}

	private static Point? FindRoomCheckStart(Point origin)
	{
		Point preferred = new(origin.X + Home.X, origin.Y + Home.Y - 2);
		if (WorldGen.InWorld(preferred.X, preferred.Y, 5) && !WorldGen.SolidOrSlopedTile(preferred.X, preferred.Y))
		{
			return preferred;
		}

		if (FindIndoorHomePosition(origin, 18, 38) is Vector2 indoor)
		{
			Point standing = new((int)(indoor.X / 16f), (int)(indoor.Y / 16f) - 2);
			if (WorldGen.InWorld(standing.X, standing.Y, 5) && !WorldGen.SolidOrSlopedTile(standing.X, standing.Y))
			{
				return standing;
			}
		}

		for (int y = origin.Y + Height - 2; y >= origin.Y + 1; y--)
		{
			for (int x = origin.X + 1; x <= origin.X + Width - 2; x++)
			{
				if (WorldGen.InWorld(x, y, 5) && !WorldGen.SolidOrSlopedTile(x, y))
				{
					return new Point(x, y);
				}
			}
		}

		return null;
	}

	internal static bool IsHabitable(Point origin, bool requireBanner = true)
	{
		bool previousTrapdoorSolid = Main.tileSolid[TileID.TrapdoorClosed];
		bool previousChecking = VillageSystem.CheckingVillageHouse;
		Main.tileSolid[TileID.TrapdoorClosed] = true;
		VillageSystem.CheckingVillageHouse = true;
		try
		{
			if (FindRoomCheckStart(origin) is not Point roomStart
				|| !WorldGen.StartRoomCheck(roomStart.X, roomStart.Y)
				|| (requireBanner && !VillageSystem.HasVillageBannerInCheckedRoom())
				|| WorldGen.houseTile[TileID.StinkbugHousingBlocker]
				|| WorldGen.houseTile[TileID.StinkbugHousingBlockerEcho]
				|| !WorldGen.RoomNeeds(NPCID.Guide))
			{
				return false;
			}

			WorldGen.ScoreRoom(npcTypeAskingToScoreRoom: NPCID.Guide);
			return WorldGen.hiScore > 0;
		}
		finally
		{
			Main.tileSolid[TileID.TrapdoorClosed] = previousTrapdoorSolid;
			VillageSystem.CheckingVillageHouse = previousChecking;
		}
	}

	private static bool PlaceFurniture(Point origin, Furnishing furniture)
	{
		Rectangle bounds = furniture.Bounds;
		bounds.Offset(origin.X, origin.Y);

		int placed = 0;
		for (int y = bounds.Top; y < bounds.Bottom; y++)
		{
			for (int x = bounds.Left; x < bounds.Right; x++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasUnactuatedTile && tile.TileType == furniture.Type)
				{
					placed++;
				}
			}
		}

		if (placed != 0)
		{
			return placed == bounds.Width * bounds.Height;
		}

		TileObjectData? data = TileObjectData.GetTileData(furniture.Type, 0);
		bool ok;
		if (data is null)
		{
			WorldGen.PlaceTile(bounds.X, bounds.Y, furniture.Type, mute: true);
			Tile tile = Main.tile[bounds.X, bounds.Y];
			ok = tile.HasTile && tile.TileType == furniture.Type;
		}
		else
		{
			ok = WorldGen.PlaceObject(bounds.X + data.Origin.X, bounds.Y + data.Origin.Y, furniture.Type, mute: true);
			if (!ok && furniture.Type == TileID.Torches)
			{
				WorldGen.PlaceTile(bounds.X, bounds.Y, TileID.Torches, mute: true);
				Tile tile = Main.tile[bounds.X, bounds.Y];
				ok = tile.HasTile && tile.TileType == TileID.Torches;
			}
		}

		if (ok)
		{
			for (int y = bounds.Top; y < bounds.Bottom; y++)
			{
				for (int x = bounds.Left; x < bounds.Right; x++)
				{
					Tile tile = Main.tile[x, y];
					if (tile.HasUnactuatedTile && tile.TileType == furniture.Type)
					{
						VillageOreHistory.RecordVillageTile(x, y);
					}
				}
			}
		}

		return ok;
	}

	internal static bool IsRemovableRuinTile(int worldX, int worldY, IReadOnlyList<RuinedHouse>? ruinedHouses) =>
		IsRemovableRuinAttachment(worldX, worldY, ruinedHouses) || IsRemovableRuinStructure(worldX, worldY, ruinedHouses);

	private static bool CanInspectRuinTile(int worldX, int worldY, IReadOnlyList<RuinedHouse>? ruinedHouses, out Tile tile)
	{
		tile = default;
		if (ruinedHouses is null || ruinedHouses.Count == 0 || !WorldGen.InWorld(worldX, worldY, 2))
		{
			return false;
		}

		tile = Main.tile[worldX, worldY];
		return tile.HasTile && !IsProtectedChestTile(worldX, worldY) && !VillageBiomeCatalog.IsProtectedStructureTile(worldX, worldY, tile)
			&& !HasOtherObstruction(tile) && tile.TileColor == PaintID.None && !tile.IsTileInvisible && !tile.IsTileFullbright;
	}

	private static bool IsRemovableRuinAttachment(int worldX, int worldY, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (!CanInspectRuinTile(worldX, worldY, ruinedHouses, out Tile tile))
		{
			return false;
		}

		int bannerType = ModContent.TileType<VillageBanner>();
		bool confirmedVillageTile = VillageOreHistory.IsConfirmedVillageTile(worldX, worldY);
		for (int i = 0; i < ruinedHouses!.Count; i++)
		{
			RuinedHouse ruin = ruinedHouses[i];
			if ((GetOpenDoorBounds(ruin.Origin, LeftDoorX).Contains(worldX, worldY)
					&& !VillageOreHistory.HasPlayerTile(worldX, worldY)
					&& VillageOreHistory.IsConfirmedVillageTile(ruin.Origin.X + LeftDoorX, worldY))
				|| (GetOpenDoorBounds(ruin.Origin, RightDoorX).Contains(worldX, worldY)
					&& !VillageOreHistory.HasPlayerTile(worldX, worldY)
					&& VillageOreHistory.IsConfirmedVillageTile(ruin.Origin.X + RightDoorX, worldY)))
			{
				return true;
			}

			if (!confirmedVillageTile)
			{
				continue;
			}

			int relX = worldX - ruin.Origin.X;
			int relY = worldY - ruin.Origin.Y;
			if (relX < 0 || relX >= Width || relY < 0 || relY >= Height)
			{
				continue;
			}

			if ((relX == LeftDoorX || relX == RightDoorX) && relY >= DoorTop && relY < DoorTop + 3
				&& tile.HasUnactuatedTile && tile.TileType == TileID.ClosedDoor)
			{
				return true;
			}

			foreach (Furnishing f in Furniture)
			{
				if (f.Type != TileID.ClosedDoor && f.Bounds.Contains(relX, relY)
					&& tile.HasUnactuatedTile && tile.TileType == f.Type)
				{
					return true;
				}
			}

			if (relX == BannerOffset.X && relY >= BannerOffset.Y && relY < BannerOffset.Y + BannerHeight
				&& tile.HasUnactuatedTile && tile.TileType == bannerType)
			{
				return true;
			}

			if ((relX == 10 && relY == Height - 4 || relX == 3 && relY == Height - 4)
				&& tile.HasUnactuatedTile && tile.TileType == TileID.Torches)
			{
				return true;
			}

			if ((relX == 4 || relX == Width - 2) && relY == Home.Y - 1 && tile.HasUnactuatedTile && tile.TileType == TileID.ClayPot)
			{
				return true;
			}

			if ((relX == 4 || relX == Width - 2) && relY == Home.Y - 2 && tile.HasUnactuatedTile
				&& tile.TileType is TileID.ImmatureHerbs or TileID.MatureHerbs or TileID.BloomingHerbs
				&& !VillageOreHistory.PlayerCrops.Contains(new Point(worldX, worldY)))
			{
				return true;
			}
		}

		return false;
	}

	private static bool IsRemovableRuinStructure(int worldX, int worldY, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (!CanInspectRuinTile(worldX, worldY, ruinedHouses, out Tile tile)
			|| !VillageOreHistory.IsConfirmedVillageTile(worldX, worldY))
		{
			return false;
		}

		for (int i = 0; i < ruinedHouses!.Count; i++)
		{
			RuinedHouse ruin = ruinedHouses[i];
			int relX = worldX - ruin.Origin.X;
			int relY = worldY - ruin.Origin.Y;
			if (relX >= 0 && relX < Width && relY >= 0 && relY < Height
				&& IsFrame(relX, relY) && IsSolidFrameBlock(tile, GetPlannedFrameTile(relX, relY, ruin.Blueprint)))
			{
				return true;
			}

			int maxPostDepth = ruin.Blueprint.Primary == VillageBiome.Ocean ? OceanStiltDepth : FoundationDepth;
			if ((relX == PostColumns[0] || relX == PostColumns[1]) && relY >= Height && relY < Height + maxPostDepth
				&& IsSolidFrameBlock(tile, VillageBiomeCatalog.Get(ruin.Blueprint.Primary).FrameTile))
			{
				return true;
			}
		}

		return false;
	}

	private static bool IsRemovableRuinOpenDoor(int worldX, int worldY, IReadOnlyList<RuinedHouse> ruinedHouses)
	{
		if (VillageOreHistory.HasPlayerTile(worldX, worldY))
		{
			return false;
		}

		for (int i = 0; i < ruinedHouses.Count; i++)
		{
			RuinedHouse ruin = ruinedHouses[i];
			if ((GetOpenDoorBounds(ruin.Origin, LeftDoorX).Contains(worldX, worldY)
					&& VillageOreHistory.IsConfirmedVillageTile(ruin.Origin.X + LeftDoorX, worldY))
				|| (GetOpenDoorBounds(ruin.Origin, RightDoorX).Contains(worldX, worldY)
					&& VillageOreHistory.IsConfirmedVillageTile(ruin.Origin.X + RightDoorX, worldY)))
			{
				return true;
			}
		}

		return false;
	}

	internal static bool IsRemovableRuinWall(int worldX, int worldY, IReadOnlyList<RuinedHouse>? ruinedHouses)
	{
		if (ruinedHouses is null || ruinedHouses.Count == 0 || !WorldGen.InWorld(worldX, worldY, 2)
			|| !VillageOreHistory.IsConfirmedVillageWall(worldX, worldY))
		{
			return false;
		}

		Tile tile = Main.tile[worldX, worldY];
		if (tile.WallType == WallID.None || tile.WallColor != PaintID.None || tile.IsWallInvisible || tile.IsWallFullbright)
		{
			return false;
		}

		for (int i = 0; i < ruinedHouses.Count; i++)
		{
			RuinedHouse ruin = ruinedHouses[i];
			int relX = worldX - ruin.Origin.X;
			int relY = worldY - ruin.Origin.Y;
			if (IsInterior(relX, relY) && tile.WallType == GetPlannedWall(relX, relY, ruin.Blueprint))
			{
				return true;
			}
		}

		return false;
	}

	internal static void PruneOrSeedHouseholdOwnership(Point origin, HouseBlueprint blueprint, bool seedMissing)
	{
		int maxPostDepth = blueprint.Primary == VillageBiome.Ocean ? OceanStiltDepth : FoundationDepth;
		ushort postTile = VillageBiomeCatalog.Get(blueprint.Primary).FrameTile;
		int bannerType = ModContent.TileType<VillageBanner>();
		for (int y = 0; y < Height + maxPostDepth; y++)
		{
			for (int x = 0; x < Width; x++)
			{
				int worldX = origin.X + x;
				int worldY = origin.Y + y;
				if (!WorldGen.InWorld(worldX, worldY, 2))
				{
					continue;
				}

				Tile tile = Main.tile[worldX, worldY];
				Point pt = new(worldX, worldY);
				if (IsInterior(x, y))
				{
					ushort plannedWall = GetPlannedWall(x, y, blueprint);
					bool matchesWall = tile.WallType == plannedWall && tile.WallColor == PaintID.None
						&& !tile.IsWallInvisible && !tile.IsWallFullbright;
					if (seedMissing)
					{
						if (matchesWall && !VillageOreHistory.HasPlayerWall(worldX, worldY))
						{
							VillageOreHistory.RecordVillageWall(worldX, worldY);
						}
					}
					else if (!matchesWall)
					{
						VillageOreHistory.VillageWalls.Remove(pt);
					}
				}

				bool matchesTile = false;
				if (tile.HasTile && tile.TileColor == PaintID.None && !tile.IsTileInvisible && !tile.IsTileFullbright)
				{
					if (y < Height && IsFrame(x, y) && IsSolidFrameBlock(tile, GetPlannedFrameTile(x, y, blueprint)))
					{
						matchesTile = true;
					}
					else if (y >= Height && (x == PostColumns[0] || x == PostColumns[1]) && IsSolidFrameBlock(tile, postTile))
					{
						matchesTile = true;
					}
					else if (y < Height)
					{
						if ((x == LeftDoorX || x == RightDoorX) && y >= DoorTop && y < DoorTop + 3
							&& tile.TileType is TileID.ClosedDoor or TileID.OpenDoor)
						{
							matchesTile = true;
						}
						else if (x == BannerOffset.X && y >= BannerOffset.Y && y < BannerOffset.Y + BannerHeight && tile.TileType == bannerType)
						{
							matchesTile = true;
						}
						else if ((x == 10 || x == 3) && y == Height - 4 && tile.TileType == TileID.Torches)
						{
							matchesTile = true;
						}
						else if ((x == 4 || x == Width - 2) && y == Home.Y - 1 && tile.TileType == TileID.ClayPot)
						{
							matchesTile = true;
						}
						else if ((x == 4 || x == Width - 2) && y == Home.Y - 2
							&& tile.TileType is TileID.ImmatureHerbs or TileID.MatureHerbs or TileID.BloomingHerbs)
						{
							matchesTile = true;
						}
						else
						{
							foreach (Furnishing f in Furniture)
							{
								if (f.Type != TileID.ClosedDoor && f.Bounds.Contains(x, y) && tile.TileType == f.Type)
								{
									matchesTile = true;
									break;
								}
							}
						}
					}
				}

				if (seedMissing)
				{
					if (matchesTile && !VillageOreHistory.IsPlayerModifiedTileOrWall(worldX, worldY))
					{
						VillageOreHistory.RecordVillageTile(worldX, worldY);
					}
				}
				else if (!matchesTile)
				{
					VillageOreHistory.VillageTiles.Remove(pt);
				}
			}
		}
	}

	private static bool IsProtectedChestTile(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && (TileID.Sets.BasicChest[tile.TileType] || Chest.FindChestByGuessing(x, y) >= 0);
	}

	private static bool IsFrame(int x, int y) =>
		y == 0 || y == Height - 1 || ((x == LeftDoorX || x == RightDoorX) && y < DoorTop);

	private static bool IsInterior(int x, int y) => x > 0 && x < Width - 1 && y > 0 && y < Height - 1;

	private static int GetFurnitureTile(int x, int y, HouseStage stage)
	{
		if (stage == HouseStage.Furnishings)
		{
			if (x == BannerOffset.X && y >= BannerOffset.Y && y < BannerOffset.Y + BannerHeight)
			{
				return ModContent.TileType<VillageBanner>();
			}

			foreach (Furnishing furniture in Furniture)
			{
				if (furniture.Bounds.Contains(x, y))
				{
					return furniture.Type;
				}
			}
		}

		return -1;
	}

	private readonly record struct Furnishing(ushort Type, Rectangle Bounds);
}
