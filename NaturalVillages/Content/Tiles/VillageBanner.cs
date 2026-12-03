using System;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Systems;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace NaturalVillages.Content.Tiles;

public sealed class VillageBanner : ModTile
{
	public const int ForestStyle = (int)VillageBiome.Forest;
	public const int CaveStyle = (int)VillageBiome.Cave;

	public static int StyleForBiome(VillageBiome biome) => Math.Clamp((int)biome, 0, VillageBiomeCatalog.Count - 1);

	public override void SetStaticDefaults()
	{
		Main.tileFrameImportant[Type] = true;
		Main.tileNoAttach[Type] = true;
		Main.tileLavaDeath[Type] = false;
		TileID.Sets.DisableSmartCursor[Type] = true;

		TileObjectData.newTile.CopyFrom(TileObjectData.Style1x2Top);
		TileObjectData.newTile.Height = 3;
		TileObjectData.newTile.CoordinateHeights = [16, 16, 16];
		TileObjectData.newTile.Origin = new Point16(0, 0);
		TileObjectData.newTile.StyleHorizontal = true;
		TileObjectData.newTile.AnchorTop = new AnchorData(
			AnchorType.SolidTile | AnchorType.SolidSide | AnchorType.SolidBottom | AnchorType.PlanterBox,
			TileObjectData.newTile.Width, 0);
		TileObjectData.addTile(Type);

		DustType = DustID.WoodFurniture;
		AddMapEntry(new Color(74, 152, 86), CreateMapEntryName());
	}

	public override bool CanDrop(int i, int j) => false;

	public override bool CanExplode(int i, int j) => false;

	public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => false;

	public override bool CanKillTile(int i, int j, ref bool blockDamaged)
	{
		if (!VillageSystem.CanCurrentActorBreakBanner(i, j, notify: true))
		{
			blockDamaged = false;
			return false;
		}

		return true;
	}

	public override void KillMultiTile(int i, int j, int frameX, int frameY)
	{
		VillageSystem.OnBannerDestroyed(i, j);
	}
}

public sealed class VillageBannerAnchorGuard : GlobalTile
{
	internal static bool IsBannerCeilingAnchor(int i, int j)
	{
		if (!WorldGen.InWorld(i, j + 1, 1))
		{
			return false;
		}

		Tile below = Main.tile[i, j + 1];
		return below.HasTile && below.TileType == ModContent.TileType<VillageBanner>() && below.TileFrameY == 0;
	}

	public override bool CanExplode(int i, int j, int type)
	{
		if (type != ModContent.TileType<VillageBanner>() && IsBannerCeilingAnchor(i, j))
		{
			return false;
		}

		return base.CanExplode(i, j, type);
	}

	public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged)
	{
		if (type != ModContent.TileType<VillageBanner>() && IsBannerCeilingAnchor(i, j)
			&& !VillageSystem.CanCurrentActorBreakBanner(i, j + 1, notify: true))
		{
			blockDamaged = false;
			return false;
		}

		return base.CanKillTile(i, j, type, ref blockDamaged);
	}

	public override bool Slope(int i, int j, int type)
	{
		if (type != ModContent.TileType<VillageBanner>() && IsBannerCeilingAnchor(i, j))
		{
			return false;
		}

		return base.Slope(i, j, type);
	}

	public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced)
	{
		if (type != ModContent.TileType<VillageBanner>() && IsBannerCeilingAnchor(i, j))
		{
			return false;
		}

		return base.CanReplace(i, j, type, tileTypeBeingPlaced);
	}
}
