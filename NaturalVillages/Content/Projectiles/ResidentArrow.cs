using System;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Systems;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Content.Projectiles;

public sealed class ResidentArrow : ModProjectile
{
	public override string Texture => $"Terraria/Images/Projectile_{ProjectileID.WoodenArrowFriendly}";

	public override void SetDefaults()
	{
		Projectile.width = 10;
		Projectile.height = 10;
		Projectile.friendly = true;
		Projectile.npcProj = true;
		Projectile.hostile = false;
		Projectile.tileCollide = true;
		Projectile.penetrate = 1;
		Projectile.timeLeft = 55;
	}

	public override void OnSpawn(IEntitySource source)
	{
		ApplyTargetingMode();
	}

	public override void AI()
	{
		ApplyTargetingMode();
		Projectile.rotation = MathF.Atan2(Projectile.velocity.Y, Projectile.velocity.X) + MathHelper.PiOver2;
	}

	private void ApplyTargetingMode()
	{
		if (Projectile.ai[1] == 1f)
		{
			Projectile.hostile = true;
			Projectile.friendly = false;
		}
	}

	public override bool? CanHitNPC(NPC target)
	{
		if (Projectile.ai[1] == 1f)
		{
			return false;
		}

		return target.CanBeChasedBy(Projectile) && !target.CountsAsACritter
			&& (target.type < NPCID.None || target.type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[target.type])
				? null : false;
	}

	public override bool CanHitPlayer(Player target) =>
		Projectile.ai[1] == 1f && VillageSystem.IsHostileToPlayer((int)Projectile.ai[0], target);

	public override bool CanHitPvp(Player target) => false;
}
