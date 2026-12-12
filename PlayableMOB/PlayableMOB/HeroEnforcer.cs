using System;
using System.Collections.Generic;
using Hashlink.Marshaling;
using Hashlink.Proxy.Objects;
using Hashlink.Virtuals;
using dc.libs.heaps.slib;
using dc.haxe.ds;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.level;
using dc.pr;
using dc.tool;
using dc.tool.skill;

namespace PlayableMOB;

public class HeroEnforcer : Enforcer
{
	private bool canTurn = true;

	private bool canMove = true;

	private MobState curState = MobState.Idle;

	private double stateCd = 0.0;

	private MonsterMovement.JumpState jumpMovement;

	public static HeroEnforcer? inst { get; private set; }

	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	// Skill references from oldSkills array
	private OldMobSkill? shieldBashSkill;
	private OldMobSkill? shieldedSlashSkill;
	private OldMobSkill? shieldlessSlash1Skill;
	private OldMobSkill? shieldlessSlash2Skill;

	// Saved original callbacks
	private HlFunc<bool>? shieldBash_origCanUse;
	private HlFunc<bool>? shieldedSlash_origCanUse;

	public static void create(Hero hero)
	{
		if (inst == null)
		{
			HeroEnforcer heroEnforcer = new HeroEnforcer(Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)heroEnforcer).dir = ((Entity)hero).dir;
			((Entity)heroEnforcer).init();
		}
	}

	public HeroEnforcer(Level lvl, int x, int y, int dmgTier, int lifeTier)
		: base(lvl, x, y, dmgTier, lifeTier)
	{
	}

	public void reset()
	{
		canTurn = true;
		canMove = true;
		curState = MobState.Idle;
		stateCd = 0.0;
		jumpMovement = default;
		if (shieldBashSkill != null)
		{
			shieldBashSkill.coolDownF = 0.0;
		}
		if (shieldedSlashSkill != null)
		{
			shieldedSlashSkill.coolDownF = 0.0;
		}
		if (shieldlessSlash1Skill != null)
		{
			shieldlessSlash1Skill.coolDownF = 0.0;
		}
		if (shieldlessSlash2Skill != null)
		{
			shieldlessSlash2Skill.coolDownF = 0.0;
		}
	}

	public override void onReload()
	{
		dc.tool.Cooldown cd = ((Entity)this).cd;
		if (cd != null)
		{
			cd.init((HlAction<dc.String, int>)((Entity)this).onCooldownEnd);
		}
		((Entity)this).init();
		if (!PlayableMOB.config.Value.enabled)
		{
			((Entity)this).destroy();
		}
	}

	public override void init()
	{
		Utils.mobInit((dc.en.Mob)this);

		shieldBashSkill = Utils.FindOldSkill(this, "shieldBash") as OldMobSkill;
		shieldedSlashSkill = Utils.FindOldSkill(this, "shieldedSlash") as OldMobSkill;
		shieldlessSlash1Skill = Utils.FindOldSkill(this, "shieldlessSlash1") as OldMobSkill;
		shieldlessSlash2Skill = Utils.FindOldSkill(this, "shieldlessSlash2") as OldMobSkill;

		// Hijack canUse: shield skills only when shielded
		if (shieldBashSkill != null)
		{
			shieldBash_origCanUse = shieldBashSkill.canUse;
			shieldBashSkill.canUse = new HlFunc<bool>(() => base.shielded);
		}
		if (shieldedSlashSkill != null)
		{
			shieldedSlash_origCanUse = shieldedSlashSkill.canUse;
			shieldedSlashSkill.canUse = new HlFunc<bool>(() => base.shielded);
		}

		// Set team to player's team
		((Entity)this).set_team(Game.Class.ME.curLevel.teamHero);

		// Hijack interrupt/execute callbacks
		HijackInterrupt(shieldBashSkill);
		HijackInterrupt(shieldedSlashSkill);
		HijackInterrupt(shieldlessSlash1Skill);
		HijackInterrupt(shieldlessSlash2Skill);

		HijackExecute(shieldBashSkill, MobState.ShieldBash);
		HijackExecute(shieldedSlashSkill, MobState.ShieldSlash);
		HijackExecute(shieldlessSlash1Skill, MobState.Slash1);
		HijackExecute(shieldlessSlash2Skill, MobState.Slash2);

		reset();
		inst = this;
		PlayableMOB.activeMonster = (Entity)this;
	}

	private void HijackInterrupt(OldMobSkill? skill)
	{
		if (skill == null) return;
		HlAction<double> orig = skill.dynOnInterrupt;
		skill.dynOnInterrupt = delegate(double ratio)
		{
			orig?.Invoke(ratio);
			reset();
		};
	}

	private void HijackExecute(OldMobSkill? skill, MobState state)
	{
		if (skill == null) return;
		HlAction<double> orig = skill.dynOnExecute;
		skill.dynOnExecute = delegate(double ratio)
		{
			orig?.Invoke(ratio);
			curState = state;
			stateCd = 0.5; // Auto-reset after 0.5s
		};
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		if (((Entity)this).destroyed) return;
		base.fixedUpdate();

		if (!PlayableMOB.config.Value.enabled)
			return;

		if (curState == MobState.Dead)
			return;

		if (((Entity)this).isUnconscious())
		{
			reset();
			return;
		}

		// State auto-reset via timer
		bool anyCharging = false;
		if (shieldBashSkill != null && shieldBashSkill.chargeF > 0.0) anyCharging = true;
		if (shieldedSlashSkill != null && shieldedSlashSkill.chargeF > 0.0) anyCharging = true;
		if (shieldlessSlash1Skill != null && shieldlessSlash1Skill.chargeF > 0.0) anyCharging = true;
		if (shieldlessSlash2Skill != null && shieldlessSlash2Skill.chargeF > 0.0) anyCharging = true;

		if (!anyCharging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0; // Decrement by frame time
			if (stateCd <= 0.0)
			{
				reset();
			}
		}

		if (curState == MobState.Idle)
		{
			var slash = base.shielded ? shieldedSlashSkill : shieldlessSlash1Skill;
			if (slash != null && SkillInput.Take(this, 1))
			{
				Utils.PreparePlayerSkill(slash);
			}
			if (base.shielded && shieldBashSkill != null && SkillInput.Take(this, 2))
			{
				Utils.PreparePlayerSkill(shieldBashSkill);
			}
		}

		// Movement — getMoveSpeedMul() already includes shield/unshielded speed diff
		if (canMove && !((Entity)this).moveBlocked() && !isCrouched())
		{
			if (Utils.held(keys["right"]))
			{
				((Entity)this).dir = 1;
				((Entity)this).dx = 0.15 * base.getMoveSpeedMul();
			}
			else if (Utils.held(keys["left"]))
			{
				((Entity)this).dir = -1;
				((Entity)this).dx = -0.15 * base.getMoveSpeedMul();
			}
		}

		// Jump: W key — press to jump, hold for extra height
		MonsterMovement.ApplyJump(this, keys, ref jumpMovement, canMove && !moveBlocked());
	}

	public override void onDie()
	{
		curState = MobState.Dead;
		canTurn = false;
		canMove = false;
		shieldBashSkill?.interrupt();
		shieldedSlashSkill?.interrupt();
		shieldlessSlash1Skill?.interrupt();
		shieldlessSlash2Skill?.interrupt();
		base.onDie();
	}

	public override void destroy()
	{
		inst = null;
		base.destroy();
	}

	public bool isCrouched()
	{
		return Utils.held(keys["down"]) && MonsterMovement.IsOnGround(this);
	}
}
