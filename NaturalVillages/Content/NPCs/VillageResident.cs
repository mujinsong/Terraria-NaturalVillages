using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using NaturalVillages.Common.Players;
using NaturalVillages.Common.Systems;
using NaturalVillages.Content.Projectiles;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace NaturalVillages.Content.NPCs;

public sealed class VillageResident : ModNPC
{
	internal const int HitboxWidth = 18;
	internal const int HitboxHeight = 38;
	internal const int HunterExtraDepthTiles = 64;
	private const int WalkingFrames = 3;
	private const float MeleeReach = 24;
	private const float AttackRange = 24 * 16;
	private const float CounterattackRange = 16 * 16;
	private const float JumpSpeed = -5.1f;
	private const int MinimumHuntStepLimit = 128;
	private const int MaximumHuntStepLimit = 2000;
	private const int HuntStallLimit = 120;
	private const int WorkStallLimit = 180;

	private int villageId;
	private int householdId;
	private ResidentRole role;
	private Vector2? workTarget;
	private Rectangle territory;
	private int attackTarget = -1;
	private int attackPlayer = -1;
	private int targetSearchDelay;
	private int attackDelay;
	private int jumpDelay;
	private int patrolPauseTicks;
	private float lastPatrolTurnX = float.NaN;
	private bool workBlocked;
	private float bestWorkDistance = float.PositiveInfinity;
	private int workStallTicks;
	private bool huntPlanned;
	private int huntDirection;
	private int huntRetryCount;
	private List<Vector2>? huntRoute;
	private int huntWaypointIndex;
	private Vector2? huntTarget;
	private float bestWaypointDistance;
	private int huntStallTicks;

	internal int VillageId => villageId;
	internal int HouseholdId => householdId;
	internal int AttackPlayer => attackPlayer;

	public override void SetStaticDefaults()
	{
		Main.npcFrameCount[Type] = WalkingFrames + 1;
	}

	public override void SetDefaults()
	{
		NPC.width = HitboxWidth;
		NPC.height = HitboxHeight;
		NPC.lifeMax = 120;
		NPC.defense = 6;
		NPC.friendly = true;
		NPC.dontTakeDamage = false;
		NPC.lavaImmune = true;
		NPC.trapImmune = true;
		NPC.knockBackResist = 0.4f;
		NPC.HitSound = SoundID.NPCHit1;
		NPC.DeathSound = SoundID.NPCDeath1;
		NPC.aiStyle = -1;
	}

	public override bool CheckActive() => false;

	public override bool CanBeHitByNPC(NPC attacker) => false;

	public override bool? CanBeHitByItem(Player player, Item item) => CanBeAttackedBy(player);

	public override bool? CanBeHitByProjectile(Projectile projectile)
	{
		if (projectile.trap || projectile.hostile || projectile.npcProj
			|| projectile.owner < 0 || projectile.owner >= Main.maxPlayers)
		{
			return false;
		}

		return CanBeAttackedBy(Main.player[projectile.owner]);
	}

	public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone)
	{
		if (Main.netMode != NetmodeID.MultiplayerClient && villageId > 0)
		{
			VillageSystem.MarkVillageHostileById(villageId, player);
		}

		targetSearchDelay = 0;
	}

	public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone)
	{
		if (Main.netMode != NetmodeID.MultiplayerClient && villageId > 0
			&& projectile.owner >= 0 && projectile.owner < Main.maxPlayers)
		{
			Player owner = Main.player[projectile.owner];
			if (owner.active)
			{
				VillageSystem.MarkVillageHostileById(villageId, owner);
			}
		}

		targetSearchDelay = 0;
	}

	public override void OnKill()
	{
		if (Main.netMode != NetmodeID.MultiplayerClient && villageId > 0 && householdId > 0)
		{
			VillageSystem.OnResidentKilled(villageId, householdId);
		}
	}

	private bool CanBeAttackedBy(Player? player)
	{
		if (player is null || !player.active || player.dead)
		{
			return false;
		}

		if (VillagePlayer.CanHostileVillagers(player))
		{
			return true;
		}

		return villageId > 0 && VillageSystem.IsHostileToPlayer(villageId, player);
	}

	public void SetIdentity(int newVillageId, int newHouseholdId)
	{
		if (villageId != newVillageId || householdId != newHouseholdId)
		{
			villageId = newVillageId;
			householdId = newHouseholdId;
			NPC.netUpdate = true;
		}
	}

	public void OnRepositioned()
	{
		ResetHunt();
		ResetWorkProgress();
		jumpDelay = 0;
		patrolPauseTicks = 0;
		lastPatrolTurnX = float.NaN;
	}

	public void SetWork(ResidentRole newRole, Vector2? target, Rectangle villageTerritory)
	{
		if (role != newRole)
		{
			ResetHunt();
			role = newRole;
			attackTarget = -1;
			attackPlayer = -1;
			targetSearchDelay = 0;
			attackDelay = 0;
			NPC.netUpdate = true;
		}

		if (workTarget != target)
		{
			workTarget = target;
			ResetWorkProgress();
			NPC.netUpdate = true;
		}

		if (territory != villageTerritory)
		{
			territory = villageTerritory;
			ResetHunt();
			NPC.netUpdate = true;
		}
	}

	public override void SendExtraAI(BinaryWriter writer)
	{
		writer.Write(villageId);
		writer.Write(householdId);
		writer.Write((byte)role);
		writer.Write(attackTarget);
		writer.Write(attackPlayer);
		writer.Write(territory.X);
		writer.Write(territory.Y);
		writer.Write(territory.Width);
		writer.Write(territory.Height);
		Vector2? destination = (!workBlocked ? workTarget : null) ?? huntTarget;
		writer.Write(destination.HasValue);
		if (destination is Vector2 target)
		{
			writer.Write(target.X);
			writer.Write(target.Y);
		}
	}

	public override void ReceiveExtraAI(BinaryReader reader)
	{
		villageId = reader.ReadInt32();
		householdId = reader.ReadInt32();
		role = (ResidentRole)reader.ReadByte();
		attackTarget = reader.ReadInt32();
		attackPlayer = reader.ReadInt32();
		territory = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
		Vector2? receivedWork = reader.ReadBoolean() ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null;
		if (workTarget != receivedWork)
		{
			workTarget = receivedWork;
			ResetWorkProgress();
		}
	}

	public override void ModifyTypeName(ref string typeName)
	{
		if (role != ResidentRole.Ordinary)
		{
			typeName = Language.GetTextValue($"Mods.{Mod.Name}.NPCs.{Name}.Roles.{role}");
		}
	}

	public override Color? GetAlpha(Color drawColor)
	{
		Color tint = role switch
		{
			ResidentRole.Farmer => new Color(175, 255, 155),
			ResidentRole.Miner => new Color(148, 206, 255),
			ResidentRole.Rancher => new Color(255, 211, 137),
			ResidentRole.MeleeSoldier => new Color(255, 143, 134),
			ResidentRole.RangedSoldier => new Color(143, 255, 240),
			ResidentRole.Hunter => new Color(220, 177, 255),
			_ => Color.White,
		};

		return tint == Color.White ? null : new Color(
			(byte)(drawColor.R * tint.R / 255), (byte)(drawColor.G * tint.G / 255),
			(byte)(drawColor.B * tint.B / 255), drawColor.A);
	}

	public override void AI()
	{
		if (NPC.spriteDirection == 0)
		{
			Face(NPC.ai[2] < 0 ? -1 : 1);
		}

		if (attackDelay > 0)
		{
			attackDelay--;
		}

		if (jumpDelay > 0)
		{
			jumpDelay--;
		}

		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			UpdateHunt();
		}

		if (Main.netMode != NetmodeID.MultiplayerClient && --targetSearchDelay <= 0)
		{
			targetSearchDelay = 12;
			int playerTarget = FindHostilePlayer();
			int npcTarget = playerTarget >= 0 ? -1 : FindAttackTarget();
			if (attackPlayer != playerTarget || attackTarget != npcTarget)
			{
				attackPlayer = playerTarget;
				attackTarget = npcTarget;
				NPC.netUpdate = true;
			}
		}

		if (attackPlayer >= 0 && attackPlayer < Main.maxPlayers
			&& Main.player[attackPlayer] is { active: true, dead: false, ghost: false } hostilePlayer
			&& VillageSystem.IsHostileToPlayer(villageId, hostilePlayer))
		{
			FightPlayer(hostilePlayer);
			return;
		}

		bool canFight = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier
			|| (role == ResidentRole.Hunter && Main.dayTime);
		if (canFight && attackTarget >= 0 && attackTarget < Main.maxNPCs
			&& Main.npc[attackTarget] is { active: true } enemy && IsHostileTarget(enemy, NPC))
		{
			Fight(enemy);
			return;
		}

		UpdateWorkProgress();
		Vector2? destination = (!workBlocked ? workTarget : null) ?? huntTarget;
		if (destination is Vector2 targetPoint && (role != ResidentRole.Hunter || Main.dayTime))
		{
			WalkTowards(targetPoint, 1.35f);
			return;
		}

		if (NPC.ai[3] != 0 || (role == ResidentRole.Hunter && Main.dayTime && !IsWithinTerritory(NPC.Center)))
		{
			NPC.velocity.X = 0;
			return;
		}

		Patrol();
	}

	private void UpdateHunt()
	{
		if (role != ResidentRole.Hunter || !Main.dayTime || NPC.ai[3] != 0 || workTarget.HasValue)
		{
			if (huntPlanned)
			{
				ResetHunt();
			}

			return;
		}

		if (!huntPlanned)
		{
			huntPlanned = true;
			// Try the nearest border first. A house or impassable terrain can block that side.
			int direction = NPC.Center.X - territory.Left <= territory.Right - NPC.Center.X ? -1 : 1;
			if (!PlanHunt(direction))
			{
				PlanHunt(-direction);
			}
		}

		// Pausing to take a shot does not mean the route is blocked.
		if (attackPlayer >= 0 || attackTarget >= 0 || huntRoute is null || huntTarget is not Vector2 waypoint)
		{
			return;
		}

		Vector2 offset = waypoint - NPC.Bottom;
		if (Math.Abs(offset.X) <= 6f && Math.Abs(offset.Y) <= 16f)
		{
			if (huntWaypointIndex + 1 < huntRoute.Count)
			{
				SetHuntTarget(huntRoute[++huntWaypointIndex]);
			}

			return;
		}

		float distance = offset.Length();
		if (distance + 1f < bestWaypointDistance)
		{
			bestWaypointDistance = distance;
			huntStallTicks = 0;
		}
		else if (++huntStallTicks >= HuntStallLimit)
		{
			// Terrain can change after the route was planned. Try one return route and then wait.
			if (huntRetryCount++ > 0 || !PlanHunt(-huntDirection))
			{
				huntRoute = null;
				SetHuntTarget(null);
			}
		}
	}

	private bool PlanHunt(int direction)
	{
		int startX = (int)(NPC.Center.X / 16);
		int groundY = (int)MathF.Round(NPC.Bottom.Y / 16);
		int tilesToBorder = direction < 0
			? startX - territory.Left / 16
			: territory.Right / 16 - startX;
		int stepLimit = Math.Clamp(Math.Max(0, tilesToBorder) + 16, MinimumHuntStepLimit, MaximumHuntStepLimit);
		int maxGroundY = Math.Min(Main.maxTilesY - 40, territory.Bottom / 16 + HunterExtraDepthTiles - 4);
		Vector2 previous = NPC.Bottom;
		List<Vector2> waypoints = [];
		for (int step = 1; step <= stepLimit; step++)
		{
			int x = startX + direction * step;
			if (FindHuntFooting(x, groundY, previous.Y, direction, maxGroundY) is not (Vector2 footing, int tileY))
			{
				return false;
			}

			if (footing.Y != previous.Y && Vector2.DistanceSquared(previous, NPC.Bottom) > 36f)
			{
				waypoints.Add(previous);
			}

			if (direction < 0 ? footing.X < territory.Left - 16 : footing.X >= territory.Right + 16)
			{
				waypoints.Add(footing);
				huntRoute = waypoints;
				huntWaypointIndex = 0;
				huntDirection = direction;
				SetHuntTarget(waypoints[0]);
				return true;
			}

			previous = footing;
			groundY = tileY;
		}

		return false;
	}

	private static (Vector2 Bottom, int TileY)? FindHuntFooting(int x, int previousY, float previousBottomY, int direction, int maxGroundY)
	{
		for (int y = previousY - 2; y <= previousY + 3; y++)
		{
			if (y > maxGroundY || !WorldGen.InWorld(x, y, 8)
				|| !ResidentPhysics.TryStandOn(x, y, HitboxWidth, HitboxHeight, allowPlatforms: true, out Vector2 bottom, direction))
			{
				continue;
			}

			if (y < previousY)
			{
				Vector2 jumpHeadroom = new(bottom.X - direction * 16f - HitboxWidth / 2f, bottom.Y - HitboxHeight);
				if (!ResidentPhysics.HasClearance(jumpHeadroom, HitboxWidth, HitboxHeight))
				{
					continue;
				}
			}
			else if (y > previousY)
			{
				Vector2 dropEntry = new(bottom.X - HitboxWidth / 2f, previousBottomY - HitboxHeight);
				if (!ResidentPhysics.HasClearance(dropEntry, HitboxWidth, HitboxHeight))
				{
					continue;
				}
			}

			return (bottom, y);
		}

		return null;
	}

	private void ResetHunt()
	{
		huntPlanned = false;
		huntRoute = null;
		huntRetryCount = 0;
		SetHuntTarget(null);
	}

	private void SetHuntTarget(Vector2? destination)
	{
		if (huntTarget != destination)
		{
			huntTarget = destination;
			NPC.netUpdate = true;
		}

		bestWaypointDistance = float.PositiveInfinity;
		huntStallTicks = 0;
	}

	private void ResetWorkProgress()
	{
		workBlocked = false;
		bestWorkDistance = float.PositiveInfinity;
		workStallTicks = 0;
	}

	private void UpdateWorkProgress()
	{
		if (workTarget is not Vector2 target || workBlocked || (role == ResidentRole.Hunter && !Main.dayTime))
		{
			return;
		}

		Vector2 offset = target - NPC.Bottom;
		float distance = offset.Length();
		if (Math.Abs(offset.X) <= 6f && Math.Abs(offset.Y) <= 16f)
		{
			bestWorkDistance = distance;
			workStallTicks = 0;
			return;
		}

		if (distance + 1f < bestWorkDistance)
		{
			bestWorkDistance = distance;
			workStallTicks = 0;
			return;
		}

		if (++workStallTicks >= WorkStallLimit)
		{
			workBlocked = true;
			if (Main.netMode != NetmodeID.MultiplayerClient)
			{
				NPC.netUpdate = true;
			}
		}
	}

	private static bool IsHostileTarget(NPC enemy, Entity attacker) =>
		enemy.CanBeChasedBy(attacker) && !enemy.CountsAsACritter
		&& (enemy.type < NPCID.None || enemy.type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[enemy.type]);

	private int FindHostilePlayer()
	{
		if (villageId <= 0)
		{
			return -1;
		}

		bool combatRole = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter;
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float maxRange = combatRole ? AttackRange : CounterattackRange;
		float closest = maxRange * maxRange;
		int target = -1;
		foreach (Player player in Main.ActivePlayers)
		{
			if (player.dead || player.ghost || !VillageSystem.IsHostileToPlayer(villageId, player))
			{
				continue;
			}

			float distance = HitboxDistanceSquared(NPC.Hitbox, player.Hitbox);
			bool inSight = (!ranged && NPC.Hitbox.Intersects(player.Hitbox)) || HasSight(player);
			if (distance < closest && inSight)
			{
				closest = distance;
				target = player.whoAmI;
			}
		}

		return target;
	}

	private int FindAttackTarget()
	{
		if (role is not (ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter)
			|| (role == ResidentRole.Hunter && (!Main.dayTime || IsWithinTerritory(NPC.Center))))
		{
			return -1;
		}

		float closest = AttackRange * AttackRange;
		int target = -1;
		foreach (NPC enemy in Main.ActiveNPCs)
		{
			if (!IsHostileTarget(enemy, NPC))
			{
				continue;
			}

			bool inside = IsWithinTerritory(enemy.Center);
			if (inside == (role == ResidentRole.Hunter))
			{
				continue;
			}

			float distance = HitboxDistanceSquared(NPC.Hitbox, enemy.Hitbox);
			bool inSight = (role == ResidentRole.MeleeSoldier && NPC.Hitbox.Intersects(enemy.Hitbox)) || HasSight(enemy);
			if (distance < closest && inSight)
			{
				closest = distance;
				target = enemy.whoAmI;
			}
		}

		return target;
	}

	private bool IsWithinTerritory(Vector2 position) =>
		territory.Contains((int)position.X, (int)position.Y);

	private bool HasSight(Entity target) =>
		Collision.CanHit(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);

	private void FightPlayer(Player target)
	{
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float reach = ranged ? AttackRange : MeleeReach;
		bool inSight = (!ranged && NPC.Hitbox.Intersects(target.Hitbox)) || HasSight(target);
		if (HitboxDistanceSquared(NPC.Hitbox, target.Hitbox) > reach * reach || !inSight)
		{
			if (!ranged)
			{
				WalkTowards(target.Bottom, role == ResidentRole.MeleeSoldier ? 1.85f : 1.55f);
			}
			else
			{
				NPC.velocity.X = 0;
			}

			return;
		}

		int direction = target.Center.X >= NPC.Center.X ? 1 : -1;
		Face(direction);
		NPC.velocity.X = 0;
		if (attackDelay > 0)
		{
			return;
		}

		if (ranged)
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
			{
				return;
			}

			attackDelay = 48;
			Vector2 aim = target.Center - NPC.Center;
			if (aim.LengthSquared() > 0.01f)
			{
				int damage = role == ResidentRole.RangedSoldier ? 12 : 10;
				Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, Vector2.Normalize(aim) * 8.5f,
					ModContent.ProjectileType<ResidentArrow>(), damage, 1.5f, Main.myPlayer,
					ai0: villageId, ai1: 1f);
			}

			return;
		}

		attackDelay = role == ResidentRole.MeleeSoldier ? 35 : 48;
		if (Main.netMode == NetmodeID.SinglePlayer || target.whoAmI == Main.myPlayer)
		{
			int damage = role == ResidentRole.MeleeSoldier ? 22 : 14;
			target.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), damage, direction);
		}
	}

	private static float HitboxDistanceSquared(Rectangle a, Rectangle b)
	{
		float dx = MathF.Max(0f, MathF.Max(a.Left - b.Right, b.Left - a.Right));
		float dy = MathF.Max(0f, MathF.Max(a.Top - b.Bottom, b.Top - a.Bottom));
		return dx * dx + dy * dy;
	}

	private void Fight(NPC enemy)
	{
		bool melee = role == ResidentRole.MeleeSoldier;
		float reach = melee ? MeleeReach : AttackRange;
		bool inSight = (melee && NPC.Hitbox.Intersects(enemy.Hitbox)) || HasSight(enemy);
		if (HitboxDistanceSquared(NPC.Hitbox, enemy.Hitbox) > reach * reach || !inSight)
		{
			if (melee)
			{
				WalkTowards(enemy.Bottom, 1.8f);
			}
			else
			{
				NPC.velocity.X = 0;
			}

			return;
		}

		int direction = enemy.Center.X >= NPC.Center.X ? 1 : -1;
		Face(direction);
		NPC.velocity.X = 0;
		if (attackDelay > 0 || Main.netMode == NetmodeID.MultiplayerClient
			|| IsWithinTerritory(enemy.Center) == (role == ResidentRole.Hunter))
		{
			return;
		}

		attackDelay = melee ? 35 : 50;
		if (melee)
		{
			enemy.SimpleStrikeNPC(16, direction, knockBack: 2f, noPlayerInteraction: true);
			return;
		}

		Vector2 aim = enemy.Center - NPC.Center;
		if (aim.LengthSquared() > 0.01f)
		{
			Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, Vector2.Normalize(aim) * 8f,
				ModContent.ProjectileType<ResidentArrow>(), role == ResidentRole.Hunter ? 11 : 13, 1f, Main.myPlayer);
		}
	}

	private void WalkTowards(Vector2 feet, float speed)
	{
		Vector2 difference = feet - NPC.Bottom;
		bool verticalStep = Math.Abs(difference.Y) > 12f;
		float stopThreshold = verticalStep ? 1f : 5f;
		if (Math.Abs(difference.X) > stopThreshold)
		{
			int moveDirection = Math.Sign(difference.X);
			Face(moveDirection);
			float desiredSpeed = Math.Clamp(difference.X / 4f, -speed, speed);
			if (verticalStep && Math.Abs(desiredSpeed) < 0.8f)
			{
				desiredSpeed = moveDirection * Math.Min(0.8f, speed);
			}

			NPC.velocity.X = desiredSpeed;
		}
		else
		{
			NPC.velocity.X = 0;
		}

		bool wantsJump = difference.Y < -12f || (NPC.collideX && NPC.velocity.X != 0);
		bool wantsSwim = NPC.wet && (difference.Y < -8f || (NPC.collideX && NPC.velocity.X != 0));
		if (jumpDelay == 0 && (NPC.collideY && wantsJump || wantsSwim)
			&& ResidentPhysics.HasClearance(NPC.position - new Vector2(0, 12), NPC.width, NPC.height))
		{
			NPC.velocity.Y = JumpSpeed;
			jumpDelay = wantsSwim ? 16 : 24;
		}
	}

	private void Patrol()
	{
		const float patrolMargin = 8f;
		if (NPC.Center.X < NPC.ai[0] - patrolMargin || NPC.Center.X > NPC.ai[1] + patrolMargin)
		{
			patrolPauseTicks = 0;
			lastPatrolTurnX = float.NaN;
			float returnX = Math.Clamp(NPC.Center.X, NPC.ai[0], NPC.ai[1]);
			WalkTowards(new Vector2(returnX, NPC.Bottom.Y), 1.35f);
			return;
		}

		if (patrolPauseTicks > 0)
		{
			patrolPauseTicks--;
			NPC.velocity.X = 0;
			return;
		}

		float direction = NPC.ai[2] < 0 ? -1 : 1;
		bool hitBoundary = false;
		if (NPC.Center.X <= NPC.ai[0])
		{
			direction = 1;
			hitBoundary = NPC.ai[2] < 0;
		}
		else if (NPC.Center.X >= NPC.ai[1])
		{
			direction = -1;
			hitBoundary = NPC.ai[2] > 0;
		}
		else if (NPC.collideX)
		{
			if (!float.IsNaN(lastPatrolTurnX) && Math.Abs(NPC.Center.X - lastPatrolTurnX) < 2f)
			{
				patrolPauseTicks = 45;
				NPC.velocity.X = 0;
				return;
			}

			lastPatrolTurnX = NPC.Center.X;
			direction = -direction;
		}

		if (hitBoundary)
		{
			lastPatrolTurnX = NPC.Center.X;
		}

		if (direction != NPC.ai[2] && Main.netMode != NetmodeID.MultiplayerClient)
		{
			NPC.netUpdate = true;
		}

		NPC.ai[2] = direction;
		Face((int)direction);
		NPC.velocity.X = direction * 0.75f;
	}

	private void Face(int direction)
	{
		NPC.direction = direction;
		// Terraria flips NPC sprites when spriteDirection is 1. This sprite faces right by default.
		NPC.spriteDirection = -direction;
	}

	public override void FindFrame(int frameHeight)
	{
		if (Math.Abs(NPC.velocity.X) < 0.1f)
		{
			NPC.frameCounter = 0;
			NPC.frame.Y = 0;
			return;
		}

		NPC.frameCounter = (NPC.frameCounter + 1) % (WalkingFrames * 8);
		NPC.frame.Y = (1 + (int)NPC.frameCounter / 8) * frameHeight;
	}
}
