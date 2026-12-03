using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace NaturalVillages.Common.Systems;

internal static class ResidentPhysics
{
	private const float SlopeEpsilon = 0.5f;

	internal static bool HasClearance(Vector2 topLeft, int width, int height)
	{
		float right = topLeft.X + width;
		float bottom = topLeft.Y + height;
		int minX = Math.Clamp((int)(topLeft.X / 16f) - 1, 0, Main.maxTilesX - 1);
		int maxX = Math.Clamp((int)(right / 16f) + 1, 0, Main.maxTilesX - 1);
		int minY = Math.Clamp((int)(topLeft.Y / 16f) - 1, 0, Main.maxTilesY - 1);
		int maxY = Math.Clamp((int)(bottom / 16f) + 1, 0, Main.maxTilesY - 1);

		for (int x = minX; x <= maxX; x++)
		{
			for (int y = minY; y <= maxY; y++)
			{
				Tile tile = Main.tile[x, y];
				if (!WorldGen.SolidOrSlopedTile(tile))
				{
					continue;
				}

				float tileLeft = x * 16f;
				float tileTop = y * 16f;
				float tileBottom = tileTop + 16f;
				if (tile.IsHalfBlock)
				{
					tileTop += 8f;
				}

				if (right <= tileLeft || topLeft.X >= tileLeft + 16f || bottom <= tileTop || topLeft.Y >= tileBottom)
				{
					continue;
				}

				if (tile.IsHalfBlock)
				{
					return false;
				}

				switch (tile.Slope)
				{
					case SlopeType.Solid:
						return false;
					case SlopeType.SlopeDownLeft:
					{
						float surfaceY = tileTop + MathF.Max(0f, topLeft.X - tileLeft);
						if (bottom > surfaceY + SlopeEpsilon)
						{
							return false;
						}
						break;
					}
					case SlopeType.SlopeDownRight:
					{
						float surfaceY = tileTop + MathF.Max(0f, tileLeft + 16f - right);
						if (bottom > surfaceY + SlopeEpsilon)
						{
							return false;
						}
						break;
					}
					case SlopeType.SlopeUpLeft:
					{
						float ceilingY = tileBottom - MathF.Max(0f, topLeft.X - tileLeft);
						if (topLeft.Y < ceilingY - SlopeEpsilon)
						{
							return false;
						}
						break;
					}
					case SlopeType.SlopeUpRight:
					{
						float ceilingY = tileBottom - MathF.Max(0f, tileLeft + 16f - right);
						if (topLeft.Y < ceilingY - SlopeEpsilon)
						{
							return false;
						}
						break;
					}
				}
			}
		}

		return true;
	}

	internal static bool TryStandOn(int x, int y, int width, int height, bool allowPlatforms, out Vector2 bottom, int direction = 0)
	{
		if (!WorldGen.InWorld(x, y, 5)
			|| Main.tile[x, y - 1].LiquidAmount != 0
			|| Main.tile[x, y - 2].LiquidAmount != 0)
		{
			bottom = default;
			return false;
		}

		Tile ground = Main.tile[x, y];
		bool validPlatform = allowPlatforms && ground.HasUnactuatedTile
			&& (TileID.Sets.Platforms[ground.TileType]
				|| Main.tileSolidTop[ground.TileType] && ground.TileFrameY == 0);
		if (!WorldGen.SolidOrSlopedTile(ground) && !validPlatform)
		{
			bottom = default;
			return false;
		}

		int step = direction < 0 ? -2 : 2;
		ReadOnlySpan<int> offsets = [0, -step, step];
		float center = x * 16f + 8f;
		foreach (int offset in offsets)
		{
			float footX = center + offset;
			float topLeftX = footX - width / 2f;
			float footY = GetStandingBottomY(x, y, ground, topLeftX, width);
			Vector2 topLeft = new(topLeftX, footY - height);
			if (HasClearance(topLeft, width, height))
			{
				bottom = new Vector2(footX, footY);
				return true;
			}
		}

		bottom = default;
		return false;
	}

	private static float GetStandingBottomY(int standX, int standY, Tile ground, float topLeftX, int width)
	{
		float right = topLeftX + width;
		float bottomY = GetSurfaceY(standX, standY, ground, topLeftX, width);
		int minX = Math.Clamp((int)(topLeftX / 16f), 0, Main.maxTilesX - 1);
		int maxX = Math.Clamp((int)((right - 0.001f) / 16f), 0, Main.maxTilesX - 1);
		int minY = Math.Max(0, standY - 1);
		for (int x = minX; x <= maxX; x++)
		{
			for (int y = minY; y <= standY; y++)
			{
				if (x == standX && y == standY)
				{
					continue;
				}

				Tile neighbor = Main.tile[x, y];
				if (!WorldGen.SolidOrSlopedTile(neighbor) || (y < standY && !neighbor.TopSlope))
				{
					continue;
				}

				float neighborLeft = x * 16f;
				if (right <= neighborLeft || topLeftX >= neighborLeft + 16f)
				{
					continue;
				}

				float candidateY = GetSurfaceY(x, y, neighbor, topLeftX, width);
				if (candidateY >= (standY - 1) * 16f && candidateY < bottomY)
				{
					bottomY = candidateY;
				}
			}
		}

		return bottomY;
	}

	private static float GetSurfaceY(int x, int y, Tile tile, float topLeftX, int width)
	{
		float tileLeft = x * 16f;
		float tileTop = y * 16f;
		if (tile.IsHalfBlock)
		{
			return tileTop + 8f;
		}

		return tile.Slope switch
		{
			SlopeType.SlopeDownLeft => tileTop + Math.Clamp(topLeftX - tileLeft, 0f, 16f),
			SlopeType.SlopeDownRight => tileTop + Math.Clamp(tileLeft + 16f - (topLeftX + width), 0f, 16f),
			_ => tileTop,
		};
	}
}
