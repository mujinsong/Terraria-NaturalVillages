using NaturalVillages.Common.Players;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Content.Items;

public sealed class RaiderMark : ModItem
{
	public override void SetDefaults()
	{
		Item.width = 32;
		Item.height = 32;
		Item.maxStack = 1;
		Item.rare = ItemRarityID.Orange;
		Item.value = Item.sellPrice(silver: 5);
	}

	public override void UpdateInventory(Player player)
	{
		if (player.TryGetModPlayer(out VillagePlayer? villagePlayer) && villagePlayer is not null)
		{
			villagePlayer.HasRaiderMark = true;
		}
	}

	public override void AddRecipes()
	{
		CreateRecipe()
			.AddRecipeGroup(RecipeGroupID.Wood, 10)
			.AddIngredient(ItemID.StoneBlock, 10)
			.AddIngredient(ItemID.Torch, 3)
			.AddTile(TileID.WorkBenches)
			.Register();
	}
}
