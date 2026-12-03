using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Systems;
using NaturalVillages.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace NaturalVillages.Content.Items;

public sealed class WarDeclaration : ModItem
{
	private const float InteractRange = 12f * 16f;

	public int RecordedVillageId;
	public VillageBiome RecordedVillageBiome;

	public override void SetDefaults()
	{
		Item.width = 32;
		Item.height = 32;
		Item.maxStack = 1;
		Item.consumable = false;
		Item.useTime = 24;
		Item.useAnimation = 24;
		Item.useStyle = ItemUseStyleID.HoldUp;
		Item.UseSound = SoundID.Item1;
		Item.rare = ItemRarityID.Orange;
		Item.value = Item.sellPrice(silver: 10);
	}

	public override void SaveData(TagCompound tag)
	{
		if (RecordedVillageId > 0)
		{
			tag["RecordedVillageId"] = RecordedVillageId;
			tag["RecordedVillageBiome"] = (int)RecordedVillageBiome;
		}
	}

	public override void LoadData(TagCompound tag)
	{
		RecordedVillageId = tag.ContainsKey("RecordedVillageId") ? tag.GetInt("RecordedVillageId") : 0;
		int biomeValue = tag.ContainsKey("RecordedVillageBiome") ? tag.GetInt("RecordedVillageBiome") : 0;
		RecordedVillageBiome = System.Enum.IsDefined((VillageBiome)biomeValue) ? (VillageBiome)biomeValue : VillageBiome.Forest;
	}

	public override void NetSend(BinaryWriter writer)
	{
		writer.Write(RecordedVillageId);
		writer.Write((byte)RecordedVillageBiome);
	}

	public override void NetReceive(BinaryReader reader)
	{
		RecordedVillageId = reader.ReadInt32();
		int biomeValue = reader.ReadByte();
		RecordedVillageBiome = System.Enum.IsDefined((VillageBiome)biomeValue) ? (VillageBiome)biomeValue : VillageBiome.Forest;
	}

	public override void ModifyTooltips(List<TooltipLine> tooltips)
	{
		if (RecordedVillageId > 0)
		{
			string villageName = VillageSystem.GetVillageDisplayName(RecordedVillageId, RecordedVillageBiome);
			tooltips.Add(new TooltipLine(Mod, "RecordedVillage",
				Language.GetTextValue("Mods.NaturalVillages.Items.WarDeclaration.RecordedTooltip", villageName))
			{
				OverrideColor = new Color(255, 196, 110),
			});
		}
	}

	public override bool? UseItem(Player player)
	{
		VillageResident? resident = FindNearbyResident(player);
		if (resident is null || resident.VillageId <= 0)
		{
			if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
			{
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationNoResident"), 255, 220, 110);
			}

			return true;
		}

		if (RecordedVillageId <= 0)
		{
			RecordedVillageId = resident.VillageId;
			RecordedVillageBiome = resident.ResidentStyle;
			if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
			{
				string villageName = VillageSystem.GetVillageDisplayName(RecordedVillageId, RecordedVillageBiome);
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationRecorded", villageName), 255, 220, 110);
			}

			return true;
		}

		if (resident.VillageId == RecordedVillageId)
		{
			if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
			{
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationSameVillage"), 255, 220, 110);
			}

			return true;
		}

		int targetVillageId = resident.VillageId;
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			if (player.whoAmI == Main.myPlayer)
			{
				VillageSystem.RequestDeclareVillageWar(RecordedVillageId, targetVillageId);
			}
		}
		else
		{
			VillageSystem.DeclareVillageWar(RecordedVillageId, targetVillageId, player);
		}

		Item.TurnToAir();
		return true;
	}

	private static VillageResident? FindNearbyResident(Player player)
	{
		VillageResident? closest = null;
		float bestDistance = InteractRange * InteractRange;
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (npc.ModNPC is not VillageResident resident || resident.VillageId <= 0 || resident.IsWild)
			{
				continue;
			}

			float distance = Vector2.DistanceSquared(player.Center, npc.Center);
			if (distance <= bestDistance)
			{
				bestDistance = distance;
				closest = resident;
			}
		}

		return closest;
	}

	public override void AddRecipes()
	{
		CreateRecipe()
			.AddRecipeGroup(RecipeGroupID.Wood, 5)
			.AddIngredient(ItemID.Cobweb, 10)
			.AddIngredient(ItemID.Torch, 3)
			.AddTile(TileID.WorkBenches)
			.Register();
	}
}
