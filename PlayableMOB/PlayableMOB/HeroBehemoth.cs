using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.hxd;
using dc.level;
using dc.pr;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled Behemoth ("Le Concierge" in the game data). Skills are
/// fetched by id, base AI is disabled and stats scale with the hero's
/// scrolls.
/// </summary>
public class HeroBehemoth : Behemoth
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private MonsterMovement.JumpState jumpMovement;
	private int errLogCd;

	public static HeroBehemoth? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldMobSkill? cc, shockWave, jump, blazeArmor;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		HeroBehemoth? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			m = new HeroBehemoth(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			((Entity)m).init();
			Utils.log("HeroBehemoth created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroBehemoth.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
			if (m != null) { try { m.destroy(); } catch { } }
			if (inst != null) { try { inst.destroy(); } catch { } inst = null; }
			PlayableMOB.activeMonster = null;
		}
	}

	private static void InjectMarker(Room room, string id, int cx, int cy, int width, int height)
	{
		bool flag = false;
		if (room.getMarker(StringUtils.AsHaxeString("CustomSpot"), StringUtils.AsHaxeString(id), new Ref<bool>(ref flag)) == null)
		{
			var m0 = Utils.copyMarker((dynamic)((dynamic)room.markers).getDyn(0));
			m0.kind = StringUtils.AsHaxeString("CustomSpot");
			m0.cx = cx; m0.cy = cy; m0.width = width; m0.height = height;
			m0.customId = StringUtils.AsHaxeString(id);
			room.markers.push((object)m0);
		}
	}

	public HeroBehemoth(Level lvl, int x, int y, int dmgTier, int lifeTier)
		: base(lvl, x, y, dmgTier, lifeTier) { }

	public override void giveAchievements() { }
	public override void giveHeadFeedback(dc.String h) { }
	public override void giveHeads() { }
	public override void tpHeroBackToTraining() { }

	void reset()
	{
		canTurn = true; canMove = true; curState = MobState.Idle; stateCd = 0;
	}

	public override void init()
	{
		// bossLevel gates which skills initSkills creates: <2 only cc,
		// <4 no jump, >=4 full kit (jump included). Force level 4 so the
		// leap attack is available.
		try { ((dc.en.mob.Boss)this).bossLevel = 4; } catch { }
		Utils.bossInit((dc.en.mob.Boss)this);
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }

		cc = GetSkill("cc");
		shockWave = GetSkill("shockWave");
		jump = GetSkill("jump");
		blazeArmor = GetSkill("blazeArmor");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);

		Hijack(cc, MobState.ShieldSlash, 0.5);
		Hijack(shockWave, MobState.ShieldBash, 0.7);
		Hijack(jump, MobState.Slash1, 0.6);
		Hijack(blazeArmor, MobState.Slash2, 0.8);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = null; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroBehemoth init done: skills="
			+ (cc != null ? "cc" : "-") + "/"
			+ (shockWave != null ? "shockWave" : "-") + "/"
			+ (jump != null ? "jump" : "-") + "/"
			+ (blazeArmor != null ? "blazeArmor" : "-"));
	}

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	private void Hijack(OldMobSkill? sk, MobState st, double cd)
	{
		if (sk == null) return;
		// All Behemoth skills are manual=false in the CDB, so OldMobSkill
		// auto-casts them whenever the target is in range (the hidden hero is
		// right on top of the boss) — that made it attack on its own. Force
		// manual so only the player triggers skills.
		try { sk.manual = true; } catch { }
		HlAction origStart = sk.dynOnChargeStart;
		sk.dynOnChargeStart = (HlAction)delegate { origStart?.Invoke(); canTurn = false; canMove = false; };
		HlAction<double> origInterrupt = sk.dynOnInterrupt;
		sk.dynOnInterrupt = delegate(double r) { origInterrupt?.Invoke(r); reset(); };
		HlAction<double> origExecute = sk.dynOnExecute;
		sk.dynOnExecute = delegate(double r) { origExecute?.Invoke(r); curState = st; stateCd = cd; };
	}

	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroBehemoth: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBehemoth base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void postUpdate()
	{
		try { base.postUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBehemoth base.postUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void fixedUpdate()
	{
		if (((Entity)this).destroyed) return;
		try { base.fixedUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBehemoth base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		bool charging = (cc != null && cc.chargeF > 0)
			|| (shockWave != null && shockWave.chargeF > 0)
			|| (jump != null && jump.chargeF > 0)
			|| (blazeArmor != null && blazeArmor.chargeF > 0);
		if (!charging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUse("J/cc", cc);
			if (SkillInput.Take(this, 2)) TryUse("K/shockWave", shockWave);
			if (SkillInput.Take(this, 3)) TryUse("L/jump", jump);
			if (SkillInput.Take(this, 4)) TryUse("U/blazeArmor", blazeArmor);
		}

		if (canMove && !((Entity)this).moveBlocked())
		{
			if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).dx = 0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).dx = -0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
		}
		MonsterMovement.ApplyJump(this, keys, ref jumpMovement, canMove && !moveBlocked());
	}

	private void TryUse(string label, OldMobSkill? sk)
	{
		Utils.SyncHeroToFront((Entity)this);
		if (sk == null) { Utils.log("HeroBehemoth: " + label + " pressed but skill not loaded"); return; }
		try
		{
			bool ready = sk.isReady();
			bool ok = Utils.PreparePlayerSkill(sk, aimAtOwnerTarget: true);
			Utils.log("HeroBehemoth: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
		}
		catch (Exception ex)
		{
			Utils.log("HeroBehemoth: " + label + " FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			try { sk.interrupt(); } catch { }
			reset();
		}
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		cc?.interrupt(); shockWave?.interrupt(); jump?.interrupt(); blazeArmor?.interrupt();
		base.onDie();
	}

	public override void destroy() { inst = null; base.destroy(); }
}
