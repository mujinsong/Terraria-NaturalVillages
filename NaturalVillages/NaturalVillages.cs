using System.IO;
using NaturalVillages.Common.Systems;
using Terraria.ModLoader;

namespace NaturalVillages;

public sealed class NaturalVillages : Mod
{
	public override void HandlePacket(BinaryReader reader, int whoAmI)
	{
		VillageSystem.HandlePacket(reader, whoAmI);
	}
}
