using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NaturalVillages.Content.NPCs;
using NaturalVillages.Content.Tiles;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Localization;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;

namespace NaturalVillages.Common.Systems;

public sealed class VillageMapLayer : ModMapLayer
{
	private Asset<Texture2D>? bannerTextureAsset;
	private Asset<Texture2D>? residentTextureAsset;
	private Asset<Texture2D>? wildTextureAsset;
	private readonly Dictionary<(int VillageId, int HouseholdId), (Vector2 Center, VillageBiome Style, ResidentRole Role)> livePositions = [];
	private readonly HashSet<(int VillageId, int HouseholdId)> drawnKeys = [];
	private readonly List<(Vector2 Center, string FullName, VillageBiome Style)> liveWildNpcs = [];

	public override void Unload()
	{
		bannerTextureAsset = null;
		residentTextureAsset = null;
		wildTextureAsset = null;
		livePositions.Clear();
		drawnKeys.Clear();
		liveWildNpcs.Clear();
	}

	public override void Draw(ref MapOverlayDrawContext context, ref string text)
	{
		VillageSystem.GetMapSnapshot(out IReadOnlyList<VillageSystem.MapVillagePin> villagePins,
			out IReadOnlyList<VillageSystem.MapResidentPin> residentPins);

		Texture2D bannerTex = (bannerTextureAsset ??= ModContent.Request<Texture2D>("NaturalVillages/Content/Tiles/VillageBanner")).Value;
		foreach (VillageSystem.MapVillagePin pin in villagePins)
		{
			var frame = new SpriteFrame((byte)VillageBiomeCatalog.Count, 1, (byte)VillageBanner.StyleForBiome(pin.Biome), 0)
			{
				PaddingX = 2,
				PaddingY = 0,
			};
			if (context.Draw(bannerTex, pin.WorldCenter / 16f, Color.White, frame, 0.55f, 0.72f, Alignment.Center).IsMouseOver)
			{
				text = $"{VillageSystem.GetVillageDisplayName(pin.Id, pin.Biome)} ({pin.Occupied})";
			}
		}

		// Collect live loaded residents and wild migrants in one ActiveNPCs pass so map icons track smoothly.
		livePositions.Clear();
		drawnKeys.Clear();
		liveWildNpcs.Clear();
		foreach (NPC npc in Main.ActiveNPCs)
		{
			if (npc.ModNPC is VillageResident live && live.VillageId > 0 && live.HouseholdId > 0 && !live.IsWild)
			{
				livePositions[(live.VillageId, live.HouseholdId)] = (npc.Center, live.ResidentStyle, live.Role);
			}
			else if (npc.ModNPC is WildResident wild)
			{
				liveWildNpcs.Add((npc.Center, npc.FullName, wild.ResidentStyle));
			}
		}

		Texture2D residentTex = (residentTextureAsset ??= ModContent.Request<Texture2D>("NaturalVillages/Content/NPCs/VillageResident")).Value;
		var residentFrame = new SpriteFrame(1, 4, 0, 0)
		{
			PaddingX = 0,
			PaddingY = 0,
		};
		foreach (VillageSystem.MapResidentPin pin in residentPins)
		{
			var key = (pin.VillageId, pin.HouseholdId);
			drawnKeys.Add(key);
			Vector2 center = pin.WorldCenter;
			VillageBiome style = pin.Biome;
			ResidentRole role = pin.Role;
			if (livePositions.TryGetValue(key, out var liveInfo))
			{
				center = liveInfo.Center;
				style = liveInfo.Style;
				role = liveInfo.Role;
			}

			Color tint = VillageResident.GetMapTint(style, role);
			if (context.Draw(residentTex, center / 16f, tint, residentFrame, 0.45f, 0.62f, Alignment.Center).IsMouseOver)
			{
				text = FormatResidentHover(pin.VillageId, style, role);
			}
		}

		foreach (var kvp in livePositions)
		{
			if (!drawnKeys.Add(kvp.Key))
			{
				continue;
			}

			Color tint = VillageResident.GetMapTint(kvp.Value.Style, kvp.Value.Role);
			if (context.Draw(residentTex, kvp.Value.Center / 16f, tint, residentFrame, 0.45f, 0.62f, Alignment.Center).IsMouseOver)
			{
				text = FormatResidentHover(kvp.Key.VillageId, kvp.Value.Style, kvp.Value.Role);
			}
		}

		if (liveWildNpcs.Count == 0)
		{
			return;
		}

		Texture2D wildTex = (wildTextureAsset ??= ModContent.Request<Texture2D>("NaturalVillages/Content/NPCs/WildResident")).Value;
		var wildFrame = new SpriteFrame(1, 4, 0, 0)
		{
			PaddingX = 0,
			PaddingY = 0,
		};
		for (int i = 0; i < liveWildNpcs.Count; i++)
		{
			var wild = liveWildNpcs[i];
			Color tint = VillageBiomeCatalog.Get(wild.Style).OutfitTint;
			if (context.Draw(wildTex, wild.Center / 16f, tint, wildFrame, 0.45f, 0.62f, Alignment.Center).IsMouseOver)
			{
				text = $"{wild.FullName} ({Language.GetTextValue($"Mods.NaturalVillages.Biomes.{wild.Style}")})";
			}
		}
	}

	private static string FormatResidentHover(int villageId, VillageBiome biome, ResidentRole role)
	{
		string roleLabel = role == ResidentRole.Ordinary
			? Language.GetTextValue("Mods.NaturalVillages.NPCs.VillageResident.DisplayName")
			: Language.GetTextValue($"Mods.NaturalVillages.NPCs.VillageResident.Roles.{role}");
		return $"{VillageSystem.GetVillageDisplayName(villageId, biome)} - {roleLabel}";
	}
}
