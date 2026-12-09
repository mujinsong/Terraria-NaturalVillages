using System;
using System.IO;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Systems;
using NaturalVillages.Content.NPCs;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Content.Projectiles;

public sealed class ResidentArrow : ModProjectile
{
	internal const float ModeMonster = 0f;
	internal const float ModeHostilePlayer = 1f;
	internal const float ModeHostileVillage = 2f;

	internal int TargetVillageId;

	public override string Texture => $"Terraria/Images/Projectile_{ProjectileID.WoodenArrowFriendly}";

	internal static int Spawn(IEntitySource source, Vector2 position, Vector2 velocity, int damage, float knockback,
		int shooterVillageId, float mode, RangedWeaponStyle style, int targetVillageId = 0)
	{
		int idx = Projectile.NewProjectile(source, position, velocity, ModContent.ProjectileType<ResidentArrow>(),
			damage, knockback, Main.myPlayer, ai0: shooterVillageId, ai1: mode, ai2: (float)style);
		if (idx >= 0 && idx < Main.maxProjectiles && Main.projectile[idx].ModProjectile is ResidentArrow arrow
			&& targetVillageId > 0)
		{
			arrow.TargetVillageId = targetVillageId;
			Main.projectile[idx].netUpdate = true;
		}

		return idx;
	}

	public override void SetDefaults()
	{
		Projectile.width = 10;
		Projectile.height = 10;
		Projectile.friendly = true;
		Projectile.npcProj = true;
		Projectile.hostile = false;
		Projectile.tileCollide = true;
		Projectile.penetrate = 1;
		Projectile.timeLeft = 65;
	}

	public override void OnSpawn(IEntitySource source)
	{
		ApplyTargetingMode();
	}

	public override void AI()
	{
		ApplyTargetingMode();
		Projectile.rotation = MathF.Atan2(Projectile.velocity.Y, Projectile.velocity.X) + MathHelper.PiOver2;
		if (Main.netMode != NetmodeID.Server && Projectile.ai[2] == (float)RangedWeaponStyle.Firearm && Main.rand.NextBool(2))
		{
			int dust = Dust.NewDust(Projectile.position, Projectile.width, Projectile.height, DustID.Torch, Scale: 0.75f);
			Main.dust[dust].noGravity = true;
			Main.dust[dust].velocity *= 0.2f;
		}
	}

	private void ApplyTargetingMode()
	{
		if (Projectile.ai[1] == ModeHostilePlayer)
		{
			Projectile.hostile = true;
			Projectile.friendly = false;
		}
		else
		{
			Projectile.hostile = false;
			Projectile.friendly = true;
		}
	}

	public override void SendExtraAI(BinaryWriter writer)
	{
		writer.Write(TargetVillageId);
	}

	public override void ReceiveExtraAI(BinaryReader reader)
	{
		TargetVillageId = reader.ReadInt32();
	}

	public override bool? CanHitNPC(NPC target)
	{
		if (Projectile.ai[1] == ModeHostilePlayer)
		{
			return false;
		}

		if (Projectile.ai[1] == ModeHostileVillage)
		{
			int shooterVillage = (int)Projectile.ai[0];
			if (target.ModNPC is VillageResident other && !other.IsWild && shooterVillage > 0 && other.VillageId > 0
				&& other.VillageId != shooterVillage
				&& (VillageSystem.AreVillagesHostile(shooterVillage, other.VillageId)
					|| other.PersonalHostileVillageId == shooterVillage
					|| TargetVillageId == other.VillageId))
			{
				return true;
			}

			return false;
		}

		return target.CanBeChasedBy(Projectile) && !target.CountsAsACritter
			&& (target.type < NPCID.None || target.type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[target.type])
				? null : false;
	}

	public override bool CanHitPlayer(Player target) =>
		Projectile.ai[1] == ModeHostilePlayer && VillageSystem.IsHostileToPlayer((int)Projectile.ai[0], target);

	public override bool CanHitPvp(Player target) => false;
}
