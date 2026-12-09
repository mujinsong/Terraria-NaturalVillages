using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace NaturalVillages.Common.Systems;

public enum VillageBiome
{
	Forest = 0,
	Cave = 1,
	Desert = 2,
	Oasis = 3,
	Snow = 4,
	Jungle = 5,
	Ocean = 6,
	Corruption = 7,
	Crimson = 8,
	Hallow = 9,
	Graveyard = 10,
	UndergroundJungle = 11,
	UndergroundSnow = 12,
	UndergroundCorruption = 13,
	UndergroundCrimson = 14,
	UndergroundHallow = 15,
	GlowingMushroom = 16,
	Granite = 17,
	Marble = 18,
	Underworld = 19,
}

public enum VillageLayer
{
	Surface,
	Underground,
	Underworld,
}

public enum RangedWeaponStyle
{
	Bow,
	Crossbow,
	Firearm,
}

public enum TownFortificationKind
{
	SurfaceFort,
	UndergroundFortress,
	OceanHarborFort,
}

internal sealed record VillageBiomeSpec(
	VillageBiome Biome,
	VillageLayer Layer,
	ushort FrameTile,
	ushort TrimTile,
	ushort WallTile,
	ushort FenceWall,
	RangedWeaponStyle RangedWeapon,
	bool HasUpgradedWeapon,
	bool HasUpgradedArmor,
	TownFortificationKind FortificationKind,
	int PreferredHerbIndex,
	Color OutfitTint,
	Color HatColor,
	Color ScarfColor,
	int[] HunterLoot);

internal static class VillageBiomeCatalog
{
	internal const int Count = 20;

	internal static readonly VillageBiome[] AllBiomes =
	[
		VillageBiome.Forest,
		VillageBiome.Cave,
		VillageBiome.Desert,
		VillageBiome.Oasis,
		VillageBiome.Snow,
		VillageBiome.Jungle,
		VillageBiome.Ocean,
		VillageBiome.Corruption,
		VillageBiome.Crimson,
		VillageBiome.Hallow,
		VillageBiome.Graveyard,
		VillageBiome.UndergroundJungle,
		VillageBiome.UndergroundSnow,
		VillageBiome.UndergroundCorruption,
		VillageBiome.UndergroundCrimson,
		VillageBiome.UndergroundHallow,
		VillageBiome.GlowingMushroom,
		VillageBiome.Granite,
		VillageBiome.Marble,
		VillageBiome.Underworld,
	];

	private static readonly Dictionary<VillageBiome, VillageBiomeSpec> Specs = new()
	{
		[VillageBiome.Forest] = new(
			VillageBiome.Forest, VillageLayer.Surface,
			TileID.WoodBlock, TileID.GrayBrick, WallID.Wood, WallID.WoodenFence,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 0,
			new Color(235, 250, 225), new Color(72, 134, 62), new Color(220, 178, 68),
			[ItemID.Gel, ItemID.Lens]),

		[VillageBiome.Cave] = new(
			VillageBiome.Cave, VillageLayer.Underground,
			TileID.WoodBlock, TileID.GrayBrick, WallID.Wood, WallID.GrayBrick,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 1,
			new Color(220, 232, 248), new Color(92, 114, 152), new Color(214, 156, 62),
			[ItemID.Gel, ItemID.Cobweb, ItemID.Bone]),

		[VillageBiome.Desert] = new(
			VillageBiome.Desert, VillageLayer.Surface,
			TileID.SmoothSandstone, TileID.SandstoneBrick, WallID.SmoothSandstone, WallID.SandstoneBrick,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 3,
			new Color(252, 232, 194), new Color(214, 168, 86), new Color(184, 74, 48),
			[ItemID.AntlionMandible, ItemID.SandBlock]),

		[VillageBiome.Oasis] = new(
			VillageBiome.Oasis, VillageLayer.Surface,
			TileID.PalmWood, TileID.SmoothSandstone, WallID.PalmWood, WallID.WoodenFence,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: false, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 3,
			new Color(212, 250, 240), new Color(56, 168, 156), new Color(236, 198, 92),
			[ItemID.AntlionMandible, ItemID.Coral]),

		[VillageBiome.Snow] = new(
			VillageBiome.Snow, VillageLayer.Surface,
			TileID.BorealWood, TileID.SnowBrick, WallID.BorealWood, WallID.SnowBrick,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 4,
			new Color(214, 238, 255), new Color(120, 178, 224), new Color(235, 245, 255),
			[ItemID.FlinxFur, ItemID.IceBlock]),

		[VillageBiome.Jungle] = new(
			VillageBiome.Jungle, VillageLayer.Surface,
			TileID.RichMahogany, TileID.RichMahogany, WallID.RichMaogany, WallID.RichMahoganyFence,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 2,
			new Color(206, 246, 198), new Color(54, 152, 64), new Color(228, 186, 68),
			[ItemID.Stinger, ItemID.JungleSpores]),

		[VillageBiome.Ocean] = new(
			VillageBiome.Ocean, VillageLayer.Surface,
			TileID.PalmWood, TileID.SandstoneBrick, WallID.PalmWood, WallID.WoodenFence,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.OceanHarborFort, PreferredHerbIndex: 3,
			new Color(208, 234, 255), new Color(48, 122, 196), new Color(242, 134, 98),
			[ItemID.SharkFin, ItemID.Coral]),

		[VillageBiome.Corruption] = new(
			VillageBiome.Corruption, VillageLayer.Surface,
			TileID.Ebonwood, TileID.EbonstoneBrick, WallID.Ebonwood, WallID.EbonstoneBrick,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 5,
			new Color(220, 200, 248), new Color(102, 68, 146), new Color(156, 228, 92),
			[ItemID.RottenChunk]),

		[VillageBiome.Crimson] = new(
			VillageBiome.Crimson, VillageLayer.Surface,
			TileID.Shadewood, TileID.RedBrick, WallID.Shadewood, WallID.CrimstoneBrick,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 5,
			new Color(252, 208, 210), new Color(172, 44, 50), new Color(236, 208, 168),
			[ItemID.Vertebrae]),

		[VillageBiome.Hallow] = new(
			VillageBiome.Hallow, VillageLayer.Surface,
			TileID.Pearlwood, TileID.PearlstoneBrick, WallID.Pearlwood, WallID.PearlstoneBrick,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 0,
			new Color(255, 222, 248), new Color(216, 114, 198), new Color(252, 230, 120),
			[ItemID.PixieDust]),

		[VillageBiome.Graveyard] = new(
			VillageBiome.Graveyard, VillageLayer.Surface,
			TileID.SpookyWood, TileID.GrayBrick, WallID.GrayBrick, WallID.WoodenFence,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: false,
			TownFortificationKind.SurfaceFort, PreferredHerbIndex: 5,
			new Color(210, 216, 222), new Color(92, 98, 108), new Color(196, 206, 214),
			[ItemID.Cobweb, ItemID.Bone]),

		[VillageBiome.UndergroundJungle] = new(
			VillageBiome.UndergroundJungle, VillageLayer.Underground,
			TileID.RichMahogany, TileID.RichMahogany, WallID.RichMaogany, WallID.RichMahoganyFence,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 2,
			new Color(196, 240, 204), new Color(46, 134, 72), new Color(218, 174, 76),
			[ItemID.Stinger, ItemID.JungleSpores]),

		[VillageBiome.UndergroundSnow] = new(
			VillageBiome.UndergroundSnow, VillageLayer.Underground,
			TileID.SnowBrick, TileID.BorealWood, WallID.SnowBrick, WallID.BorealWood,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 4,
			new Color(196, 234, 255), new Color(76, 152, 196), new Color(218, 244, 255),
			[ItemID.FlinxFur, ItemID.IceBlock]),

		[VillageBiome.UndergroundCorruption] = new(
			VillageBiome.UndergroundCorruption, VillageLayer.Underground,
			TileID.EbonstoneBrick, TileID.Ebonwood, WallID.EbonstoneBrick, WallID.Ebonwood,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 5,
			new Color(206, 184, 244), new Color(84, 52, 132), new Color(194, 138, 246),
			[ItemID.RottenChunk]),

		[VillageBiome.UndergroundCrimson] = new(
			VillageBiome.UndergroundCrimson, VillageLayer.Underground,
			TileID.CrimstoneBrick, TileID.RedBrick, WallID.CrimstoneBrick, WallID.RedBrick,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 5,
			new Color(246, 192, 198), new Color(148, 34, 46), new Color(244, 196, 86),
			[ItemID.Vertebrae]),

		[VillageBiome.UndergroundHallow] = new(
			VillageBiome.UndergroundHallow, VillageLayer.Underground,
			TileID.PearlstoneBrick, TileID.Pearlwood, WallID.PearlstoneBrick, WallID.Pearlwood,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 2,
			new Color(236, 212, 255), new Color(144, 102, 216), new Color(162, 238, 255),
			[ItemID.PixieDust]),

		[VillageBiome.GlowingMushroom] = new(
			VillageBiome.GlowingMushroom, VillageLayer.Underground,
			TileID.MushroomBlock, TileID.MushroomBlock, WallID.Mushroom, WallID.Mushroom,
			RangedWeaponStyle.Bow, HasUpgradedWeapon: true, HasUpgradedArmor: false,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 1,
			new Color(188, 224, 255), new Color(46, 88, 196), new Color(112, 232, 255),
			[ItemID.GlowingMushroom]),

		[VillageBiome.Granite] = new(
			VillageBiome.Granite, VillageLayer.Underground,
			TileID.GraniteBlock, TileID.GraniteBlock, WallID.GraniteBlock, WallID.GraniteBlock,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 1,
			new Color(186, 206, 242), new Color(48, 60, 102), new Color(108, 186, 248),
			[ItemID.Granite]),

		[VillageBiome.Marble] = new(
			VillageBiome.Marble, VillageLayer.Underground,
			TileID.MarbleBlock, TileID.MarbleBlock, WallID.MarbleBlock, WallID.MarbleBlock,
			RangedWeaponStyle.Crossbow, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 1,
			new Color(246, 242, 232), new Color(224, 218, 206), new Color(236, 196, 86),
			[ItemID.Marble]),

		[VillageBiome.Underworld] = new(
			VillageBiome.Underworld, VillageLayer.Underworld,
			TileID.ObsidianBrick, TileID.HellstoneBrick, WallID.ObsidianBrick, WallID.HellstoneBrick,
			RangedWeaponStyle.Firearm, HasUpgradedWeapon: true, HasUpgradedArmor: true,
			TownFortificationKind.UndergroundFortress, PreferredHerbIndex: 6,
			new Color(248, 204, 188), new Color(76, 34, 42), new Color(252, 154, 48),
			[ItemID.Obsidian, ItemID.Hellstone]),
	};

	internal static VillageBiomeSpec Get(VillageBiome biome) =>
		Specs.TryGetValue(biome, out VillageBiomeSpec? spec) ? spec : Specs[VillageBiome.Forest];

	internal static bool IsUndergroundLayer(VillageBiome biome) => Get(biome).Layer != VillageLayer.Surface;

	internal static bool IsProtectedStructureTile(Tile tile) =>
		IsProtectedStructureTileCore(x: -1, y: -1, tile, checkOwnership: false);

	internal static bool IsProtectedStructureTile(int x, int y, Tile tile) =>
		IsProtectedStructureTileCore(x, y, tile, checkOwnership: true);

	private static bool IsProtectedStructureTileCore(int x, int y, Tile tile, bool checkOwnership)
	{
		if (tile.HasTile && tile.TileType is TileID.BlueDungeonBrick or TileID.GreenDungeonBrick or TileID.PinkDungeonBrick
			or TileID.Hive or TileID.CrispyHoneyBlock or TileID.LihzahrdBrick)
		{
			return true;
		}

		// Protect desert Pyramids (natural SandstoneBrick combined with SandstoneBrick wall).
		if (tile.HasTile && tile.TileType == TileID.SandstoneBrick && tile.WallType == WallID.SandstoneBrick
			&& (!checkOwnership
				|| (!VillageOreHistory.IsConfirmedVillageTile(x, y)
					&& !VillageOreHistory.IsConfirmedVillageWall(x, y)
					&& !VillageOreHistory.IsPlayerModifiedTileOrWall(x, y))))
		{
			return true;
		}

		return tile.WallType is WallID.BlueDungeonUnsafe or WallID.BlueDungeonSlabUnsafe or WallID.BlueDungeonTileUnsafe
			or WallID.GreenDungeonUnsafe or WallID.GreenDungeonSlabUnsafe or WallID.GreenDungeonTileUnsafe
			or WallID.PinkDungeonUnsafe or WallID.PinkDungeonSlabUnsafe or WallID.PinkDungeonTileUnsafe
			or WallID.LihzahrdBrickUnsafe or WallID.HiveUnsafe;
	}

	internal static bool IsProtectedStructureNear(Rectangle area, int margin = 6)
	{
		int left = Math.Max(4, area.Left - margin);
		int right = Math.Min(Main.maxTilesX - 5, area.Right + margin);
		int top = Math.Max(4, area.Top - margin);
		int bottom = Math.Min(Main.maxTilesY - 5, area.Bottom + margin);
		for (int x = left; x <= right; x++)
		{
			for (int y = top; y <= bottom; y++)
			{
				if (IsProtectedStructureTile(x, y, Main.tile[x, y]))
				{
					return true;
				}
			}
		}

		return false;
	}

	internal static bool IsOceanColumn(int x) => x < 380 || x > Main.maxTilesX - 380;

	internal static bool IsUnderworldRow(int y) => y >= Main.maxTilesY - 210;

	internal static bool IsGroundForBiome(Tile tile, VillageBiome biome)
	{
		if (!tile.HasUnactuatedTile)
		{
			return false;
		}

		ushort type = tile.TileType;
		return biome switch
		{
			VillageBiome.Forest => type is TileID.Grass or TileID.Dirt or TileID.GolfGrass,
			VillageBiome.Cave => type is TileID.Dirt or TileID.Stone or TileID.ClayBlock or TileID.Silt or TileID.Mud,
			VillageBiome.Desert => type is TileID.Sand or TileID.HardenedSand or TileID.Sandstone,
			VillageBiome.Oasis => type is TileID.Sand or TileID.HardenedSand or TileID.Grass,
			VillageBiome.Snow => type is TileID.SnowBlock or TileID.IceBlock,
			VillageBiome.Jungle => type is TileID.JungleGrass or TileID.Mud,
			VillageBiome.Ocean => type is TileID.Sand or TileID.HardenedSand or TileID.Coralstone,
			VillageBiome.Corruption => type is TileID.CorruptGrass or TileID.Ebonstone or TileID.Ebonsand or TileID.CorruptHardenedSand or TileID.CorruptIce,
			VillageBiome.Crimson => type is TileID.CrimsonGrass or TileID.Crimstone or TileID.Crimsand or TileID.CrimsonHardenedSand or TileID.FleshIce,
			VillageBiome.Hallow => type is TileID.HallowedGrass or TileID.Pearlstone or TileID.Pearlsand or TileID.HallowHardenedSand or TileID.HallowedIce,
			VillageBiome.Graveyard => type is TileID.Grass or TileID.Dirt or TileID.Stone or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass or TileID.SnowBlock or TileID.Sand,
			VillageBiome.UndergroundJungle => type is TileID.JungleGrass or TileID.Mud,
			VillageBiome.UndergroundSnow => type is TileID.SnowBlock or TileID.IceBlock or TileID.Slush,
			VillageBiome.UndergroundCorruption => type is TileID.Ebonstone or TileID.CorruptIce or TileID.CorruptSandstone or TileID.CorruptHardenedSand or TileID.CorruptGrass,
			VillageBiome.UndergroundCrimson => type is TileID.Crimstone or TileID.FleshIce or TileID.CrimsonSandstone or TileID.CrimsonHardenedSand or TileID.CrimsonGrass,
			VillageBiome.UndergroundHallow => type is TileID.Pearlstone or TileID.HallowedIce or TileID.HallowSandstone or TileID.HallowHardenedSand or TileID.HallowedGrass,
			VillageBiome.GlowingMushroom => type is TileID.MushroomGrass or TileID.Mud,
			VillageBiome.Granite => type is TileID.Granite or TileID.Stone,
			VillageBiome.Marble => type is TileID.Marble or TileID.Stone,
			VillageBiome.Underworld => type is TileID.Ash or TileID.AshGrass,
			_ => false,
		};
	}

	internal static bool IsConstructionGroundForBlueprint(Tile tile, HouseBlueprint blueprint)
	{
		if (IsGroundForBiome(tile, blueprint.Primary) || IsGroundForBiome(tile, blueprint.Accent))
		{
			return true;
		}

		if (!tile.HasUnactuatedTile)
		{
			return false;
		}

		ushort type = tile.TileType;
		return blueprint.Primary switch
		{
			VillageBiome.Forest => type is TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass,
			VillageBiome.Cave or VillageBiome.Granite or VillageBiome.Marble =>
				type is TileID.Ebonstone or TileID.Crimstone or TileID.Pearlstone,
			VillageBiome.Desert or VillageBiome.Ocean =>
				type is TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand
					or TileID.CorruptHardenedSand or TileID.CrimsonHardenedSand or TileID.HallowHardenedSand
					or TileID.CorruptSandstone or TileID.CrimsonSandstone or TileID.HallowSandstone,
			VillageBiome.Oasis =>
				type is TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass
					or TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand
					or TileID.CorruptHardenedSand or TileID.CrimsonHardenedSand or TileID.HallowHardenedSand
					or TileID.CorruptSandstone or TileID.CrimsonSandstone or TileID.HallowSandstone,
			VillageBiome.Snow or VillageBiome.UndergroundSnow =>
				type is TileID.CorruptIce or TileID.FleshIce or TileID.HallowedIce,
			VillageBiome.Jungle or VillageBiome.UndergroundJungle =>
				type is TileID.CorruptJungleGrass or TileID.CrimsonJungleGrass or TileID.MushroomGrass,
			VillageBiome.Graveyard =>
				type is TileID.Ebonstone or TileID.Crimstone or TileID.Pearlstone
					or TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand
					or TileID.CorruptHardenedSand or TileID.CrimsonHardenedSand or TileID.HallowHardenedSand
					or TileID.CorruptSandstone or TileID.CrimsonSandstone or TileID.HallowSandstone,
			_ => false,
		};
	}

	internal static bool IsConstructionBackgroundForBlueprint(Tile tile, HouseBlueprint blueprint)
	{
		if (IsBackgroundForBiome(tile, blueprint.Primary) || IsBackgroundForBiome(tile, blueprint.Accent))
		{
			return true;
		}

		if (blueprint.Primary is VillageBiome.Desert or VillageBiome.Oasis)
		{
			return tile.WallType is WallID.CorruptSandstone or WallID.CrimsonSandstone or WallID.HallowSandstone
				or WallID.CorruptHardenedSand or WallID.CrimsonHardenedSand or WallID.HallowHardenedSand;
		}

		return false;
	}

	internal static VillageBiome DetectPlotAccentBiome(Point origin, VillageBiome primaryBiome)
	{
		VillageLayer primaryLayer = Get(primaryBiome).Layer;
		VillageBiome localBiome = DetectBiomeAt(origin.X + ForestHouse.Width / 2, origin.Y + ForestHouse.Height - 1);
		if (localBiome != primaryBiome && Get(localBiome).Layer == primaryLayer)
		{
			return localBiome;
		}

		int corrupt = 0;
		int crimson = 0;
		int hallow = 0;
		int firstY = origin.Y + ForestHouse.Height;
		int endY = Math.Min(Main.maxTilesY - 8, firstY + ForestHouse.FoundationDepth);
		for (int x = origin.X; x < origin.X + ForestHouse.Width; x++)
		{
			if (!WorldGen.InWorld(x, firstY, 4))
			{
				continue;
			}

			for (int y = firstY; y < endY; y++)
			{
				Tile tile = Main.tile[x, y];
				if (!tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType])
				{
					continue;
				}

				switch (tile.TileType)
				{
					case TileID.CorruptGrass or TileID.Ebonstone or TileID.Ebonsand or TileID.CorruptHardenedSand
						or TileID.CorruptSandstone or TileID.CorruptIce or TileID.CorruptJungleGrass:
						corrupt++;
						break;
					case TileID.CrimsonGrass or TileID.Crimstone or TileID.Crimsand or TileID.CrimsonHardenedSand
						or TileID.CrimsonSandstone or TileID.FleshIce or TileID.CrimsonJungleGrass:
						crimson++;
						break;
					case TileID.HallowedGrass or TileID.Pearlstone or TileID.Pearlsand or TileID.HallowHardenedSand
						or TileID.HallowSandstone or TileID.HallowedIce:
						hallow++;
						break;
				}

				break;
			}
		}

		int threshold = ForestHouse.Width / 2;
		if (corrupt >= threshold)
		{
			VillageBiome spread = primaryLayer == VillageLayer.Underground ? VillageBiome.UndergroundCorruption : VillageBiome.Corruption;
			return Get(spread).Layer == primaryLayer ? spread : primaryBiome;
		}

		if (crimson >= threshold)
		{
			VillageBiome spread = primaryLayer == VillageLayer.Underground ? VillageBiome.UndergroundCrimson : VillageBiome.Crimson;
			return Get(spread).Layer == primaryLayer ? spread : primaryBiome;
		}

		if (hallow >= threshold)
		{
			VillageBiome spread = primaryLayer == VillageLayer.Underground ? VillageBiome.UndergroundHallow : VillageBiome.Hallow;
			return Get(spread).Layer == primaryLayer ? spread : primaryBiome;
		}

		return primaryBiome;
	}

	internal static bool IsBackgroundForBiome(Tile tile, VillageBiome biome)
	{
		if (tile.WallType == WallID.None)
		{
			return true;
		}

		VillageLayer layer = Get(biome).Layer;
		if (layer == VillageLayer.Surface)
		{
			// Allow natural desert/jungle/graveyard/snow surface backdrop walls only where appropriate.
			return biome switch
			{
				VillageBiome.Desert or VillageBiome.Oasis => tile.WallType is WallID.Sandstone or WallID.HardenedSand,
				VillageBiome.Jungle => tile.WallType is WallID.JungleUnsafe or WallID.JungleUnsafe1 or WallID.JungleUnsafe2 or WallID.JungleUnsafe3 or WallID.JungleUnsafe4 or WallID.MudUnsafe,
				_ => false,
			};
		}

		if (tile.WallColor != PaintID.None || tile.IsWallInvisible || tile.IsWallFullbright)
		{
			return false;
		}

		return IsNaturalUndergroundWall(tile.WallType);
	}

	internal static bool IsNaturalUndergroundWall(ushort wall) => wall is WallID.None
		or WallID.DirtUnsafe or WallID.DirtUnsafe1 or WallID.DirtUnsafe2 or WallID.DirtUnsafe3 or WallID.DirtUnsafe4
		or WallID.CaveUnsafe or WallID.Cave2Unsafe or WallID.Cave3Unsafe or WallID.Cave4Unsafe
		or WallID.Cave5Unsafe or WallID.Cave6Unsafe or WallID.Cave7Unsafe or WallID.Cave8Unsafe
		or WallID.GrassUnsafe or WallID.RocksUnsafe1 or WallID.RocksUnsafe2 or WallID.RocksUnsafe3 or WallID.RocksUnsafe4
		or WallID.SnowWallUnsafe or WallID.IceUnsafe
		or WallID.JungleUnsafe or WallID.JungleUnsafe1 or WallID.JungleUnsafe2 or WallID.JungleUnsafe3 or WallID.JungleUnsafe4 or WallID.MudUnsafe
		or WallID.MushroomUnsafe or WallID.GraniteUnsafe or WallID.MarbleUnsafe
		or WallID.Sandstone or WallID.HardenedSand
		or WallID.CorruptSandstone or WallID.CrimsonSandstone or WallID.HallowSandstone
		or WallID.CorruptHardenedSand or WallID.CrimsonHardenedSand or WallID.HallowHardenedSand
		or WallID.EbonstoneUnsafe or WallID.CrimstoneUnsafe or WallID.PearlstoneBrickUnsafe
		or WallID.CorruptionUnsafe1 or WallID.CorruptionUnsafe2 or WallID.CorruptionUnsafe3 or WallID.CorruptionUnsafe4
		or WallID.CrimsonUnsafe1 or WallID.CrimsonUnsafe2 or WallID.CrimsonUnsafe3 or WallID.CrimsonUnsafe4
		or WallID.HallowUnsafe1 or WallID.HallowUnsafe2 or WallID.HallowUnsafe3 or WallID.HallowUnsafe4
		or WallID.ObsidianBackUnsafe or WallID.HellstoneBrickUnsafe;

	internal static VillageBiome DetectBiomeAt(int centerX, int centerY)
	{
		if (IsUnderworldRow(centerY))
		{
			return VillageBiome.Underworld;
		}

		bool underground = centerY > (int)Main.worldSurface + 6;
		int corrupt = 0;
		int crimson = 0;
		int hallow = 0;
		int snow = 0;
		int jungle = 0;
		int desert = 0;
		int mushroom = 0;
		int granite = 0;
		int marble = 0;
		int tombstones = 0;
		int water = 0;

		int minX = Math.Clamp(centerX - 18, 10, Main.maxTilesX - 11);
		int maxX = Math.Clamp(centerX + 18, 10, Main.maxTilesX - 11);
		int minY = Math.Clamp(centerY - 12, 10, Main.maxTilesY - 11);
		int maxY = Math.Clamp(centerY + 14, 10, Main.maxTilesY - 11);

		for (int x = minX; x <= maxX; x += 2)
		{
			for (int y = minY; y <= maxY; y += 2)
			{
				Tile tile = Main.tile[x, y];
				if (tile.LiquidAmount > 32 && tile.LiquidType == LiquidID.Water)
				{
					water++;
				}

				if (tile.WallType == WallID.GraniteUnsafe)
				{
					granite += 2;
				}
				else if (tile.WallType == WallID.MarbleUnsafe)
				{
					marble += 2;
				}
				else if (tile.WallType == WallID.MushroomUnsafe)
				{
					mushroom += 2;
				}

				if (!tile.HasTile)
				{
					continue;
				}

				switch (tile.TileType)
				{
					case TileID.Tombstones:
						tombstones++;
						break;
					case TileID.CorruptGrass or TileID.Ebonstone or TileID.Ebonsand or TileID.CorruptHardenedSand or TileID.CorruptSandstone or TileID.CorruptIce:
						corrupt++;
						break;
					case TileID.CrimsonGrass or TileID.Crimstone or TileID.Crimsand or TileID.CrimsonHardenedSand or TileID.CrimsonSandstone or TileID.FleshIce:
						crimson++;
						break;
					case TileID.HallowedGrass or TileID.Pearlstone or TileID.Pearlsand or TileID.HallowHardenedSand or TileID.HallowSandstone or TileID.HallowedIce:
						hallow++;
						break;
					case TileID.SnowBlock or TileID.IceBlock or TileID.Slush:
						snow++;
						break;
					case TileID.JungleGrass:
						jungle += 2;
						break;
					case TileID.MushroomGrass:
						mushroom += 3;
						break;
					case TileID.Granite:
						granite += 2;
						break;
					case TileID.Marble:
						marble += 2;
						break;
					case TileID.Sand or TileID.HardenedSand or TileID.Sandstone:
						desert++;
						break;
				}
			}
		}

		if (!underground)
		{
			if (tombstones >= 3)
			{
				return VillageBiome.Graveyard;
			}

			if (IsOceanColumn(centerX) && desert >= 4)
			{
				return VillageBiome.Ocean;
			}

			if (corrupt >= 10)
			{
				return VillageBiome.Corruption;
			}

			if (crimson >= 10)
			{
				return VillageBiome.Crimson;
			}

			if (hallow >= 10)
			{
				return VillageBiome.Hallow;
			}

			if (jungle >= 8)
			{
				return VillageBiome.Jungle;
			}

			if (snow >= 12)
			{
				return VillageBiome.Snow;
			}

			if (desert >= 12)
			{
				return water >= 4 ? VillageBiome.Oasis : VillageBiome.Desert;
			}

			return VillageBiome.Forest;
		}

		if (mushroom >= 8)
		{
			return VillageBiome.GlowingMushroom;
		}

		if (granite >= 10)
		{
			return VillageBiome.Granite;
		}

		if (marble >= 10)
		{
			return VillageBiome.Marble;
		}

		if (corrupt >= 10)
		{
			return VillageBiome.UndergroundCorruption;
		}

		if (crimson >= 10)
		{
			return VillageBiome.UndergroundCrimson;
		}

		if (hallow >= 10)
		{
			return VillageBiome.UndergroundHallow;
		}

		if (jungle >= 10)
		{
			return VillageBiome.UndergroundJungle;
		}

		if (snow >= 12)
		{
			return VillageBiome.UndergroundSnow;
		}

		return VillageBiome.Cave;
	}
}
