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

internal static class ForestHouse
{
	internal const int Width = 13;
	internal const int Height = 8;
	internal const int WorkAreaWidth = 3;
	internal const int FoundationDepth = 7;
	internal const int BannerHeight = 3;
	internal static readonly Point Home = new(3, Height - 1);
	internal static readonly Point BannerOffset = new(6, 1);

	private const int MaximumRelief = 5;
	private const int DoorTop = Height - 4;
	private static readonly int[] PostColumns = [2, Width - 3];
	private static readonly Furnishing[] Furniture =
	[
		new(TileID.WorkBenches, new Rectangle(5, Height - 2, 2, 1)),
		new(TileID.Chairs, new Rectangle(8, Height - 3, 1, 2)),
		new(TileID.Torches, new Rectangle(10, Height - 2, 1, 1)),
		new(TileID.ClosedDoor, new Rectangle(0, DoorTop, 1, 3)),
	];

	internal static Point? FindSite(StructureMap? structures)
	{
		const int minimumDistance = 110;
		const int maximumDistance = 720;
		int surface = (int)Main.worldSurface;

		for (int distance = minimumDistance; distance <= maximumDistance; distance++)
		{
			Point? site = FindSiteInColumn(Main.spawnTileX + distance, surface, structures)
				?? FindSiteInColumn(Main.spawnTileX - distance, surface, structures);
			if (site.HasValue)
			{
				return site;
			}
		}

		return null;
	}

	private static Point? FindSiteInColumn(int center, int surface, StructureMap? structures)
	{
		return FindSurfaceSite(center, surface, null, structures);
	}

	internal static Rectangle PlotBounds(Point origin) =>
		new(origin.X - WorkAreaWidth, origin.Y, Width + WorkAreaWidth, Height + FoundationDepth);

	internal static Point? FindNewSite(Point around, bool underground, Func<Point, bool> canReserve, StructureMap? structures = null) =>
		FindNewSite([around], underground, canReserve, structures);

	internal static Point? FindNewSite(IReadOnlyList<Point> anchors, bool underground, Func<Point, bool> canReserve, StructureMap? structures = null)
	{
		if (anchors.Count == 0)
		{
			return null;
		}

		int surface = (int)Main.worldSurface;
		if (!underground)
		{
			ReadOnlySpan<int> surfaceBands = [180, 460, 820];
			var visitedColumns = new HashSet<int>();
			foreach (int maxDistance in surfaceBands)
			{
				for (int distance = 0; distance <= maxDistance; distance++)
				{
					foreach (Point anchor in anchors)
					{
						int rightColumn = anchor.X + distance;
						if (visitedColumns.Add(rightColumn)
							&& FindSurfaceSite(rightColumn, surface, canReserve, structures) is Point rightSite)
						{
							return rightSite;
						}

						if (distance > 0)
						{
							int leftColumn = anchor.X - distance;
							if (visitedColumns.Add(leftColumn)
								&& FindSurfaceSite(leftColumn, surface, canReserve, structures) is Point leftSite)
							{
								return leftSite;
							}
						}
					}
				}
			}

			return null;
		}

		ReadOnlySpan<(int HorizontalRadius, int VerticalRadius)> bands =
		[
			(240, 48),
			(480, 140),
			(900, 420),
		];
		foreach ((int horizontalRadius, int verticalRadius) in bands)
		{
			var visited = new HashSet<(int Column, int BandAnchorY)>();
			for (int distance = 0; distance <= horizontalRadius; distance++)
			{
				foreach (Point anchor in anchors)
				{
					int firstGround = Math.Max(surface + Height + 8, anchor.Y - verticalRadius);
					int lastGround = Math.Min(Main.maxTilesY - 220, anchor.Y + verticalRadius);
					int anchorBucket = anchor.Y / 8;

					int rightColumn = anchor.X + distance;
					if (visited.Add((rightColumn, anchorBucket))
						&& FindCaveSite(rightColumn, firstGround, lastGround, canReserve, structures, anchor.Y) is Point rightSite)
					{
						return rightSite;
					}

					if (distance > 0)
					{
						int leftColumn = anchor.X - distance;
						if (visited.Add((leftColumn, anchorBucket))
							&& FindCaveSite(leftColumn, firstGround, lastGround, canReserve, structures, anchor.Y) is Point leftSite)
						{
							return leftSite;
						}
					}
				}
			}
		}

		return null;
	}

	internal static Point? FindUndergroundSite(Func<Point, bool> canReserve, StructureMap? structures = null)
	{
		const int searchRadius = 720;
		int center = Main.maxTilesX / 2;
		int firstGround = (int)Main.worldSurface + Height + 16;
		int lastGround = Main.maxTilesY - 220;
		Point? site = FindCaveSite(center, firstGround, lastGround, canReserve, structures);
		for (int distance = 1; !site.HasValue && distance <= searchRadius; distance++)
		{
			site = FindCaveSite(center + distance, firstGround, lastGround, canReserve, structures)
				?? FindCaveSite(center - distance, firstGround, lastGround, canReserve, structures);
		}

		return site;
	}

	private static bool CanSearchColumn(int center)
	{
		int left = center - Width / 2;
		return left >= 36 && left + Width < Main.maxTilesX - 36;
	}

	private static Point? FindSurfaceSite(int center, int surface, Func<Point, bool>? canReserve, StructureMap? structures)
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

		int ground = FindSurface(center, firstY, surface);
		return ground < 0 ? null : FindSiteAboveGround(center, ground, false, canReserve, structures);
	}

	private static Point? FindCaveSite(int center, int firstGround, int lastGround, Func<Point, bool> canReserve,
		StructureMap? structures, int? preferredY = null)
	{
		if (!CanSearchColumn(center) || firstGround > lastGround)
		{
			return null;
		}

		Point? bestSite = null;
		int bestVerticalDistance = int.MaxValue;
		int openHeight = 0;
		for (int y = firstGround - Height - MaximumRelief; y <= lastGround; y++)
		{
			Tile tile = Main.tile[center, y];
			if (!tile.HasTile && IsSiteBackground(tile, underground: true) && !HasOtherObstruction(tile))
			{
				openHeight++;
				continue;
			}

			if (y >= firstGround && openHeight >= Height && IsSiteGround(tile, underground: true)
				&& FindSiteAboveGround(center, y, true, canReserve, structures) is Point site)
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

	private static Point? FindSiteAboveGround(int center, int ground, bool underground, Func<Point, bool>? canReserve, StructureMap? structures)
	{
		int left = center - Width / 2;
		int highest = ground;
		int lowest = ground;
		for (int x = left - WorkAreaWidth; x < left + Width; x++)
		{
			int groundY = FindSurface(x, ground - MaximumRelief, ground + MaximumRelief);
			if (groundY < 0 || !IsSiteGround(Main.tile[x, groundY], underground))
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

		// Raise the floor one tile further when surface plants occupy the first row above the ground.
		for (int clearance = 1; clearance <= 2; clearance++)
		{
			Point origin = new(left, highest - (Height - 1) - clearance);
			if (WorldGen.InWorld(origin.X, origin.Y, 20)
				&& (canReserve is null || canReserve(origin))
				&& CanReserve(origin, underground, trimGrowth: true)
				&& (structures is null || structures.CanPlace(PlotBounds(origin), padding: 2)))
			{
				return origin;
			}
		}

		return null;
	}

	private static int FindSurface(int x, int firstY, int lastY)
	{
		for (int y = firstY; y <= lastY; y++)
		{
			Tile tile = Main.tile[x, y];
			if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
			{
				return y;
			}
		}

		return -1;
	}

	internal static int FindGroundY(int x, Point origin) => FindSiteGroundY(x, origin, underground: false);

	internal static int FindSiteGroundY(int x, Point origin, bool underground)
	{
		int firstY = origin.Y + Height;
		for (int y = firstY; y < firstY + FoundationDepth; y++)
		{
			if (IsSiteGround(Main.tile[x, y], underground))
			{
				return y;
			}
		}

		return -1;
	}

	private static bool IsSiteGround(Tile tile, bool underground) =>
		tile.HasUnactuatedTile && (tile.TileType is TileID.Grass or TileID.Dirt || underground && tile.TileType == TileID.Stone);

	private static bool IsSiteBackground(Tile tile, bool underground) =>
		tile.WallType == WallID.None
		|| underground && tile.WallColor == PaintID.None && !tile.IsWallInvisible && !tile.IsWallFullbright
			&& tile.WallType is WallID.DirtUnsafe or WallID.DirtUnsafe1 or WallID.DirtUnsafe2 or WallID.DirtUnsafe3 or WallID.DirtUnsafe4
				or WallID.CaveUnsafe or WallID.Cave2Unsafe or WallID.Cave3Unsafe or WallID.Cave4Unsafe
				or WallID.Cave5Unsafe or WallID.Cave6Unsafe or WallID.Cave7Unsafe or WallID.Cave8Unsafe or WallID.GrassUnsafe
				or WallID.RocksUnsafe1 or WallID.RocksUnsafe2 or WallID.RocksUnsafe3 or WallID.RocksUnsafe4;

	private static bool CanReserve(Point origin, bool underground, bool trimGrowth)
	{
		if (!HasFoundation(origin, underground, requireGrass: !underground)
			|| !CanUseFootings(origin, HouseStage.Frame, underground, existingPosts: false, trimGrowth))
		{
			return false;
		}

		for (int x = -WorkAreaWidth; x < Width; x++)
		{
			int firstRow = x < 0 ? Height - 3 : 0;
			for (int y = firstRow; y < Height; y++)
			{
				int worldX = origin.X + x;
				int worldY = origin.Y + y;
				Tile tile = Main.tile[worldX, worldY];
				bool canTrim = trimGrowth && x >= 0 && IsFrame(x, y) && IsWildGrowth(worldX, worldY, tile);
				if (!IsSiteBackground(tile, underground) || HasOtherObstruction(tile)
					|| (tile.HasTile && !canTrim))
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
					if (!IsSiteBackground(Main.tile[x, y], underground: true))
					{
						return false;
					}
				}
			}
		}

		return true;
	}

	private static bool HasFoundation(Point origin, bool underground, bool requireGrass = false)
	{
		int grassTiles = 0;
		for (int x = 0; x < Width; x++)
		{
			int worldX = origin.X + x;
			int ground = FindSiteGroundY(worldX, origin, underground);
			if (ground < 0)
			{
				return false;
			}

			if (Main.tile[worldX, ground].TileType == TileID.Grass)
			{
				grassTiles++;
			}
		}

		return !requireGrass || grassTiles >= Width / 2;
	}

	private static bool CanUseFootings(Point origin, HouseStage stage, bool underground, bool existingPosts, bool trimGrowth)
	{
		foreach (int postColumn in PostColumns)
		{
			int x = origin.X + postColumn;
			int ground = FindSiteGroundY(x, origin, underground);
			if (ground < 0)
			{
				return false;
			}

			for (int y = origin.Y + Height; y < ground; y++)
			{
				Tile tile = Main.tile[x, y];
				bool plannedPost = existingPosts && IsSolidWoodBlock(tile);
				bool canTrim = trimGrowth && stage == HouseStage.Frame && IsWildGrowth(x, y, tile);
				if (!IsSiteBackground(tile, underground) || HasOtherObstruction(tile)
					|| (tile.HasTile && !plannedPost && !canTrim)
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

	private static bool IsSolidWoodBlock(Tile tile) =>
		tile.HasUnactuatedTile && tile.TileType == TileID.WoodBlock && !tile.IsHalfBlock && tile.Slope == SlopeType.Solid;

	internal static bool IsWildGrowth(int x, int y, Tile tile)
	{
		if (!tile.HasUnactuatedTile || tile.TileColor != PaintID.None || tile.IsTileInvisible || tile.IsTileFullbright
			|| tile.TileType is not (TileID.Plants or TileID.Plants2))
		{
			return false;
		}

		Tile ground = Main.tile[x, y + 1];
		return ground.HasUnactuatedTile && ground.TileType == TileID.Grass;
	}

	internal static bool CanAdvance(Point origin, HouseStage stage) =>
		CanAdvanceInSite(origin, stage, underground: false);

	internal static bool CanAdvanceInSite(Point origin, HouseStage stage, bool underground)
	{
		if (!HasFoundation(origin, underground)
			|| !CanUseFootings(origin, stage, underground, existingPosts: true, trimGrowth: !underground))
		{
			return false;
		}

		Rectangle work = new(origin.X * 16, origin.Y * 16, Width * 16, (Height + FoundationDepth) * 16);
		foreach (Player player in Main.ActivePlayers)
		{
			if (!player.dead && player.Hitbox.Intersects(work))
			{
				return false;
			}
		}

		Rectangle openDoor = stage == HouseStage.Furnishings ? GetOpenDoorBounds(origin) : Rectangle.Empty;
		for (int y = 0; y < Height; y++)
		{
			for (int x = 0; x < Width; x++)
			{
				Tile tile = Main.tile[origin.X + x, origin.Y + y];
				if (HasOtherObstruction(tile))
				{
					return false;
				}

				bool frame = IsFrame(x, y);
				int plannedTile = frame ? TileID.WoodBlock : GetFurnitureTile(x, y, stage);
				if (openDoor.Contains(origin.X + x, origin.Y + y))
				{
					plannedTile = TileID.OpenDoor;
				}

				ushort plannedWall = IsInterior(x, y) ? WallID.Wood : WallID.None;
				bool trimGrowth = !underground && stage == HouseStage.Frame && frame && IsWildGrowth(origin.X + x, origin.Y + y, tile);
				bool validPlannedTile = frame
					? IsSolidWoodBlock(tile)
					: tile.HasUnactuatedTile && tile.TileType == plannedTile;
				bool wallAllowed = stage == HouseStage.Furnishings && plannedWall == WallID.Wood
					? tile.WallType == plannedWall
					: IsSiteBackground(tile, underground) || stage >= HouseStage.Walls && tile.WallType == plannedWall;
				if ((tile.HasTile && !validPlannedTile && !trimGrowth)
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
		BuildSiteStage(origin, stage, underground: false);

	internal static bool BuildSiteStage(Point origin, HouseStage stage, bool underground) => stage switch
	{
		HouseStage.Frame => BuildFrame(origin, underground),
		HouseStage.Walls => BuildWalls(origin, underground),
		HouseStage.Furnishings => BuildFurnishings(origin, underground),
		_ => false,
	};

	private static bool BuildFrame(Point origin, bool underground)
	{
		foreach (int postColumn in PostColumns)
		{
			int x = origin.X + postColumn;
			int ground = FindSiteGroundY(x, origin, underground);
			for (int y = ground - 1; y >= origin.Y + Height; y--)
			{
				if (!PlaceWoodBlock(x, y, trimGrowth: !underground))
				{
					return false;
				}
			}
		}

		for (int y = Height - 1; y >= 0; y--)
		{
			for (int x = 0; x < Width; x++)
			{
				if (IsFrame(x, y) && !PlaceWoodBlock(origin.X + x, origin.Y + y, trimGrowth: !underground))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool PlaceWoodBlock(int x, int y, bool trimGrowth)
	{
		Tile tile = Main.tile[x, y];
		if (trimGrowth && IsWildGrowth(x, y, tile))
		{
			WorldGen.KillTile(x, y, noItem: true);
		}

		if (!tile.HasTile)
		{
			WorldGen.PlaceTile(x, y, TileID.WoodBlock, mute: true);
		}

		return IsSolidWoodBlock(tile);
	}

	private static bool BuildWalls(Point origin, bool underground)
	{
		for (int y = 1; y < Height - 1; y++)
		{
			for (int x = 1; x < Width - 1; x++)
			{
				int worldX = origin.X + x;
				int worldY = origin.Y + y;
				if (Main.tile[worldX, worldY].WallType == WallID.None)
				{
					WorldGen.PlaceWall(worldX, worldY, WallID.Wood, mute: true);
				}
				else if (underground && IsSiteBackground(Main.tile[worldX, worldY], underground: true))
				{
					Tile tile = Main.tile[worldX, worldY];
					tile.WallType = WallID.Wood;
					tile.WallColor = PaintID.None;
					tile.IsWallInvisible = false;
					tile.IsWallFullbright = false;
					WorldGen.SquareWallFrame(worldX, worldY);
				}

				if (Main.tile[worldX, worldY].WallType != WallID.Wood)
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool BuildFurnishings(Point origin, bool underground)
	{
		bool doorOpen = !GetOpenDoorBounds(origin).IsEmpty;
		foreach (Furnishing furnishing in Furniture)
		{
			if (furnishing.Type == TileID.ClosedDoor && doorOpen)
			{
				continue;
			}

			if (!PlaceFurniture(origin, furnishing))
			{
				return false;
			}
		}

		return TryPlaceBanner(origin, underground);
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

	internal static bool TryPlaceBanner(Point origin, bool underground)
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

		int style = underground ? VillageBanner.CaveStyle : VillageBanner.ForestStyle;
		WorldGen.PlaceObject(x, topY, ModContent.TileType<VillageBanner>(), mute: true, style: style);
		return HasBanner(origin);
	}

	private static Rectangle GetOpenDoorBounds(Point origin)
	{
		const int frameStep = 18;
		const int openDoorHeight = 3;
		int top = origin.Y + DoorTop;
		Tile hinge = Main.tile[origin.X, top];
		if (!hinge.HasUnactuatedTile || hinge.TileType != TileID.OpenDoor
			|| hinge.TileFrameX < 0 || hinge.TileFrameY < 0 || hinge.TileFrameY % (openDoorHeight * frameStep) != 0)
		{
			return Rectangle.Empty;
		}

		// The vanilla door sheet has two columns for each swing direction.
		int hingeFrameX = hinge.TileFrameX % (4 * frameStep);
		if (hingeFrameX != 0 && hingeFrameX != 3 * frameStep)
		{
			return Rectangle.Empty;
		}

		int left = hingeFrameX == 0 ? origin.X : origin.X - 1;
		int leftFrameX = hinge.TileFrameX - (origin.X - left) * frameStep;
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
		if (data is null)
		{
			WorldGen.PlaceTile(bounds.X, bounds.Y, furniture.Type, mute: true);
			Tile tile = Main.tile[bounds.X, bounds.Y];
			return tile.HasTile && tile.TileType == furniture.Type;
		}

		return WorldGen.PlaceObject(bounds.X + data.Origin.X, bounds.Y + data.Origin.Y, furniture.Type, mute: true);
	}

	private static bool IsFrame(int x, int y)
	{
		return y == 0 || y == Height - 1 || x == Width - 1 || (x == 0 && y < DoorTop);
	}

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
