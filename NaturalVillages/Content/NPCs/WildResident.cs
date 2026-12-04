using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NaturalVillages.Common.Players;
using NaturalVillages.Common.Systems;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace NaturalVillages.Content.NPCs;

public sealed class WildResident : ModNPC
{
	internal const int HitboxWidth = 18;
	internal const int HitboxHeight = 38;
	private const int BaseLifeMax = 120;
	private const int BaseDefense = 6;
	private const int WalkingFrames = 3;
	private const float JumpSpeed = -7.4f;

	private VillageBiome residentStyle = VillageBiome.Forest;
	private byte visualSeed;
	private Vector2? moveTarget;
	private bool managedBySystem;
	private int jumpDelay;
	private int patrolPauseTicks;
	private float lastPatrolTurnX = float.NaN;
	private int monsterHitImmunityTicks;

	internal VillageBiome ResidentStyle => residentStyle;
	internal byte VisualSeed => visualSeed;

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

	public override bool CheckActive() => false;

	public override bool CanBeHitByNPC(NPC attacker) => VillageRaidGlobalNPC.CanMonsterDamageResident(attacker);

	public override bool? CanBeHitByItem(Player player, Item item) => CanBeAttackedBy(player);

	public override bool? CanBeHitByProjectile(Projectile projectile)
	{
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

	internal bool TryTakeMonsterContactHit(NPC monster)
	{
		if (monsterHitImmunityTicks > 0 || !VillageRaidGlobalNPC.CanMonsterDamageResident(monster))
		{
			return false;
		}

		monsterHitImmunityTicks = 45;
		return true;
	}

	public override void OnKill()
	{
		if (Main.netMode != NetmodeID.MultiplayerClient)
		{
			VillageSystem.OnWildResidentKilled(this);
		}
	}

	private static bool CanBeAttackedBy(Player? player) =>
		player is { active: true, dead: false } && VillagePlayer.CanHostileVillagers(player);

	internal void MarkSystemManaged() => managedBySystem = true;

	public void SetWildIdentity(VillageBiome style, byte seed)
	{
		bool changed = residentStyle != style || visualSeed != seed;
		if (!changed)
		{
			return;
		}

		residentStyle = style;
		visualSeed = seed;
		NPC.netUpdate = true;
	}

	public void SetMoveTarget(Vector2? target)
	{
		if (moveTarget != target)
		{
			moveTarget = target;
			NPC.netUpdate = true;
		}
	}

	public override void SendExtraAI(BinaryWriter writer)
	{
		writer.Write((byte)residentStyle);
		writer.Write(visualSeed);
		writer.Write(moveTarget.HasValue);
		if (moveTarget is Vector2 target)
		{
			writer.Write(target.X);
			writer.Write(target.Y);
		}
	}

	public override void ReceiveExtraAI(BinaryReader reader)
	{
		int rawStyle = reader.ReadByte();
		residentStyle = Enum.IsDefined((VillageBiome)rawStyle) ? (VillageBiome)rawStyle : VillageBiome.Forest;
		visualSeed = reader.ReadByte();
		moveTarget = reader.ReadBoolean() ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null;
	}

	public override Color? GetAlpha(Color drawColor)
	{
		Color biomeTint = VillageBiomeCatalog.Get(residentStyle).OutfitTint;
		return new Color(
			(byte)(drawColor.R * biomeTint.R / 255),
			(byte)(drawColor.G * biomeTint.G / 255),
			(byte)(drawColor.B * biomeTint.B / 255),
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

		Color hatColor = MultiplyColor(ShiftHue(spec.HatColor, visualSeed), drawColor);
		int hatHeight = (visualSeed % 2) == 0 ? 4 : 2;
		int hatWidth = NPC.width + 2;
		Rectangle hatRect = new((int)drawPos.X - 1, (int)drawPos.Y - 2, hatWidth, hatHeight);
		spriteBatch.Draw(pixel, hatRect, hatColor);

		Color scarfColor = MultiplyColor(spec.ScarfColor, drawColor);
		Rectangle scarfRect = new((int)drawPos.X + 2, (int)drawPos.Y + 12, NPC.width - 4, 3);
		spriteBatch.Draw(pixel, scarfRect, scarfColor);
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
		NPC.stairFall = false;
		if (NPC.spriteDirection == 0)
		{
			Face(NPC.ai[2] < 0 ? -1 : 1);
		}

		if (jumpDelay > 0)
		{
			jumpDelay--;
		}

		if (monsterHitImmunityTicks > 0)
		{
			monsterHitImmunityTicks--;
		}

		if (!managedBySystem && Main.netMode != NetmodeID.MultiplayerClient)
		{
			managedBySystem = true;
			VillageSystem.AdoptSpawnedWildResident(this);
		}

		if (moveTarget is Vector2 target)
		{
			WalkTowards(target, 1.25f);
			return;
		}

		Patrol();
	}

	private void WalkTowards(Vector2 feet, float speed)
	{
		Vector2 difference = feet - NPC.Bottom;
		NPC.stairFall = difference.Y > 6f;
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

		if (NPC.velocity.X != 0)
		{
			Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);
			if (NPC.collideX && Main.netMode != NetmodeID.MultiplayerClient)
			{
				TryOpenBlockingDoor(Math.Sign(NPC.velocity.X));
			}
		}

		bool wantsJump = difference.Y < -10f || (NPC.collideX && NPC.velocity.X != 0);
		bool wantsSwim = NPC.wet && (difference.Y < -8f || (NPC.collideX && NPC.velocity.X != 0));
		if (jumpDelay == 0 && (NPC.collideY && wantsJump || wantsSwim)
			&& ResidentPhysics.HasClearance(NPC.position - new Vector2(0, 12), NPC.width, NPC.height))
		{
			NPC.velocity.Y = JumpSpeed;
			jumpDelay = wantsSwim ? 14 : 18;
		}
	}

	private void TryOpenBlockingDoor(int moveDirection)
	{
		int frontX = (int)((NPC.Center.X + moveDirection * (NPC.width / 2f + 4f)) / 16f);
		int frontY = (int)(NPC.Center.Y / 16f);
		if (!WorldGen.InWorld(frontX, frontY, 2))
		{
			return;
		}

		Tile tile = Main.tile[frontX, frontY];
		if (!tile.HasUnactuatedTile)
		{
			return;
		}

		if (tile.TileType == TileID.ClosedDoor && WorldGen.OpenDoor(frontX, frontY, moveDirection)
			&& Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, frontX - 1, frontY - 2, 3, 5);
		}
		else if (tile.TileType == TileID.TallGateClosed && WorldGen.ShiftTallGate(frontX, frontY, closing: false)
			&& Main.netMode == NetmodeID.Server)
		{
			NetMessage.SendTileSquare(-1, frontX, frontY - 3, 1, 6);
		}
	}

	private void Patrol()
	{
		float minX = NPC.ai[0];
		float maxX = NPC.ai[1];
		if (maxX <= minX)
		{
			minX = 40f * 16f;
			maxX = (Main.maxTilesX - 40f) * 16f;
		}

		const float patrolMargin = 8f;
		if (NPC.Center.X < minX - patrolMargin || NPC.Center.X > maxX + patrolMargin)
		{
			patrolPauseTicks = 0;
			lastPatrolTurnX = float.NaN;
			float returnX = Math.Clamp(NPC.Center.X, minX, maxX);
			WalkTowards(new Vector2(returnX, NPC.Bottom.Y), 1.25f);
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
		if (NPC.Center.X <= minX)
		{
			direction = 1;
			hitBoundary = NPC.ai[2] < 0;
		}
		else if (NPC.Center.X >= maxX)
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
		NPC.velocity.X = direction * 0.85f;
	}

	private void Face(int direction)
	{
		NPC.direction = direction;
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
