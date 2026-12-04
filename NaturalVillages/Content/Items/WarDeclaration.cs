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
	public int RecordedWorldId;
	public string RecordedWorldUid = string.Empty;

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
			tag["RecordedWorldId"] = RecordedWorldId;
			if (!string.IsNullOrEmpty(RecordedWorldUid))
			{
				tag["RecordedWorldUid"] = RecordedWorldUid;
			}
		}
	}

	public override void LoadData(TagCompound tag)
	{
		RecordedVillageId = tag.ContainsKey("RecordedVillageId") ? tag.GetInt("RecordedVillageId") : 0;
		int biomeValue = tag.ContainsKey("RecordedVillageBiome") ? tag.GetInt("RecordedVillageBiome") : 0;
		RecordedVillageBiome = System.Enum.IsDefined((VillageBiome)biomeValue) ? (VillageBiome)biomeValue : VillageBiome.Forest;
		RecordedWorldId = tag.ContainsKey("RecordedWorldId") ? tag.GetInt("RecordedWorldId") : 0;
		RecordedWorldUid = tag.ContainsKey("RecordedWorldUid") ? tag.GetString("RecordedWorldUid") : string.Empty;
	}

	public override void NetSend(BinaryWriter writer)
	{
		writer.Write(RecordedVillageId);
		writer.Write((byte)RecordedVillageBiome);
		writer.Write(RecordedWorldId);
		writer.Write(RecordedWorldUid ?? string.Empty);
	}

	public override void NetReceive(BinaryReader reader)
	{
		RecordedVillageId = reader.ReadInt32();
		int biomeValue = reader.ReadByte();
		RecordedVillageBiome = System.Enum.IsDefined((VillageBiome)biomeValue) ? (VillageBiome)biomeValue : VillageBiome.Forest;
		RecordedWorldId = reader.ReadInt32();
		RecordedWorldUid = reader.ReadString();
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
			if (!VillageSystem.IsVillageActiveForDiplomacy(resident.VillageId, out VillageBiome primaryBiome))
			{
				NotifyInvalid(player);
				return true;
			}

			RecordedVillageId = resident.VillageId;
			RecordedVillageBiome = primaryBiome;
			RecordedWorldId = Main.worldID;
			RecordedWorldUid = VillageSystem.GetCurrentWorldUid();
			if (Main.netMode == NetmodeID.MultiplayerClient && player.whoAmI == Main.myPlayer)
			{
				NetMessage.SendData(MessageID.SyncEquipment, -1, -1, null, player.whoAmI, player.selectedItem);
			}

			if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
			{
				string villageName = VillageSystem.GetVillageDisplayName(RecordedVillageId, RecordedVillageBiome);
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationRecorded", villageName), 255, 220, 110);
			}

			return true;
		}

		bool missingWorldBinding = RecordedWorldId <= 0 || string.IsNullOrWhiteSpace(RecordedWorldUid);
		if (resident.VillageId == RecordedVillageId)
		{
			if (missingWorldBinding)
			{
				if (!VillageSystem.IsVillageActiveForDiplomacy(resident.VillageId, out VillageBiome activeBiome)
					|| activeBiome != RecordedVillageBiome)
				{
					NotifyInvalid(player);
					return true;
				}

				RecordedWorldId = Main.worldID;
				RecordedWorldUid = VillageSystem.GetCurrentWorldUid();
				if (Main.netMode == NetmodeID.MultiplayerClient && player.whoAmI == Main.myPlayer)
				{
					NetMessage.SendData(MessageID.SyncEquipment, -1, -1, null, player.whoAmI, player.selectedItem);
				}

				if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
				{
					string villageName = VillageSystem.GetVillageDisplayName(RecordedVillageId, RecordedVillageBiome);
					Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationRecorded", villageName), 255, 220, 110);
				}

				return true;
			}

			if (RecordedWorldId != Main.worldID || RecordedWorldUid != VillageSystem.GetCurrentWorldUid())
			{
				NotifyInvalid(player);
				return true;
			}

			if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
			{
				Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationSameVillage"), 255, 220, 110);
			}

			return true;
		}

		if (missingWorldBinding || RecordedWorldId != Main.worldID || RecordedWorldUid != VillageSystem.GetCurrentWorldUid())
		{
			NotifyInvalid(player);
			return true;
		}

		int targetVillageId = resident.VillageId;
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			if (!VillageSystem.IsVillageActiveForDiplomacy(RecordedVillageId, out _)
				|| !VillageSystem.IsVillageActiveForDiplomacy(targetVillageId, out _)
				|| VillageSystem.AreVillagesHostile(RecordedVillageId, targetVillageId))
			{
				NotifyInvalid(player);
				return true;
			}

			if (player.whoAmI == Main.myPlayer)
			{
				VillageSystem.RequestDeclareVillageWar(player.selectedItem, RecordedVillageId, targetVillageId,
					RecordedWorldId, RecordedWorldUid);
			}

			return true;
		}

		if (!VillageSystem.DeclareVillageWar(RecordedVillageId, targetVillageId, RecordedWorldId, RecordedWorldUid, player))
		{
			NotifyInvalid(player);
			return true;
		}

		Item.TurnToAir();
		return true;
	}

	private static void NotifyInvalid(Player player)
	{
		if (Main.netMode != NetmodeID.Server && player.whoAmI == Main.myPlayer)
		{
			Main.NewText(Language.GetTextValue("Mods.NaturalVillages.Messages.WarDeclarationInvalid"), 255, 220, 110);
		}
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
