using NaturalVillages.Common.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Content.Items;

public sealed class RevengeHorn : ModItem
{
	public override void SetDefaults()
	{
		Item.width = 32;
		Item.height = 32;
		Item.maxStack = 99;
		Item.consumable = true;
		Item.useTime = 35;
		Item.useAnimation = 35;
		Item.useStyle = ItemUseStyleID.HoldUp;
		Item.UseSound = SoundID.Roar;
		Item.rare = ItemRarityID.LightRed;
		Item.value = Item.sellPrice(silver: 25);
	}

	public override bool CanUseItem(Player player) =>
		!VillageSystem.IsNextDawnRevengeDayScheduled() && !VillageSystem.HasPendingClientHornRequest();

	public override bool ConsumeItem(Player player) => false;

	public override bool? UseItem(Player player)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			if (VillageSystem.IsNextDawnRevengeDayScheduled())
			{
				return false;
			}

			if (player.whoAmI == Main.myPlayer)
			{
				VillageSystem.RequestScheduleRevengeDay(player.selectedItem);
			}

			return true;
		}

		if (!VillageSystem.ScheduleRevengeDay(player))
		{
			return false;
		}

		VillageSystem.ConsumeOneItem(Item);
		return true;
	}

	public override void AddRecipes()
	{
		CreateRecipe()
			.AddRecipeGroup(RecipeGroupID.Wood, 8)
			.AddRecipeGroup(RecipeGroupID.IronBar, 6)
			.AddIngredient(ItemID.Torch, 3)
			.AddTile(TileID.Anvils)
			.Register();
	}
}
