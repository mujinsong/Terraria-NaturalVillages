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

		Point leftHouse = originA.X <= originB.X ? originA : originB;
		Point rightHouse = originA.X <= originB.X ? originB : originA;
		int leftFloor = leftHouse.Y + ForestHouse.Height - 1;
		int rightFloor = rightHouse.Y + ForestHouse.Height - 1;
		int verticalDiff = Math.Abs(rightFloor - leftFloor);
		if (biome == VillageBiome.Ocean && verticalDiff <= 1 && TryBuildOceanPier(originA, originB))
		{
			return true;
		}

		int startX = leftHouse.X + ForestHouse.Width;
		int endX = rightHouse.X - 1;
		int span = endX - startX + 1;
		if (span >= 1 && span <= 56 && verticalDiff <= span && TryBuildSpanConnector(biome, startX, endX, leftFloor, rightFloor))
		{
			return true;
		}

		if (verticalDiff >= 1 && verticalDiff <= 36 && Math.Abs(rightHouse.X - leftHouse.X) <= 56)
		{
			return TryBuildSwitchbackConnector(biome, leftHouse, rightHouse);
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

		int leftFloor = leftHouse.Y + ForestHouse.Height - 1;
		int rightFloor = rightHouse.Y + ForestHouse.Height - 1;
		if (Math.Abs(rightFloor - leftFloor) > 1)
		{
			return false;
		}

		int deckY = Math.Min(leftFloor, rightFloor);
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

	private static bool TryBuildSpanConnector(VillageBiome biome, int startX, int endX, int leftFloor, int rightFloor)
	{
		int span = endX - startX + 1;
		int verticalDiff = Math.Abs(rightFloor - leftFloor);
		if (span < 1 || span > 56 || verticalDiff > span)
		{
			return false;
		}

		bool undergroundOnly = VillageBiomeCatalog.IsUndergroundLayer(biome);
		VillageBiomeSpec spec = VillageBiomeCatalog.Get(biome);
		ReadOnlySpan<int> shifts = [0, -2, 2, -4, 4];
		int[] pathY = new int[span];
		if (IsSpanConnectorAlreadyPassable(startX, leftFloor, rightFloor, shifts, pathY))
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

			if (CanBuildConnectorProfile(startX, leftFloor, pathY, undergroundOnly))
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
				int prevY = i == 0 ? leftFloor : pathY[i - 1];
				int curY = pathY[i];
				int tileY = Math.Min(prevY, curY);
				bool isStep = curY != prevY;
				minY = Math.Min(minY, tileY - 3);
				maxY = Math.Max(maxY, tileY + 8);

				for (int dy = 1; dy <= 3; dy++)
				{
					int wy = tileY - dy;
					Tile blocker = Main.tile[x, wy];
					if (blocker.HasTile && (Main.tileCut[blocker.TileType]
						|| IsSafeCarvableNaturalTile(x, wy, blocker, dy == 3, allowSurfaceAirWall: !undergroundOnly)))
					{
						WorldGen.KillTile(x, wy, noItem: true);
						changed = true;
					}
				}

				Tile floor = Main.tile[x, tileY];
				if (isStep && floor.HasTile && !TileID.Sets.Platforms[floor.TileType]
					&& IsSafeCarvableNaturalTile(x, tileY, floor, checkCeilingAbove: false, allowSurfaceAirWall: !undergroundOnly))
				{
					WorldGen.KillTile(x, tileY, noItem: true);
					changed = true;
				}

				if (!Main.tile[x, tileY].HasTile)
				{
					WorldGen.PlaceTile(x, tileY, TileID.Platforms, mute: true);
					if (Main.tile[x, tileY].HasTile)
					{
						VillageOreHistory.RecordVillageTile(x, tileY);
						changed = true;
					}
				}

				if (isStep && Main.tile[x, tileY].HasTile && TileID.Sets.Platforms[Main.tile[x, tileY].TileType])
				{
					SlopeType slope = curY < prevY ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
					WorldGen.SlopeTile(x, tileY, (int)slope);
					WorldGen.SquareTileFrame(x, tileY, resetFrame: true);
					changed = true;
				}

				if (!undergroundOnly)
				{
					Tile rail = Main.tile[x, tileY - 1];
					if (!rail.HasTile && rail.WallType == WallID.None && IsSafeAir(rail) && IsUnmarked(rail)
						&& !VillageOreHistory.IsPlayerModifiedTileOrWall(x, tileY - 1))
					{
						PlaceSafeWall(x, tileY - 1, spec.FenceWall);
						changed = true;
					}

					if (i % 6 == 3 && curY == prevY)
					{
						changed |= PlaceBridgeSupportPost(x, tileY + 1, spec.FrameTile);
					}
					if (span >= 4 && i % 8 == 4)
					{
						changed |= TryPlaceConnectorTorch(x, tileY - 1);
					}
				}
			}
		}

		if (changed)
		{
			SyncArea(new Rectangle(startX, minY - 1, span, maxY - minY + 3));
		}

		return true;
	}

	private static bool TryBuildSwitchbackConnector(VillageBiome biome, Point leftHouse, Point rightHouse)
	{
		bool undergroundOnly = VillageBiomeCatalog.IsUndergroundLayer(biome);
		VillageBiomeSpec spec = VillageBiomeCatalog.Get(biome);
		int leftFloor = leftHouse.Y + ForestHouse.Height - 1;
		int rightFloor = rightHouse.Y + ForestHouse.Height - 1;
		int highY = Math.Min(leftFloor, rightFloor);
		int lowY = Math.Max(leftFloor, rightFloor);
		Point highHouse = leftFloor <= rightFloor ? leftHouse : rightHouse;
		Point lowHouse = leftFloor <= rightFloor ? rightHouse : leftHouse;
		int startX = leftHouse.X + ForestHouse.Width;
		int endX = rightHouse.X - 1;
		int span = endX - startX + 1;

		if (span >= 5 && span <= 56)
		{
			int shaftWidth = Math.Min(span, 6);
			int shaftStart = startX + (span - shaftWidth) / 2;
			int shaftEnd = shaftStart + shaftWidth - 1;
			bool highOnLeft = leftFloor <= rightFloor;
			int topBridgeStart = highOnLeft ? startX : shaftEnd + 1;
			int topBridgeEnd = highOnLeft ? shaftStart - 1 : endX;
			int bottomBridgeStart = highOnLeft ? shaftStart : startX;
			int bottomBridgeEnd = highOnLeft ? endX : shaftEnd;
			if (TryBuildSwitchbackShaft(spec, undergroundOnly, shaftStart, shaftEnd, highY, lowY,
				startFromLeft: highOnLeft, topBridgeStart, topBridgeEnd, bottomBridgeStart, bottomBridgeEnd,
				leftHouse, rightHouse, checkAvoidHouses: false))
			{
				return true;
			}
		}

		// Fallback exterior stairwell outside left doors when houses overlap horizontally or sit within < 5 tiles.
		int minHouseX = Math.Min(leftHouse.X, rightHouse.X);
		int leftShaftEnd = minHouseX - 1;
		int leftShaftStart = leftShaftEnd - 4;
		if (TryBuildSwitchbackShaft(spec, undergroundOnly, leftShaftStart, leftShaftEnd, highY, lowY,
			startFromLeft: false, leftShaftStart, highHouse.X - 1, leftShaftStart, lowHouse.X - 1,
			leftHouse, rightHouse, checkAvoidHouses: true))
		{
			return true;
		}

		// Mirror exterior stairwell outside right doors.
		int maxHouseRight = Math.Max(leftHouse.X + ForestHouse.Width - 1, rightHouse.X + ForestHouse.Width - 1);
		int rightShaftStart = maxHouseRight + 1;
		int rightShaftEnd = rightShaftStart + 4;
		return TryBuildSwitchbackShaft(spec, undergroundOnly, rightShaftStart, rightShaftEnd, highY, lowY,
			startFromLeft: true, highHouse.X + ForestHouse.Width, rightShaftEnd, lowHouse.X + ForestHouse.Width, rightShaftEnd,
			leftHouse, rightHouse, checkAvoidHouses: true);
	}

	private readonly record struct StairCell(int X, int Y, SlopeType Slope, bool IsLanding);

	private static bool TryBuildSwitchbackShaft(
		VillageBiomeSpec spec,
		bool undergroundOnly,
		int shaftStart,
		int shaftEnd,
		int highY,
		int lowY,
		bool startFromLeft,
		int topBridgeStart,
		int topBridgeEnd,
		int bottomBridgeStart,
		int bottomBridgeEnd,
		Point leftHouse,
		Point rightHouse,
		bool checkAvoidHouses)
	{
		int shaftWidth = shaftEnd - shaftStart + 1;
		if (shaftWidth < 5 || lowY <= highY)
		{
			return false;
		}

		var cells = new List<StairCell>();
		bool goingRight = startFromLeft;
		int y = highY;
		int flightsWidth = shaftWidth - 2;
		int stepPerFlight = Math.Clamp(flightsWidth, 3, 4);
		while (y < lowY)
		{
			int drop = Math.Min(stepPerFlight, lowY - y);
			int turnX = goingRight ? shaftStart : shaftEnd;
			cells.Add(new StairCell(turnX, y, SlopeType.Solid, IsLanding: true));

			for (int step = 0; step < drop; step++)
			{
				int sx = goingRight ? shaftStart + 1 + step : shaftEnd - 1 - step;
				int sy = y + step;
				SlopeType slope = goingRight ? SlopeType.SlopeDownLeft : SlopeType.SlopeDownRight;
				cells.Add(new StairCell(sx, sy, slope, IsLanding: false));
			}

			y += drop;
			int arriveX = goingRight ? shaftStart + drop + 1 : shaftEnd - drop - 1;
			arriveX = Math.Clamp(arriveX, shaftStart, shaftEnd);
			if (goingRight)
			{
				for (int fillX = arriveX; fillX <= shaftEnd; fillX++)
				{
					cells.Add(new StairCell(fillX, y, SlopeType.Solid, IsLanding: true));
				}
			}
			else
			{
				for (int fillX = shaftStart; fillX <= arriveX; fillX++)
				{
					cells.Add(new StairCell(fillX, y, SlopeType.Solid, IsLanding: true));
				}
			}

			if (y < lowY)
			{
				int turnDrop = Math.Min(2, lowY - y);
				y += turnDrop;
			}

			goingRight = !goingRight;
		}

		for (int bx = topBridgeStart; bx <= topBridgeEnd; bx++)
		{
			cells.Add(new StairCell(bx, highY, SlopeType.Solid, IsLanding: true));
		}

		for (int bx = bottomBridgeStart; bx <= bottomBridgeEnd; bx++)
		{
			cells.Add(new StairCell(bx, lowY, SlopeType.Solid, IsLanding: true));
		}

		Rectangle leftHouseRect = new(leftHouse.X, leftHouse.Y, ForestHouse.Width, ForestHouse.Height);
		Rectangle rightHouseRect = new(rightHouse.X, rightHouse.Y, ForestHouse.Width, ForestHouse.Height);

		// Verify every stair/landing cell is safe to carve & place without colliding with protected structures or houses.
		int minX = int.MaxValue;
		int maxX = int.MinValue;
		int minY = highY - 3;
		int maxY = lowY;
		foreach (StairCell cell in cells)
		{
			minX = Math.Min(minX, cell.X);
			maxX = Math.Max(maxX, cell.X);
			if (!WorldGen.InWorld(cell.X, cell.Y - 4, 8) || !WorldGen.InWorld(cell.X, cell.Y + 2, 8))
			{
				return false;
			}

			if (checkAvoidHouses)
			{
				Rectangle colRect = new(cell.X, cell.Y - 3, 1, 4);
				if (colRect.Intersects(leftHouseRect) || colRect.Intersects(rightHouseRect))
				{
					return false;
				}
			}

			Rectangle stepRect = new(cell.X, cell.Y - 3, 1, 4);
			if (VillageBiomeCatalog.IsProtectedStructureNear(stepRect)
				|| !VillageSystem.CanPlaceInStructures(GenVars.structures, stepRect, padding: 2)
				|| HasPlayerIn(stepRect))
			{
				return false;
			}

			Tile floor = Main.tile[cell.X, cell.Y];
			if (!IsSafeConnectorSpace(cell.X, cell.Y, floor, allowSurfaceAirWall: !undergroundOnly))
			{
				return false;
			}

			if (floor.HasTile && !WorldGen.SolidOrSlopedTile(floor) && !TileID.Sets.Platforms[floor.TileType]
				&& !IsSafeCarvableNaturalTile(cell.X, cell.Y, floor, checkCeilingAbove: false, allowSurfaceAirWall: !undergroundOnly))
			{
				return false;
			}

			for (int dy = 1; dy <= 3; dy++)
			{
				int wy = cell.Y - dy;
				Tile blocker = Main.tile[cell.X, wy];
				if (!IsSafeConnectorSpace(cell.X, cell.Y - dy, blocker, allowSurfaceAirWall: !undergroundOnly))
				{
					return false;
				}

				if (blocker.HasTile && !TileID.Sets.Platforms[blocker.TileType] && !Main.tileCut[blocker.TileType]
					&& !IsSafeCarvableNaturalTile(cell.X, wy, blocker, dy == 3, allowSurfaceAirWall: !undergroundOnly))
				{
					return false;
				}
			}
		}

		bool changed = false;
		using (VillageOreHistory.BeginVillagePlacement())
		{
			foreach (StairCell cell in cells)
			{
				for (int dy = 1; dy <= 3; dy++)
				{
					int wy = cell.Y - dy;
					Tile blocker = Main.tile[cell.X, wy];
					if (blocker.HasTile && !TileID.Sets.Platforms[blocker.TileType]
						&& (Main.tileCut[blocker.TileType]
							|| IsSafeCarvableNaturalTile(cell.X, wy, blocker, dy == 3, allowSurfaceAirWall: !undergroundOnly)))
					{
						WorldGen.KillTile(cell.X, wy, noItem: true);
						changed = true;
					}
				}

				Tile floor = Main.tile[cell.X, cell.Y];
				if (cell.Slope != SlopeType.Solid && floor.HasTile && !TileID.Sets.Platforms[floor.TileType]
					&& IsSafeCarvableNaturalTile(cell.X, cell.Y, floor, checkCeilingAbove: false, allowSurfaceAirWall: !undergroundOnly))
				{
					WorldGen.KillTile(cell.X, cell.Y, noItem: true);
					changed = true;
				}

				if (!Main.tile[cell.X, cell.Y].HasTile)
				{
					WorldGen.PlaceTile(cell.X, cell.Y, TileID.Platforms, mute: true);
					if (Main.tile[cell.X, cell.Y].HasTile)
					{
						VillageOreHistory.RecordVillageTile(cell.X, cell.Y);
						changed = true;
					}
				}

				if (cell.Slope != SlopeType.Solid && Main.tile[cell.X, cell.Y].HasTile
					&& TileID.Sets.Platforms[Main.tile[cell.X, cell.Y].TileType])
				{
					WorldGen.SlopeTile(cell.X, cell.Y, (int)cell.Slope);
					WorldGen.SquareTileFrame(cell.X, cell.Y, resetFrame: true);
					changed = true;
				}

				if (!undergroundOnly && cell.IsLanding)
				{
					PlaceSafeWall(cell.X, cell.Y - 1, spec.FenceWall);
				}

				if (cell.IsLanding && cell.X == shaftStart && (cell.Y - highY) % 8 == 0)
				{
					changed |= TryPlaceConnectorTorch(cell.X, cell.Y - 1);
				}
			}

			if (!undergroundOnly)
			{
				changed |= PlaceBridgeSupportPost(shaftStart, lowY + 1, spec.FrameTile);
				changed |= PlaceBridgeSupportPost(shaftEnd, lowY + 1, spec.FrameTile);
			}
		}

		if (changed && minX <= maxX)
		{
			SyncArea(new Rectangle(minX, minY - 1, maxX - minX + 1, maxY - minY + 11));
		}

		return true;
	}

	private static bool PlaceBridgeSupportPost(int x, int startY, ushort frameTile)
	{
		bool placed = false;
		for (int y = startY; y < Math.Min(Main.maxTilesY - 10, startY + 8); y++)
		{
			Tile post = Main.tile[x, y];
			if (post.HasTile
				|| !IsSafeAir(post)
				|| !IsUnmarked(post)
				|| VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
				|| !VillageSystem.CanPlaceInStructures(GenVars.structures, new Rectangle(x, y, 1, 1), padding: 0))
			{
				break;
			}

			PlaceSafeBlock(x, y, frameTile);
			placed = true;
		}

		return placed;
	}

	private static bool TryPlaceConnectorTorch(int x, int y)
	{
		if (!WorldGen.InWorld(x, y, 4))
		{
			return false;
		}

		Tile spot = Main.tile[x, y];
		if (spot.HasTile || !IsSafeAir(spot) || !IsUnmarked(spot) || VillageOreHistory.IsPlayerModifiedTileOrWall(x, y))
		{
			return false;
		}

		WorldGen.PlaceTile(x, y, TileID.Torches, mute: true);
		if (Main.tile[x, y].HasTile)
		{
			VillageOreHistory.RecordVillageTile(x, y);
			return true;
		}

		return false;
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

	private static bool IsSpanConnectorAlreadyPassable(int startX, int leftFloor, int rightFloor,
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
				int prevY = i == 0 ? leftFloor : pathY[i - 1];
				int curY = pathY[i];
				int tileY = Math.Min(prevY, curY);
				if (!HasWalkablePassableColumn(startX + i, curY)
					&& !(tileY != curY && HasWalkablePassableColumn(startX + i, tileY)))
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
			int verticalDiff = Math.Abs(rightFloor - leftFloor);
			bool keepEndLandings = span >= verticalDiff + 2;
			int currentY = leftFloor;
			for (int i = 0; i < span; i++)
			{
				bool inLanding = keepEndLandings && (i == 0 || i == span - 1);
				if (!inLanding)
				{
					if (currentY < rightFloor)
					{
						currentY++;
					}
					else if (currentY > rightFloor)
					{
						currentY--;
					}
				}
				else if (i == span - 1)
				{
					currentY = rightFloor;
				}

				pathY[i] = currentY;
			}

			return Math.Abs(pathY[span - 1] - rightFloor) <= 1;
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

		return Math.Abs(pathY[span - 1] - rightFloor) <= 1;
	}

	private static bool CanBuildConnectorProfile(int startX, int leftFloor, int[] pathY, bool undergroundOnly)
	{
		for (int i = 0; i < pathY.Length; i++)
		{
			int x = startX + i;
			int prevY = i == 0 ? leftFloor : pathY[i - 1];
			int curY = pathY[i];
			int tileY = Math.Min(prevY, curY);
			bool isStep = curY != prevY;
			if (!WorldGen.InWorld(x, tileY - 4, 8) || !WorldGen.InWorld(x, tileY + 2, 8))
			{
				return false;
			}

			Rectangle stepRect = new(x, tileY - 3, 1, 4);
			if (VillageBiomeCatalog.IsProtectedStructureNear(stepRect)
				|| !VillageSystem.CanPlaceInStructures(GenVars.structures, stepRect, padding: 2)
				|| HasPlayerIn(stepRect))
			{
				return false;
			}

			Tile floor = Main.tile[x, tileY];
			if (!IsSafeConnectorSpace(x, tileY, floor, allowSurfaceAirWall: !undergroundOnly))
			{
				return false;
			}

			if (floor.HasTile && !WorldGen.SolidOrSlopedTile(floor) && !TileID.Sets.Platforms[floor.TileType]
				&& !(isStep && IsSafeCarvableNaturalTile(x, tileY, floor, checkCeilingAbove: false, allowSurfaceAirWall: !undergroundOnly)))
			{
				return false;
			}

			for (int dy = 1; dy <= 3; dy++)
			{
				int wy = tileY - dy;
				Tile blocker = Main.tile[x, wy];
				if (!IsSafeConnectorSpace(x, wy, blocker, allowSurfaceAirWall: !undergroundOnly))
				{
					return false;
				}

				if (blocker.HasTile && !Main.tileCut[blocker.TileType]
					&& !(blocker.TileType == TileID.Torches && !VillageOreHistory.HasPlayerTile(x, wy) && VillageOreHistory.IsConfirmedVillageTile(x, wy))
					&& !IsSafeCarvableNaturalTile(x, wy, blocker, dy == 3, allowSurfaceAirWall: !undergroundOnly))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool IsSafeConnectorSpace(int x, int y, Tile tile, bool allowSurfaceAirWall) =>
		IsSafeAir(tile)
		&& IsUnmarked(tile)
		&& ((allowSurfaceAirWall && tile.WallType == WallID.None) || VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType))
		&& !VillageOreHistory.IsPlayerModifiedTileOrWall(x, y)
		&& (!tile.HasTile || (!TileID.Sets.BasicChest[tile.TileType] && Chest.FindChestByGuessing(x, y) < 0));

	internal static bool IsCarvableNaturalTile(int x, int y, Tile tile)
	{
		if (!tile.HasUnactuatedTile
			|| !IsCarvableNaturalBlock(tile.TileType)
			|| !IsUnmarked(tile)
			|| !IsSafeAir(tile)
			|| (tile.WallType != WallID.None && !VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType))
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

		return true;
	}

	private static bool IsSafeCarvableNaturalTile(int x, int y, Tile tile, bool checkCeilingAbove, bool allowSurfaceAirWall = false)
	{
		if (!IsCarvableNaturalTile(x, y, tile))
		{
			return false;
		}

		if (!allowSurfaceAirWall && !VillageBiomeCatalog.IsNaturalUndergroundWall(tile.WallType))
		{
			return false;
		}

		if (checkCeilingAbove)
		{
			Tile above = Main.tile[x, y - 1];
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
		type is TileID.Dirt or TileID.Grass or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass
			or TileID.Stone or TileID.Mud or TileID.ClayBlock or TileID.Silt or TileID.Slush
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
