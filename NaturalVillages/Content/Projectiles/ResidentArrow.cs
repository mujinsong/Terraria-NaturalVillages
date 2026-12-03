using System;
using Microsoft.Xna.Framework;
using Terraria;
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

	public override void AI()
	{
		Projectile.rotation = MathF.Atan2(Projectile.velocity.Y, Projectile.velocity.X) + MathHelper.PiOver2;
	}

	public override bool? CanHitNPC(NPC target) =>
		target.CanBeChasedBy(Projectile) && !target.CountsAsACritter
		&& (target.type < NPCID.None || target.type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[target.type])
			? null : false;
	public override bool CanHitPlayer(Player target) => false;
	public override bool CanHitPvp(Player target) => false;
}
