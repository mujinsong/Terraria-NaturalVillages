using NaturalVillages.Common.Systems;
using NaturalVillages.Content.Items;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Common.Players;

public sealed class VillagePlayer : ModPlayer
{
	internal bool HasRaiderMark;
	internal int BannerHintCooldown;

	internal static bool CanHostileVillagers(Player player)
	{
		if (player.TryGetModPlayer(out VillagePlayer? villagePlayer) && villagePlayer is not null && villagePlayer.HasRaiderMark)
		{
			return true;
		}

		return player.HasItem(ModContent.ItemType<RaiderMark>())
			|| player.HasItem(ItemID.Flymeal);
	}

	public override void ResetEffects()
	{
		HasRaiderMark = false;
	}

	public override void PostUpdate()
	{
		if (BannerHintCooldown > 0)
		{
			BannerHintCooldown--;
		}
	}

	public override void OnEnterWorld()
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			VillageSystem.RequestHostilitySync();
		}
	}
}
