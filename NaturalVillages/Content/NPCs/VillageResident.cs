using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NaturalVillages.Common.Players;
using NaturalVillages.Common.Systems;
using NaturalVillages.Content.Projectiles;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace NaturalVillages.Content.NPCs;

public sealed class VillageResident : ModNPC
{
	internal const int HitboxWidth = 18;
	internal const int HitboxHeight = 38;
	internal const int HunterExtraDepthTiles = 64;
	private const int BaseLifeMax = 120;
	private const int UpgradedLifeMax = 175;
	private const int BaseDefense = 6;
	private const int UpgradedDefense = 12;
	private const int WalkingFrames = 3;
	private const float MeleeReach = 24;
	private const float AttackRange = 24 * 16;
	private const float CounterattackRange = 16 * 16;
	private const float JumpSpeed = -7.4f;
	private const float CombatOccludedRange = 260f;
	private const int CombatIgnoreTicks = 180;
	private const int CombatStallTicksThreshold = 45;
	private const int CombatMaxExpandedNodes = 1400;
	private const int MinimumHuntStepLimit = 128;
	private const int MaximumHuntStepLimit = 2000;
	private const int HuntStallLimit = 120;
	private const int WorkStallLimit = 180;

	private int villageId;
	private int householdId;
	private VillageBiome residentStyle = VillageBiome.Forest;
	private byte visualSeed;
	private bool isTownUpgraded;
	private bool isWild;
	private ResidentRole role;
	private Vector2? workTarget;
	private Vector2? marchTarget;
	private Rectangle territory;
	private int attackTarget = -1;
	private int attackPlayer = -1;
	private int personalHostileVillageId;
	private int lastAttackerVillageId;
	private bool lastHitByEnemyVillage;
	private int targetSearchDelay;
	private int attackDelay;
	private int jumpDelay;
	private int patrolPauseTicks;
	private float lastPatrolTurnX = float.NaN;
	private bool workBlocked;
	private float bestWorkDistance = float.PositiveInfinity;
	private int workStallTicks;
	private int workBlockedCooldownTicks;
	private bool huntPlanned;
	private int huntDirection;
	private int huntRetryCount;
	private List<Vector2>? huntRoute;
	private int huntWaypointIndex;
	private Vector2? huntTarget;
	private float bestWaypointDistance;
	private int huntStallTicks;
	private bool huntRoamActive;
	private int huntBiomeSampleCooldown;
	private int monsterHitImmunityTicks;
	private List<Vector2>? combatWaypoints;
	private int combatWaypointIndex;
	private Point? combatGoalTile;
	private int combatRepathCooldown;
	private int combatStallTicks;
	private int combatStallCount;
	private Vector2 combatLastProgressPos;
	private Point? combatAvoidTile;
	private int ignoredNpcTarget = -1;
	private int ignoredNpcCooldown;
	private int ignoredPlayerTarget = -1;
	private int ignoredPlayerCooldown;

	internal int VillageId => villageId;
	internal int HouseholdId => householdId;
	internal VillageBiome ResidentStyle => residentStyle;
	internal byte VisualSeed => visualSeed;
	internal bool IsTownUpgraded => isTownUpgraded;
	internal bool IsWild => isWild;
	internal ResidentRole Role => role;
	internal int AttackPlayer => attackPlayer;
	internal int AttackTarget => attackTarget;
	internal int PersonalHostileVillageId => personalHostileVillageId;
	internal bool IsHuntRoamActive => huntRoamActive;

	public override void SetStaticDefaults()
	{
		Main.npcFrameCount[Type] = WalkingFrames + 1;
	}

	public override void SetDefaults()
	{
		NPC.width = HitboxWidth;
		NPC.height = HitboxHeight;
		NPC.lifeMax = BaseLifeMax;
		NPC.defense = BaseDefense;
		NPC.friendly = true;
		NPC.dontTakeDamage = false;
		NPC.lavaImmune = true;
		NPC.trapImmune = true;
		NPC.knockBackResist = 0.4f;
		NPC.HitSound = SoundID.NPCHit1;
		NPC.DeathSound = SoundID.NPCDeath1;
		NPC.aiStyle = -1;
	}

	public override void OnSpawn(IEntitySource source)
	{
		VillageSystem.NotifyActiveResident();
	}

	public override bool CheckActive() => false;

	public override bool CanBeHitByNPC(NPC attacker)
	{
		if (attacker.ModNPC is VillageResident other && other.villageId > 0 && villageId > 0
			&& other.villageId != villageId
			&& (VillageSystem.AreVillagesHostile(villageId, other.villageId)
				|| other.personalHostileVillageId == villageId
				|| personalHostileVillageId == other.villageId))
		{
			return true;
		}

		return VillageRaidGlobalNPC.CanMonsterDamageResident(attacker);
	}

	public override bool? CanBeHitByItem(Player player, Item item) => CanBeAttackedBy(player);

	public override bool? CanBeHitByProjectile(Projectile projectile)
	{
		if (projectile.ModProjectile is ResidentArrow arrow && projectile.ai[1] == ResidentArrow.ModeHostileVillage)
		{
			int shooterVillage = (int)projectile.ai[0];
			return !isWild && shooterVillage > 0 && villageId > 0 && shooterVillage != villageId
				&& (VillageSystem.AreVillagesHostile(villageId, shooterVillage)
					|| personalHostileVillageId == shooterVillage
					|| arrow.TargetVillageId == villageId);
		}

		if (projectile.hostile && !projectile.friendly && !projectile.trap && !VillageRaidGlobalNPC.IsBossNearby(NPC.Center))
		{
			return true;
		}

		if (projectile.trap || projectile.hostile || projectile.npcProj
			|| projectile.owner < 0 || projectile.owner >= Main.maxPlayers)
		{
			return false;
		}

		return CanBeAttackedBy(Main.player[projectile.owner]);
	}

	public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone)
	{
		lastHitByEnemyVillage = false;
		targetSearchDelay = 0;
		if (villageId > 0)
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
			{
				if (player.whoAmI == Main.myPlayer)
				{
					VillageSystem.RequestMarkVillageHostile(NPC.whoAmI, villageId);
				}
			}
			else
			{
				VillageSystem.MarkVillageHostileById(villageId, player);
			}
		}
	}

	public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone)
	{
		if (projectile.type == ModContent.ProjectileType<ResidentArrow>() && projectile.ai[1] == ResidentArrow.ModeHostileVillage)
		{
			if (Main.netMode != NetmodeID.MultiplayerClient)
			{
				RecordCrossVillageHit((int)projectile.ai[0]);
			}

			return;
		}

		lastHitByEnemyVillage = false;
		targetSearchDelay = 0;
		if (projectile.hostile && !projectile.friendly)
		{
			return;
		}

		if (villageId > 0 && projectile.owner >= 0 && projectile.owner < Main.maxPlayers)
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
			{
				if (projectile.owner == Main.myPlayer)
				{
					VillageSystem.RequestMarkVillageHostile(NPC.whoAmI, villageId);
				}
			}
			else
			{
				Player owner = Main.player[projectile.owner];
				if (owner.active)
				{
					VillageSystem.MarkVillageHostileById(villageId, owner);
				}
			}
		}
	}

	internal void RecordCrossVillageHit(int attackerVillageId)
	{
		if (attackerVillageId <= 0 || attackerVillageId == villageId)
		{
			return;
		}

		lastAttackerVillageId = attackerVillageId;
		lastHitByEnemyVillage = true;
		// Non-lethal cross-village clash records personal hostility first; fatal blow escalates in OnKill.
		if (personalHostileVillageId != attackerVillageId)
		{
			personalHostileVillageId = attackerVillageId;
			NPC.netUpdate = true;
		}

		targetSearchDelay = 0;
	}

	internal void ClearEnemyVillageAttribution()
	{
		lastHitByEnemyVillage = false;
		targetSearchDelay = 0;
	}

	internal bool TryTakeMonsterContactHit(NPC monster)
	{
		if (monsterHitImmunityTicks > 0 || !VillageRaidGlobalNPC.CanMonsterDamageResident(monster))
		{
			return false;
		}

		monsterHitImmunityTicks = 45;
		ClearEnemyVillageAttribution();
		return true;
	}

	public override void OnKill()
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return;
		}

		bool killedByEnemyVillage = lastHitByEnemyVillage && lastAttackerVillageId > 0 && lastAttackerVillageId != villageId;
		if (killedByEnemyVillage)
		{
			VillageSystem.MarkVillagesMutuallyHostile(villageId, lastAttackerVillageId);
		}

		if (villageId > 0 && householdId > 0)
		{
			VillageSystem.OnResidentKilledInCombat(villageId, householdId, killedByEnemyVillage);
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

	public void SetIdentity(int newVillageId, int newHouseholdId) =>
		SetIdentity(newVillageId, newHouseholdId, residentStyle, visualSeed, isTownUpgraded, isWildResident: false);

	public void SetIdentity(int newVillageId, int newHouseholdId, VillageBiome newStyle, byte newSeed,
		bool townUpgraded, bool isWildResident = false)
	{
		bool changed = villageId != newVillageId || householdId != newHouseholdId
			|| residentStyle != newStyle || visualSeed != newSeed
			|| isTownUpgraded != townUpgraded || isWild != isWildResident;
		if (!changed)
		{
			return;
		}

		villageId = newVillageId;
		householdId = newHouseholdId;
		residentStyle = newStyle;
		visualSeed = newSeed;
		isTownUpgraded = townUpgraded;
		isWild = isWildResident;
		ApplyGearStats();
		NPC.netUpdate = true;
	}

	public void SetMarchTarget(Vector2? target)
	{
		if (marchTarget != target)
		{
			marchTarget = target;
			NPC.netUpdate = true;
		}
	}

	private void ApplyGearStats()
	{
		bool combatGear = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter;
		VillageBiomeSpec spec = VillageBiomeCatalog.Get(residentStyle);
		bool armorUpgraded = isTownUpgraded && combatGear && spec.HasUpgradedArmor;
		int desiredMax = armorUpgraded ? UpgradedLifeMax : BaseLifeMax;
		NPC.defense = armorUpgraded ? UpgradedDefense : BaseDefense;
		if (NPC.lifeMax != desiredMax)
		{
			bool fullHp = NPC.life >= NPC.lifeMax;
			NPC.lifeMax = desiredMax;
			if (fullHp)
			{
				NPC.life = desiredMax;
			}
			else if (NPC.life > desiredMax)
			{
				NPC.life = desiredMax;
			}
		}
	}

	private bool HasUpgradedWeapon =>
		isTownUpgraded
		&& role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter
		&& VillageBiomeCatalog.Get(residentStyle).HasUpgradedWeapon;

	public void OnRepositioned()
	{
		ResetHunt();
		ResetWorkProgress();
		ResetCombatPath();
		ignoredNpcTarget = -1;
		ignoredNpcCooldown = 0;
		ignoredPlayerTarget = -1;
		ignoredPlayerCooldown = 0;
		jumpDelay = 0;
		patrolPauseTicks = 0;
		lastPatrolTurnX = float.NaN;
	}

	public void SetWork(ResidentRole newRole, Vector2? target, Rectangle villageTerritory)
	{
		if (role != newRole)
		{
			ResetHunt();
			ResetCombatPath();
			role = newRole;
			attackTarget = -1;
			attackPlayer = -1;
			targetSearchDelay = 0;
			attackDelay = 0;
			ApplyGearStats();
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
		writer.Write((byte)residentStyle);
		writer.Write(visualSeed);
		writer.Write(isTownUpgraded);
		writer.Write(isWild);
		writer.Write((byte)role);
		writer.Write(attackTarget);
		writer.Write(attackPlayer);
		writer.Write(personalHostileVillageId);
		writer.Write(territory.X);
		writer.Write(territory.Y);
		writer.Write(territory.Width);
		writer.Write(territory.Height);
		writer.Write(marchTarget.HasValue);
		if (marchTarget is Vector2 marchPoint)
		{
			writer.Write(marchPoint.X);
			writer.Write(marchPoint.Y);
		}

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
		int styleVal = reader.ReadByte();
		residentStyle = Enum.IsDefined((VillageBiome)styleVal) ? (VillageBiome)styleVal : VillageBiome.Forest;
		visualSeed = reader.ReadByte();
		isTownUpgraded = reader.ReadBoolean();
		isWild = reader.ReadBoolean();
		role = (ResidentRole)reader.ReadByte();
		attackTarget = reader.ReadInt32();
		attackPlayer = reader.ReadInt32();
		personalHostileVillageId = reader.ReadInt32();
		territory = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
		marchTarget = reader.ReadBoolean() ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null;
		Vector2? receivedWork = reader.ReadBoolean() ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null;
		ApplyGearStats();
		if (workTarget != receivedWork || (receivedWork.HasValue && workBlocked))
		{
			workTarget = receivedWork;
			ResetWorkProgress();
		}
	}

	public override void ModifyTypeName(ref string typeName)
	{
		if (isWild)
		{
			typeName = Language.GetTextValue($"Mods.{Mod.Name}.NPCs.{Name}.Wild");
			return;
		}

		if (role != ResidentRole.Ordinary)
		{
			typeName = Language.GetTextValue($"Mods.{Mod.Name}.NPCs.{Name}.Roles.{role}");
		}
	}

	internal static Color GetMapTint(VillageBiome biome, ResidentRole role)
	{
		Color roleTint = GetRoleTint(role);
		Color biomeTint = VillageBiomeCatalog.Get(biome).OutfitTint;
		return new Color(
			(byte)(roleTint.R * biomeTint.R / 255),
			(byte)(roleTint.G * biomeTint.G / 255),
			(byte)(roleTint.B * biomeTint.B / 255),
			255);
	}

	private static Color GetRoleTint(ResidentRole targetRole) => targetRole switch
	{
		ResidentRole.Farmer => new Color(175, 255, 155),
		ResidentRole.Miner => new Color(148, 206, 255),
		ResidentRole.Rancher => new Color(255, 211, 137),
		ResidentRole.MeleeSoldier => new Color(255, 143, 134),
		ResidentRole.RangedSoldier => new Color(143, 255, 240),
		ResidentRole.Hunter => new Color(220, 177, 255),
		_ => Color.White,
	};

	public override Color? GetAlpha(Color drawColor)
	{
		Color combined = GetMapTint(residentStyle, role);

		return new Color(
			(byte)(drawColor.R * combined.R / 255),
			(byte)(drawColor.G * combined.G / 255),
			(byte)(drawColor.B * combined.B / 255),
			drawColor.A);
	}

	public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
	{
		if (Main.dedServ)
		{
			return;
		}

		VillageBiomeSpec spec = VillageBiomeCatalog.Get(residentStyle);
		Texture2D pixel = TextureAssets.MagicPixel.Value;
		Vector2 drawPos = NPC.position - screenPos;

		// Subtle per-resident hat/headband and scarf accents varied by visualSeed.
		int hatStyle = visualSeed % 3;
		Color hatColor = MultiplyColor(ShiftHue(spec.HatColor, visualSeed), drawColor);
		if (hatStyle != 2)
		{
			int hatHeight = hatStyle == 0 ? 4 : 2;
			int hatWidth = hatStyle == 0 ? NPC.width + 2 : NPC.width;
			Rectangle hatRect = new((int)drawPos.X - (hatWidth - NPC.width) / 2, (int)drawPos.Y - 2, hatWidth, hatHeight);
			spriteBatch.Draw(pixel, hatRect, hatColor);
		}

		if ((visualSeed & 1) == 0 || role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter)
		{
			Color scarfColor = MultiplyColor(spec.ScarfColor, drawColor);
			Rectangle scarfRect = new((int)drawPos.X + 2, (int)drawPos.Y + 12, NPC.width - 4, 3);
			spriteBatch.Draw(pixel, scarfRect, scarfColor);
		}

		// Show gilded shoulder badge when Town upgraded armor is active.
		if (isTownUpgraded && spec.HasUpgradedArmor
			&& role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter)
		{
			Color crestColor = MultiplyColor(new Color(255, 224, 112), drawColor);
			Rectangle crestRect = new((int)drawPos.X + 1, (int)drawPos.Y + 15, 4, 4);
			spriteBatch.Draw(pixel, crestRect, crestColor);
		}
	}

	private static Color ShiftHue(Color baseColor, byte seed)
	{
		int delta = ((seed >> 2) % 5 - 2) * 14;
		return new Color(
			Math.Clamp(baseColor.R + delta, 20, 255),
			Math.Clamp(baseColor.G - delta / 2, 20, 255),
			Math.Clamp(baseColor.B + delta / 2, 20, 255),
			baseColor.A);
	}

	private static Color MultiplyColor(Color a, Color b) =>
		new((byte)(a.R * b.R / 255), (byte)(a.G * b.G / 255), (byte)(a.B * b.B / 255), b.A);

	public override void AI()
	{
		VillageSystem.NotifyActiveResident();
		NPC.stairFall = false;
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

		if (monsterHitImmunityTicks > 0)
		{
			monsterHitImmunityTicks--;
		}

		if (ignoredNpcCooldown > 0 && --ignoredNpcCooldown == 0)
		{
			ignoredNpcTarget = -1;
		}

		if (ignoredPlayerCooldown > 0 && --ignoredPlayerCooldown == 0)
		{
			ignoredPlayerTarget = -1;
		}

		if (combatRepathCooldown > 0)
		{
			combatRepathCooldown--;
		}

		if (isWild)
		{
			UpdateWildMovement();
			return;
		}

		bool revengeDay = VillageSystem.IsVillageInRevengeWar(villageId);
		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			UpdateHunt(revengeDay);
		}

		if (Main.netMode != NetmodeID.MultiplayerClient && --targetSearchDelay <= 0)
		{
			targetSearchDelay = 12;
			int playerTarget = FindHostilePlayer();
			int npcTarget = playerTarget >= 0 ? -1 : FindHostileResident(revengeDay);
			if (playerTarget < 0 && npcTarget < 0)
			{
				npcTarget = FindAttackTarget(revengeDay);
			}

			if (attackPlayer != playerTarget || attackTarget != npcTarget)
			{
				attackPlayer = playerTarget;
				attackTarget = npcTarget;
				ResetCombatPath();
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

		if (attackTarget >= 0 && attackTarget < Main.maxNPCs && Main.npc[attackTarget] is { active: true } enemy)
		{
			if (IsHostileVillageResident(enemy))
			{
				FightHostileResident(enemy);
				return;
			}

			bool canFightMonster = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier
				|| (role == ResidentRole.Hunter && (Main.dayTime || revengeDay));
			if (canFightMonster && IsHostileTarget(enemy, NPC))
			{
				Fight(enemy, revengeDay);
				return;
			}
		}

		// During Revenge Day, marching soldiers advance toward enemy village / mid-route clash point.
		if (revengeDay && marchTarget is Vector2 expeditionPoint
			&& role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier)
		{
			WalkTowards(expeditionPoint, 1.7f);
			return;
		}

		UpdateWorkProgress();
		Vector2? destination = (!workBlocked ? workTarget : null) ?? huntTarget;
		if (destination is Vector2 targetPoint && (role != ResidentRole.Hunter || (Main.dayTime && !revengeDay)))
		{
			WalkTowards(targetPoint, 1.35f);
			return;
		}

		if (NPC.ai[3] != 0
			|| (role == ResidentRole.Hunter && Main.dayTime && !revengeDay && !IsWithinTerritory(NPC.Center) && !huntRoamActive))
		{
			NPC.velocity.X = 0;
			return;
		}

		Patrol();
	}

	private void UpdateWildMovement()
	{
		if (workTarget is Vector2 target)
		{
			WalkTowards(target, 1.15f);
			return;
		}

		Patrol();
	}

	private void UpdateHunt(bool revengeDay)
	{
		// On Revenge Day, Hunters stay behind to guard the home village.
		if (revengeDay || role != ResidentRole.Hunter || !Main.dayTime || NPC.ai[3] != 0 || workTarget.HasValue)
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
			int direction = NPC.Center.X - territory.Left <= territory.Right - NPC.Center.X ? -1 : 1;
			if (!PlanHunt(direction))
			{
				PlanHunt(-direction);
			}
		}

		if (villageId > 0 && householdId > 0 && !IsWithinTerritory(NPC.Center))
		{
			if (huntBiomeSampleCooldown <= 0)
			{
				huntBiomeSampleCooldown = 60;
				VillageBiome actualBiome = VillageBiomeCatalog.DetectBiomeAt((int)(NPC.Center.X / 16f), (int)(NPC.Bottom.Y / 16f));
				VillageSystem.RecordHunterOuting(villageId, householdId, actualBiome);
			}
			else
			{
				huntBiomeSampleCooldown--;
			}
		}
		else
		{
			huntBiomeSampleCooldown = 0;
		}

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
			else if (!huntRoamActive)
			{
				huntRoamActive = true;
				float span = 28f * 16f;
				float roamLeft = huntDirection < 0
					? Math.Max(48f * 16f, waypoint.X - span)
					: Math.Max(territory.Right + 24f, waypoint.X - span);
				float roamRight = huntDirection < 0
					? Math.Min(territory.Left - 24f, waypoint.X + span)
					: Math.Min((Main.maxTilesX - 48f) * 16f, waypoint.X + span);
				if (roamRight > roamLeft + 32f)
				{
					NPC.ai[0] = roamLeft;
					NPC.ai[1] = roamRight;
				}
				SetHuntTarget(null);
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
			if (huntRetryCount++ > 0 || !PlanHunt(-huntDirection))
			{
				huntRoute = null;
				SetHuntTarget(null);
			}
		}
	}

	private bool PlanHunt(int direction)
	{
		if (TryPlanExternalHuntRoute(NPC.Bottom, territory, direction, out List<Vector2> waypoints) is null || waypoints.Count == 0)
		{
			return false;
		}

		huntRoute = waypoints;
		huntWaypointIndex = 0;
		huntDirection = direction;
		SetHuntTarget(waypoints[0]);
		return true;
	}

	internal static Vector2? TryPlanExternalHuntRoute(Vector2 startBottom, Rectangle territoryPixels, int direction,
		out List<Vector2> waypoints)
	{
		waypoints = [];
		bool prevClosedDoorSolid = Main.tileSolid[TileID.ClosedDoor];
		bool prevTallGateSolid = Main.tileSolid[TileID.TallGateClosed];
		Main.tileSolid[TileID.ClosedDoor] = false;
		Main.tileSolid[TileID.TallGateClosed] = false;
		try
		{
			return TryPlanExternalHuntRouteInternal(startBottom, territoryPixels, direction, waypoints);
		}
		finally
		{
			Main.tileSolid[TileID.ClosedDoor] = prevClosedDoorSolid;
			Main.tileSolid[TileID.TallGateClosed] = prevTallGateSolid;
		}
	}

	private static Vector2? TryPlanExternalHuntRouteInternal(Vector2 startBottom, Rectangle territoryPixels, int direction,
		List<Vector2> waypoints)
	{
		int startX = (int)(startBottom.X / 16f);
		int groundY = (int)MathF.Round(startBottom.Y / 16f);
		int tilesToBorder = direction < 0
			? startX - territoryPixels.Left / 16
			: territoryPixels.Right / 16 - startX;
		int stepLimit = Math.Clamp(Math.Max(0, tilesToBorder) + 72, MinimumHuntStepLimit, MaximumHuntStepLimit);
		int maxGroundY = Math.Min(Main.maxTilesY - 40, territoryPixels.Bottom / 16 + HunterExtraDepthTiles - 4);
		Vector2 previous = startBottom;
		bool crossedOutside = false;
		int extraOutsideSteps = 0;
		Vector2? lastOutsideFooting = null;
		for (int step = 1; step <= stepLimit; step++)
		{
			int x = startX + direction * step;
			if (FindHuntFooting(x, groundY, previous.Y, direction, maxGroundY) is not (Vector2 footing, int tileY))
			{
				if (crossedOutside && lastOutsideFooting.HasValue)
				{
					break;
				}

				waypoints.Clear();
				return null;
			}

			if (footing.Y != previous.Y && Vector2.DistanceSquared(previous, startBottom) > 36f)
			{
				waypoints.Add(previous);
			}

			if (direction < 0 ? footing.X < territoryPixels.Left - 16 : footing.X >= territoryPixels.Right + 16)
			{
				crossedOutside = true;
				lastOutsideFooting = footing;
				if (++extraOutsideSteps >= 56)
				{
					break;
				}
			}

			previous = footing;
			groundY = tileY;
		}

		if (crossedOutside && lastOutsideFooting is Vector2 finalFooting)
		{
			waypoints.Add(finalFooting);
			return finalFooting;
		}

		waypoints.Clear();
		return null;
	}

	internal static bool TryStepMarchFooting(int x, int previousY, float previousBottomY, int direction, out Vector2 bottom)
	{
		bool prevClosedDoorSolid = Main.tileSolid[TileID.ClosedDoor];
		bool prevTallGateSolid = Main.tileSolid[TileID.TallGateClosed];
		Main.tileSolid[TileID.ClosedDoor] = false;
		Main.tileSolid[TileID.TallGateClosed] = false;
		try
		{
			if (FindHuntFooting(x, previousY, previousBottomY, direction, Main.maxTilesY - 40) is (Vector2 footing, _))
			{
				bottom = footing;
				return true;
			}

			bottom = default;
			return false;
		}
		finally
		{
			Main.tileSolid[TileID.ClosedDoor] = prevClosedDoorSolid;
			Main.tileSolid[TileID.TallGateClosed] = prevTallGateSolid;
		}
	}

	private static (Vector2 Bottom, int TileY)? FindHuntFooting(int x, int previousY, float previousBottomY, int direction, int maxGroundY)
	{
		for (int y = previousY - 4; y <= previousY + 3; y++)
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
		huntRoamActive = false;
		huntBiomeSampleCooldown = 0;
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
		workBlockedCooldownTicks = 0;
	}

	private void UpdateWorkProgress()
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			return;
		}

		if (workBlocked)
		{
			if (workTarget.HasValue && ++workBlockedCooldownTicks >= WorkStallLimit)
			{
				ResetWorkProgress();
				NPC.netUpdate = true;
			}

			return;
		}

		if (workTarget is not Vector2 target || (role == ResidentRole.Hunter && !Main.dayTime))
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
			workBlockedCooldownTicks = 0;
			NPC.netUpdate = true;
		}
	}

	private static bool IsHostileTarget(NPC enemy, Entity attacker) =>
		enemy.CanBeChasedBy(attacker) && !enemy.CountsAsACritter
		&& (enemy.type < NPCID.None || enemy.type >= NPCID.Sets.CountsAsCritter.Length || !NPCID.Sets.CountsAsCritter[enemy.type]);

	private bool IsHostileVillageResident(NPC candidate)
	{
		if (villageId <= 0 || candidate.ModNPC is not VillageResident other
			|| other.villageId <= 0 || other.villageId == villageId || other.isWild)
		{
			return false;
		}

		return VillageSystem.AreVillagesHostile(villageId, other.villageId)
			|| personalHostileVillageId == other.villageId;
	}

	private int FindHostileResident(bool revengeDay)
	{
		if (villageId <= 0
			|| (personalHostileVillageId <= 0 && !VillageSystem.HasAnyHostileVillagesForVillage(villageId)))
		{
			return -1;
		}

		bool combatRole = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter;
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float maxRange = combatRole ? AttackRange : CounterattackRange;
		float closest = maxRange * maxRange;
		float fallbackClosest = CombatOccludedRange * CombatOccludedRange;
		int target = -1;
		int fallbackTarget = -1;
		foreach (NPC other in Main.ActiveNPCs)
		{
			if ((other.whoAmI == ignoredNpcTarget && ignoredNpcCooldown > 0) || !IsHostileVillageResident(other))
			{
				continue;
			}

			// Normally guards only attack enemy villagers entering their village alert range;
			// during Revenge Day, marching armies also clash anywhere on the road.
			if (!revengeDay && !IsWithinTerritory(other.Center) && personalHostileVillageId <= 0)
			{
				continue;
			}

			float distance = HitboxDistanceSquared(NPC.Hitbox, other.Hitbox);
			bool inSight = (!ranged && NPC.Hitbox.Intersects(other.Hitbox)) || HasSight(other);
			if (inSight)
			{
				if (distance < closest)
				{
					closest = distance;
					target = other.whoAmI;
				}
			}
			else if (combatRole && distance < fallbackClosest)
			{
				fallbackClosest = distance;
				fallbackTarget = other.whoAmI;
			}
		}

		return target >= 0 ? target : fallbackTarget;
	}

	private int FindHostilePlayer()
	{
		if (villageId <= 0 || !VillageSystem.HasAnyHostilePlayersForVillage(villageId))
		{
			return -1;
		}

		bool combatRole = role is ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter;
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float maxRange = combatRole ? AttackRange : CounterattackRange;
		float closest = maxRange * maxRange;
		float fallbackClosest = CombatOccludedRange * CombatOccludedRange;
		int target = -1;
		int fallbackTarget = -1;
		foreach (Player player in Main.ActivePlayers)
		{
			if ((player.whoAmI == ignoredPlayerTarget && ignoredPlayerCooldown > 0)
				|| player.dead || player.ghost || !VillageSystem.IsHostileToPlayer(villageId, player))
			{
				continue;
			}

			float distance = HitboxDistanceSquared(NPC.Hitbox, player.Hitbox);
			bool inSight = (!ranged && NPC.Hitbox.Intersects(player.Hitbox)) || HasSight(player);
			if (inSight)
			{
				if (distance < closest)
				{
					closest = distance;
					target = player.whoAmI;
				}
			}
			else if (combatRole && distance < fallbackClosest)
			{
				fallbackClosest = distance;
				fallbackTarget = player.whoAmI;
			}
		}

		return target >= 0 ? target : fallbackTarget;
	}

	private int FindAttackTarget(bool revengeDay)
	{
		if (role is not (ResidentRole.MeleeSoldier or ResidentRole.RangedSoldier or ResidentRole.Hunter))
		{
			return -1;
		}

		if (role == ResidentRole.Hunter && !revengeDay && (!Main.dayTime || IsWithinTerritory(NPC.Center)))
		{
			return -1;
		}

		float closest = AttackRange * AttackRange;
		float fallbackClosest = CombatOccludedRange * CombatOccludedRange;
		int target = -1;
		int fallbackTarget = -1;
		foreach (NPC enemy in Main.ActiveNPCs)
		{
			if ((enemy.whoAmI == ignoredNpcTarget && ignoredNpcCooldown > 0) || !IsHostileTarget(enemy, NPC))
			{
				continue;
			}

			bool inside = IsWithinTerritory(enemy.Center);
			// On Revenge Day Hunters stay home defending village territory; normally Hunters only fight outside.
			bool wantsInside = role != ResidentRole.Hunter || revengeDay;
			if (inside != wantsInside)
			{
				continue;
			}

			float distance = HitboxDistanceSquared(NPC.Hitbox, enemy.Hitbox);
			bool inSight = (role == ResidentRole.MeleeSoldier && NPC.Hitbox.Intersects(enemy.Hitbox)) || HasSight(enemy);
			if (inSight)
			{
				if (distance < closest)
				{
					closest = distance;
					target = enemy.whoAmI;
				}
			}
			else if (distance < fallbackClosest)
			{
				fallbackClosest = distance;
				fallbackTarget = enemy.whoAmI;
			}
		}

		return target >= 0 ? target : fallbackTarget;
	}

	private bool IsWithinTerritory(Vector2 position) =>
		territory.Contains((int)position.X, (int)position.Y);

	private bool HasSight(Entity target) =>
		Collision.CanHit(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);

	private static float HitboxDistanceSquared(Rectangle a, Rectangle b)
	{
		float dx = MathF.Max(0f, MathF.Max(a.Left - b.Right, b.Left - a.Right));
		float dy = MathF.Max(0f, MathF.Max(a.Top - b.Bottom, b.Top - a.Bottom));
		return dx * dx + dy * dy;
	}

	private void FireRangedVolley(Vector2 aim, int damage, float mode, int targetVillageId = 0)
	{
		if (aim.LengthSquared() <= 0.01f)
		{
			return;
		}

		RangedWeaponStyle style = VillageBiomeCatalog.Get(residentStyle).RangedWeapon;
		float speed = style switch
		{
			RangedWeaponStyle.Firearm => 11.5f,
			RangedWeaponStyle.Crossbow => 10f,
			_ => 8.5f,
		};
		Vector2 baseVel = Vector2.Normalize(aim) * speed;
		if (style == RangedWeaponStyle.Firearm && HasUpgradedWeapon)
		{
			// Upgraded shotgun/musket fires a crisp 2-pellet spread.
			ResidentArrow.Spawn(NPC.GetSource_FromAI(), NPC.Center, baseVel.RotatedBy(-0.07f),
				Math.Max(1, damage - 2), 1.5f, villageId, mode, style, targetVillageId);
			ResidentArrow.Spawn(NPC.GetSource_FromAI(), NPC.Center, baseVel.RotatedBy(0.07f),
				Math.Max(1, damage - 2), 1.5f, villageId, mode, style, targetVillageId);
			return;
		}

		ResidentArrow.Spawn(NPC.GetSource_FromAI(), NPC.Center, baseVel,
			damage, 1.5f, villageId, mode, style, targetVillageId);
	}

	private void FightPlayer(Player target)
	{
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float reach = ranged ? AttackRange : MeleeReach;
		bool inSight = (!ranged && NPC.Hitbox.Intersects(target.Hitbox)) || HasSight(target);
		if (HitboxDistanceSquared(NPC.Hitbox, target.Hitbox) > reach * reach || !inSight)
		{
			MoveToCombatTarget(target, targetIsPlayer: true, role == ResidentRole.MeleeSoldier ? 1.85f : 1.55f);
			return;
		}

		int direction = target.Center.X >= NPC.Center.X ? 1 : -1;
		Face(direction);
		NPC.velocity.X = 0;
		if (attackDelay > 0)
		{
			return;
		}

		bool upgraded = HasUpgradedWeapon;
		if (ranged)
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
			{
				return;
			}

			attackDelay = upgraded ? 76 : 96;
			int damage = (role == ResidentRole.RangedSoldier ? 12 : 10) + (upgraded ? 4 : 0);
			FireRangedVolley(target.Center - NPC.Center, damage, ResidentArrow.ModeHostilePlayer);
			return;
		}

		attackDelay = role == ResidentRole.MeleeSoldier ? (upgraded ? 56 : 70) : 72;
		if (Main.netMode == NetmodeID.SinglePlayer || target.whoAmI == Main.myPlayer)
		{
			int damage = role == ResidentRole.MeleeSoldier ? (upgraded ? 28 : 22) : 14;
			target.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), damage, direction);
		}
	}

	private void FightHostileResident(NPC enemy)
	{
		bool ranged = role is ResidentRole.RangedSoldier or ResidentRole.Hunter;
		float reach = ranged ? AttackRange : MeleeReach;
		bool inSight = (!ranged && NPC.Hitbox.Intersects(enemy.Hitbox)) || HasSight(enemy);
		if (HitboxDistanceSquared(NPC.Hitbox, enemy.Hitbox) > reach * reach || !inSight)
		{
			MoveToCombatTarget(enemy, targetIsPlayer: false, role == ResidentRole.MeleeSoldier ? 1.85f : 1.55f);
			return;
		}

		int direction = enemy.Center.X >= NPC.Center.X ? 1 : -1;
		Face(direction);
		NPC.velocity.X = 0;
		if (attackDelay > 0 || Main.netMode == NetmodeID.MultiplayerClient)
		{
			return;
		}

		bool upgraded = HasUpgradedWeapon;
		if (ranged)
		{
			attackDelay = upgraded ? 76 : 96;
			int damage = (role == ResidentRole.RangedSoldier ? 15 : 13) + (upgraded ? 5 : 0);
			int enemyVillageId = enemy.ModNPC is VillageResident targetRes ? targetRes.villageId : 0;
			FireRangedVolley(enemy.Center - NPC.Center, damage, ResidentArrow.ModeHostileVillage, enemyVillageId);
			return;
		}

		attackDelay = role == ResidentRole.MeleeSoldier ? (upgraded ? 56 : 70) : 72;
		int meleeDamage = role == ResidentRole.MeleeSoldier ? (upgraded ? 24 : 18) : 12;
		if (enemy.ModNPC is VillageResident victim)
		{
			victim.RecordCrossVillageHit(villageId);
		}

		enemy.SimpleStrikeNPC(meleeDamage, direction, knockBack: 2f, noPlayerInteraction: true);
	}

	private void Fight(NPC enemy, bool revengeDay)
	{
		bool melee = role == ResidentRole.MeleeSoldier;
		float reach = melee ? MeleeReach : AttackRange;
		bool inSight = (melee && NPC.Hitbox.Intersects(enemy.Hitbox)) || HasSight(enemy);
		if (HitboxDistanceSquared(NPC.Hitbox, enemy.Hitbox) > reach * reach || !inSight)
		{
			MoveToCombatTarget(enemy, targetIsPlayer: false, melee ? 1.8f : 1.55f);
			return;
		}

		int direction = enemy.Center.X >= NPC.Center.X ? 1 : -1;
		Face(direction);
		NPC.velocity.X = 0;
		bool wantsInside = role != ResidentRole.Hunter || revengeDay;
		if (attackDelay > 0 || Main.netMode == NetmodeID.MultiplayerClient
			|| IsWithinTerritory(enemy.Center) != wantsInside)
		{
			return;
		}

		bool upgraded = HasUpgradedWeapon;
		attackDelay = melee ? (upgraded ? 56 : 70) : (upgraded ? 76 : 96);
		if (melee)
		{
			enemy.SimpleStrikeNPC(upgraded ? 24 : 16, direction, knockBack: 2f, noPlayerInteraction: true);
			return;
		}

		int damage = (role == ResidentRole.Hunter ? 11 : 13) + (upgraded ? 5 : 0);
		FireRangedVolley(enemy.Center - NPC.Center, damage, ResidentArrow.ModeMonster);
	}

	private void MoveToCombatTarget(Entity target, bool targetIsPlayer, float speed)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			WalkTowards(target.Bottom, speed);
			return;
		}

		if (combatLastProgressPos == Vector2.Zero)
		{
			combatLastProgressPos = NPC.Bottom;
		}

		if (Vector2.DistanceSquared(NPC.Bottom, combatLastProgressPos) > 12f * 12f)
		{
			combatLastProgressPos = NPC.Bottom;
			combatStallTicks = 0;
			if (combatAvoidTile is Point avoid)
			{
				Vector2 avoidWorld = new(avoid.X * 16f + 8f, avoid.Y * 16f);
				if (Vector2.DistanceSquared(NPC.Bottom, avoidWorld) > 48f * 48f)
				{
					combatStallCount = 0;
					combatAvoidTile = null;
				}
			}
			else
			{
				combatStallCount = 0;
			}
		}
		else
		{
			combatStallTicks++;
		}

		if (combatStallTicks >= CombatStallTicksThreshold)
		{
			if (combatStallCount == 0)
			{
				int avoidDir = NPC.direction != 0 ? NPC.direction : Math.Sign(target.Center.X - NPC.Center.X);
				combatAvoidTile = avoidDir != 0
					? new Point((int)(NPC.Center.X / 16f) + avoidDir, (int)((NPC.Bottom.Y - 4f) / 16f))
					: null;
				combatStallCount = 1;
				combatStallTicks = 0;
				combatWaypoints = null;
				combatRepathCooldown = 0;
			}
			else
			{
				IgnoreCombatTarget(target, targetIsPlayer);
				NPC.velocity.X = 0;
				return;
			}
		}

		Point goalTile = target.Bottom.ToTileCoordinates();
		bool goalMoved = !combatGoalTile.HasValue
			|| Math.Abs(goalTile.X - combatGoalTile.Value.X) >= 2
			|| Math.Abs(goalTile.Y - combatGoalTile.Value.Y) >= 2;
		if (!combatAvoidTile.HasValue
			&& (combatWaypoints is null || combatWaypointIndex >= combatWaypoints.Count || goalMoved)
			&& CanWalkDirectFlat(NPC.Bottom, target.Bottom)
			&& HasSight(target))
		{
			combatWaypoints = null;
			combatWaypointIndex = 0;
			combatGoalTile = goalTile;
			combatRepathCooldown = 12;
			WalkTowards(target.Bottom, speed);
			return;
		}

		if (combatRepathCooldown <= 0 && (combatWaypoints is null || goalMoved))
		{
			if (!VillageSystem.TryConsumeCombatPathfindBudget())
			{
				combatRepathCooldown = 4 + (NPC.whoAmI & 3);
			}
			else
			{
				combatRepathCooldown = 25;
				List<Vector2>? planned = VillageSystem.PlanCombatRoute(NPC.Bottom, target.Bottom, combatAvoidTile,
					CombatMaxExpandedNodes, out _);
				combatGoalTile = goalTile;
				if (planned is not null)
				{
					combatWaypoints = planned;
					combatWaypointIndex = 0;
				}
				else if (!HasSight(target))
				{
					if (combatStallCount == 0)
					{
						combatStallCount = 1;
						combatWaypoints = null;
						combatRepathCooldown = 15;
						NPC.velocity.X = 0;
						return;
					}

					IgnoreCombatTarget(target, targetIsPlayer);
					NPC.velocity.X = 0;
					return;
				}
				else
				{
					combatWaypoints = null;
				}
			}
		}

		while (combatWaypoints is not null && combatWaypointIndex < combatWaypoints.Count)
		{
			Vector2 waypoint = combatWaypoints[combatWaypointIndex];
			Vector2 offset = waypoint - NPC.Bottom;
			if (Math.Abs(offset.X) <= 10f && Math.Abs(offset.Y) <= 22f)
			{
				combatWaypointIndex++;
				combatStallTicks = 0;
				continue;
			}

			WalkTowards(waypoint, speed);
			return;
		}

		int directDir = Math.Sign(target.Bottom.X - NPC.Bottom.X);
		if (Math.Abs(target.Bottom.X - NPC.Bottom.X) > 24f
			&& !HasWalkableFloorAhead(NPC, directDir)
			&& !HasSight(target))
		{
			NPC.velocity.X = 0;
			return;
		}

		WalkTowards(target.Bottom, speed);
	}

	private void IgnoreCombatTarget(Entity target, bool targetIsPlayer)
	{
		if (targetIsPlayer)
		{
			ignoredPlayerTarget = target.whoAmI;
			ignoredPlayerCooldown = CombatIgnoreTicks;
			attackPlayer = -1;
		}
		else
		{
			ignoredNpcTarget = target.whoAmI;
			ignoredNpcCooldown = CombatIgnoreTicks;
			attackTarget = -1;
		}

		ResetCombatPath();
		targetSearchDelay = 0;
		NPC.netUpdate = true;
	}

	private void ResetCombatPath()
	{
		combatWaypoints = null;
		combatWaypointIndex = 0;
		combatGoalTile = null;
		combatRepathCooldown = 0;
		combatStallTicks = 0;
		combatStallCount = 0;
		combatLastProgressPos = NPC.Bottom;
		combatAvoidTile = null;
	}

	private static bool CanWalkDirectFlat(Vector2 startBottom, Vector2 goalBottom)
	{
		if (MathF.Abs(goalBottom.Y - startBottom.Y) > 12f
			|| MathF.Abs(goalBottom.X - startBottom.X) > 192f)
		{
			return false;
		}

		int startX = (int)(startBottom.X / 16f);
		int goalX = (int)(goalBottom.X / 16f);
		int floorY = (int)((startBottom.Y - 1f) / 16f) + 1;
		int minX = Math.Min(startX, goalX);
		int maxX = Math.Max(startX, goalX);
		for (int x = minX; x <= maxX; x++)
		{
			if (!WorldGen.InWorld(x, floorY, 2) || floorY < 4)
			{
				return false;
			}

			Tile floor = Main.tile[x, floorY];
			bool hasFlatFloor = floor.HasUnactuatedTile && floor.Slope == SlopeType.Solid && !floor.IsHalfBlock
				&& (Main.tileSolid[floor.TileType] || Main.tileSolidTop[floor.TileType] || TileID.Sets.Platforms[floor.TileType]);
			if (!hasFlatFloor)
			{
				return false;
			}

			for (int y = floorY - 3; y <= floorY - 1; y++)
			{
				Tile body = Main.tile[x, y];
				if (body.HasUnactuatedTile
					&& (WorldGen.SolidOrSlopedTile(body) || body.TileType == TileID.ClosedDoor
						|| TileID.Sets.OpenDoorID[body.TileType] >= 0 || body.TileType == TileID.TallGateClosed))
				{
					return false;
				}
			}
		}

		return true;
	}

	private static bool HasWalkableFloorAhead(NPC npc, int moveDirection)
	{
		if (moveDirection == 0)
		{
			return true;
		}

		int frontX = (int)((npc.Center.X + moveDirection * (npc.width / 2f + 8f)) / 16f);
		int footY = (int)(npc.Bottom.Y / 16f);
		for (int dy = -1; dy <= 4; dy++)
		{
			if (ResidentPhysics.TryStandOn(frontX, footY + dy, HitboxWidth, HitboxHeight, allowPlatforms: true, out _))
			{
				return true;
			}
		}

		return false;
	}

	private void WalkTowards(Vector2 feet, float speed) =>
		WalkNpcTowards(NPC, ref jumpDelay, feet, speed, NPC.ai[3] == 0 || marchTarget.HasValue);

	internal static void WalkNpcTowards(NPC npc, ref int jumpDelay, Vector2 feet, float speed, bool allowOpenDoor)
	{
		Vector2 difference = feet - npc.Bottom;
		npc.stairFall = ShouldDropThroughPlatform(npc, difference);
		bool verticalStep = Math.Abs(difference.Y) > 12f;
		float stopThreshold = verticalStep ? 1f : 5f;
		int moveDirection = 0;
		if (Math.Abs(difference.X) > stopThreshold)
		{
			moveDirection = Math.Sign(difference.X);
			FaceNpc(npc, moveDirection);
			float desiredSpeed = Math.Clamp(difference.X / 4f, -speed, speed);
			if (verticalStep && Math.Abs(desiredSpeed) < 0.8f)
			{
				desiredSpeed = moveDirection * Math.Min(0.8f, speed);
			}

			npc.velocity.X = desiredSpeed;
		}
		else
		{
			npc.velocity.X = 0;
		}

		bool openedDoor = false;
		if (npc.velocity.X != 0)
		{
			Collision.StepUp(ref npc.position, ref npc.velocity, npc.width, npc.height, ref npc.stepSpeed, ref npc.gfxOffY);
			if (npc.collideX && allowOpenDoor && Main.netMode != NetmodeID.MultiplayerClient)
			{
				openedDoor = TryOpenBlockingDoor(npc, Math.Sign(npc.velocity.X));
			}
		}

		if (openedDoor)
		{
			return;
		}

		bool ascendingStair = IsAscendingSlopedStair(npc, moveDirection, difference);
		bool verticalPlatformClimb = difference.Y < -14f && Math.Abs(difference.X) <= 18f;
		bool wantsJump = (!ascendingStair && (difference.Y < -10f || verticalPlatformClimb))
			|| (npc.collideX && npc.velocity.X != 0);
		bool wantsSwim = npc.wet && ((!ascendingStair && difference.Y < -8f) || (npc.collideX && npc.velocity.X != 0));
		if (jumpDelay == 0 && (npc.collideY && wantsJump || wantsSwim)
			&& ResidentPhysics.HasClearance(npc.position - new Vector2(0, 12), npc.width, npc.height))
		{
			npc.velocity.Y = JumpSpeed;
			jumpDelay = wantsSwim ? 14 : 18;
		}
	}

	private static bool ShouldDropThroughPlatform(NPC npc, Vector2 difference)
	{
		bool wantsDrop = (difference.Y >= 20f && Math.Abs(difference.X) <= 22f)
			|| (difference.Y >= 14f && Math.Abs(difference.X) <= 10f);
		if (!wantsDrop)
		{
			return false;
		}

		int minX = Math.Clamp((int)((npc.Left.X + 2f) / 16f), 0, Main.maxTilesX - 1);
		int maxX = Math.Clamp((int)((npc.Right.X - 2f) / 16f), 0, Main.maxTilesX - 1);
		int footY = Math.Clamp((int)((npc.Bottom.Y + 2f) / 16f), 0, Main.maxTilesY - 1);
		bool foundFlatPlatform = false;
		for (int x = minX; x <= maxX; x++)
		{
			Tile tile = Main.tile[x, footY];
			if (!tile.HasUnactuatedTile)
			{
				continue;
			}

			bool isPlatform = TileID.Sets.Platforms[tile.TileType]
				|| (Main.tileSolidTop[tile.TileType] && tile.TileFrameY == 0);
			if (isPlatform)
			{
				if (tile.Slope != SlopeType.Solid)
				{
					return false;
				}

				foundFlatPlatform = true;
			}
			else if (WorldGen.SolidOrSlopedTile(tile))
			{
				return false;
			}
		}

		return foundFlatPlatform;
	}

	private static bool IsAscendingSlopedStair(NPC npc, int moveDirection, Vector2 difference)
	{
		if (moveDirection == 0 || difference.Y >= -2f || Math.Abs(difference.X) <= 6f
			|| (difference.Y < -24f && Math.Abs(difference.X) <= 18f))
		{
			return false;
		}

		int footX = (int)(npc.Center.X / 16f);
		int footY = (int)((npc.Bottom.Y - 1f) / 16f);
		for (int step = 0; step <= 2; step++)
		{
			int checkX = footX + moveDirection * step;
			for (int dy = -1; dy <= 1; dy++)
			{
				int checkY = footY + dy;
				if (!WorldGen.InWorld(checkX, checkY, 2))
				{
					continue;
				}

				Tile tile = Main.tile[checkX, checkY];
				if (!tile.HasUnactuatedTile || tile.Slope == SlopeType.Solid)
				{
					continue;
				}

				bool isPlatformOrSolid = TileID.Sets.Platforms[tile.TileType]
					|| (Main.tileSolidTop[tile.TileType] && tile.TileFrameY == 0)
					|| WorldGen.SolidOrSlopedTile(tile);
				if (!isPlatformOrSolid)
				{
					continue;
				}

				if ((moveDirection > 0 && tile.Slope == SlopeType.SlopeDownRight)
					|| (moveDirection < 0 && tile.Slope == SlopeType.SlopeDownLeft))
				{
					return true;
				}
			}
		}

		return false;
	}

	internal static bool TryOpenBlockingDoor(NPC npc, int moveDirection)
	{
		if (moveDirection == 0)
		{
			return false;
		}

		int frontX = (int)((npc.Center.X + moveDirection * (npc.width / 2f + 4f)) / 16f);
		ReadOnlySpan<int> probeYs = [(int)(npc.Center.Y / 16f), (int)((npc.Bottom.Y - 12f) / 16f)];
		foreach (int frontY in probeYs)
		{
			if (!WorldGen.InWorld(frontX, frontY, 2))
			{
				continue;
			}

			Tile tile = Main.tile[frontX, frontY];
			if (!tile.HasUnactuatedTile)
			{
				continue;
			}

			if (tile.TileType == TileID.ClosedDoor && WorldGen.OpenDoor(frontX, frontY, moveDirection))
			{
				if (Main.netMode == NetmodeID.Server)
				{
					NetMessage.SendTileSquare(-1, frontX - 1, frontY - 2, 3, 5);
				}

				return true;
			}

			if (tile.TileType == TileID.TallGateClosed && WorldGen.ShiftTallGate(frontX, frontY, closing: false))
			{
				if (Main.netMode == NetmodeID.Server)
				{
					NetMessage.SendTileSquare(-1, frontX, frontY - 3, 1, 6);
				}

				return true;
			}
		}

		return false;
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
			if (Main.netMode != NetmodeID.MultiplayerClient && TryOpenBlockingDoor(NPC, (int)direction))
			{
				lastPatrolTurnX = float.NaN;
				return;
			}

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

	private void Face(int direction) =>
		FaceNpc(NPC, direction);

	private static void FaceNpc(NPC npc, int direction)
	{
		npc.direction = direction;
		// Terraria flips NPC sprites when spriteDirection is 1. This sprite faces right by default.
		npc.spriteDirection = -direction;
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
