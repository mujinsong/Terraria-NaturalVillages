using System;
using Microsoft.Xna.Framework;
using NaturalVillages.Content.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Common.Systems;

public sealed class VillageRaidGlobalNPC : GlobalNPC
{
	private const float MonsterRaidSearchRange = 48f * 16f;
	private const float PlayerCloserYieldRange = 14f * 16f;
	private const int VillageZoneRangeTiles = 56;

	private Vector2? cachedRaidTarget;
	private int raidScanCooldown;

	public override bool InstancePerEntity => true;

	internal static bool CanMonsterDamageResident(NPC npc)
	{
		if (!npc.active || npc.friendly || npc.townNPC || npc.CountsAsACritter || npc.boss
			|| (npc.type >= NPCID.None && npc.type < NPCID.Sets.ShouldBeCountedAsBoss.Length && NPCID.Sets.ShouldBeCountedAsBoss[npc.type]))
		{
			return false;
		}

		return npc.damage > 0 && !npc.dontTakeDamage && !npc.immortal && npc.lifeMax > 5
			&& npc.ModNPC is not VillageResident && npc.ModNPC is not WildResident;
	}

	internal static bool IsBossNearby(Vector2 position, float radius = 120f * 16f)
	{
		float radiusSq = radius * radius;
		foreach (NPC other in Main.ActiveNPCs)
		{
			bool isBoss = other.boss
				|| (other.type >= NPCID.None && other.type < NPCID.Sets.ShouldBeCountedAsBoss.Length && NPCID.Sets.ShouldBeCountedAsBoss[other.type]);
			if (isBoss && Vector2.DistanceSquared(other.Center, position) <= radiusSq)
			{
				return true;
			}
		}

		return false;
	}

	public override void PostAI(NPC npc)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient || !CanMonsterDamageResident(npc))
		{
			return;
		}

		if (VillageSystem.HasAnyActiveResidentNpc)
		{
			ApplyContactDamageToResidents(npc);
		}

		if (npc.realLife >= 0 && npc.realLife != npc.whoAmI)
		{
			return;
		}

		if (--raidScanCooldown <= 0)
		{
			raidScanCooldown = 10 + (npc.whoAmI & 3);
			cachedRaidTarget = FindRaidTarget(npc);
		}

		if (cachedRaidTarget is Vector2 targetPos)
		{
			SteerTowardTarget(npc, targetPos);
		}
	}

	private static void ApplyContactDamageToResidents(NPC monster)
	{
		int damage = Math.Clamp(monster.damage / 2, 6, 35);
		foreach (NPC other in Main.ActiveNPCs)
		{
			if (!monster.Hitbox.Intersects(other.Hitbox))
			{
				continue;
			}

			int hitDirection = other.Center.X >= monster.Center.X ? 1 : -1;
			if (other.ModNPC is VillageResident resident && resident.TryTakeMonsterContactHit(monster))
			{
				other.SimpleStrikeNPC(damage, hitDirection, knockBack: 2.5f, noPlayerInteraction: true);
			}
			else if (other.ModNPC is WildResident wild && wild.TryTakeMonsterContactHit(monster))
			{
				other.SimpleStrikeNPC(damage, hitDirection, knockBack: 2.5f, noPlayerInteraction: true);
			}
		}
	}

	private static Vector2? FindRaidTarget(NPC monster)
	{
		float closestPlayerDistSq = float.PositiveInfinity;
		foreach (Player player in Main.ActivePlayers)
		{
			if (player.dead || player.ghost)
			{
				continue;
			}

			float dSq = Vector2.DistanceSquared(monster.Center, player.Center);
			if (dSq < closestPlayerDistSq)
			{
				closestPlayerDistSq = dSq;
			}
		}

		float closestResidentDistSq = MonsterRaidSearchRange * MonsterRaidSearchRange;
		Vector2? nearestResidentPos = null;
		if (VillageSystem.HasAnyActiveResidentNpc)
		{
			foreach (NPC other in Main.ActiveNPCs)
			{
				if (other.ModNPC is not VillageResident)
				{
					continue;
				}

				float dSq = Vector2.DistanceSquared(monster.Center, other.Center);
				if (dSq < closestResidentDistSq)
				{
					closestResidentDistSq = dSq;
					nearestResidentPos = other.Center;
				}
			}
		}

		if (closestPlayerDistSq < PlayerCloserYieldRange * PlayerCloserYieldRange
			&& closestPlayerDistSq <= closestResidentDistSq)
		{
			return null;
		}

		if (nearestResidentPos.HasValue)
		{
			return nearestResidentPos;
		}

		if (closestPlayerDistSq < PlayerCloserYieldRange * PlayerCloserYieldRange)
		{
			return null;
		}

		if (VillageSystem.TryGetNearestLivingVillageCenter(monster.Center, VillageZoneRangeTiles, out Vector2 villageCenter))
		{
			return villageCenter;
		}

		return null;
	}

	private static void SteerTowardTarget(NPC monster, Vector2 targetPos)
	{
		Vector2 toTarget = targetPos - monster.Center;
		if (toTarget.LengthSquared() < 16f * 16f)
		{
			return;
		}

		if (monster.noGravity)
		{
			float airSpeed = Math.Clamp(monster.velocity.Length(), 1.6f, 3.2f);
			Vector2 desiredAir = Vector2.Normalize(toTarget) * airSpeed;
			monster.velocity = Vector2.Lerp(monster.velocity, desiredAir, 0.14f);
			if (Math.Abs(toTarget.X) > 4f)
			{
				monster.direction = toTarget.X >= 0f ? 1 : -1;
				monster.spriteDirection = monster.direction;
			}

			return;
		}

		if (Math.Abs(toTarget.X) < 10f || Math.Abs(monster.velocity.X) > 3.5f)
		{
			return;
		}

		int dir = toTarget.X >= 0f ? 1 : -1;
		monster.direction = dir;
		monster.spriteDirection = dir;

		if (monster.aiStyle == NPCAIStyleID.Slime)
		{
			return;
		}

		if (monster.collideY || Math.Abs(monster.velocity.Y) < 0.05f)
		{
			float speed = Math.Clamp(Math.Max(1.45f, Math.Abs(monster.velocity.X)), 1.45f, 2.4f);
			float blend = Math.Sign(monster.velocity.X) != dir ? 0.5f : 0.35f;
			monster.velocity.X = MathHelper.Lerp(monster.velocity.X, dir * speed, blend);

			if (monster.collideX && monster.collideY)
			{
				monster.velocity.Y = -6.8f;
			}
		}
	}
}
