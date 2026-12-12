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
/// Player-controlled Gardener Boss. Skills fetched by id; base AI disabled;
/// stats scale with scrolls. Requires the battleZone marker (its update chain
/// dereferences battleZone.cx).
/// </summary>
public class HeroGardenerBoss : GardenerBoss
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private MonsterMovement.JumpState jumpMovement;
	private int errLogCd;

	public static HeroGardenerBoss? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldMobSkill? hoe, pitchFork, sickleA, sickleB, shovel, shovelUp, vine, stomp;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			var m = new HeroGardenerBoss(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			// GardenerBoss.initSkills() calls initRoomInfos() which reads the
			// battleZone marker from bossRoom BEFORE Utils.bossInit assigns it.
			// Point it at the spawn room (where we injected the marker) first.
			m.bossRoom = roomAt;
			Utils.bossInit((dc.en.mob.Boss)m);
			m.playerInit();
			// Lift the boss slightly so its feet do not sink into the floor.
			try { ((Entity)m).cy = ((Entity)hero).cy - 2; } catch { }
			Utils.log("HeroGardenerBoss created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroGardenerBoss.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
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

	public HeroGardenerBoss(Level lvl, int x, int y, int dmgTier, int lifeTier)
		: base(lvl, x, y, dmgTier, lifeTier) { }

	public override void giveAchievements() { }
	public override void giveHeadFeedback(dc.String h) { }
	public override void giveHeads() { }
	public override void tpHeroBackToTraining() { }

	void reset()
	{
		canTurn = true; canMove = true; curState = MobState.Idle; stateCd = 0;
	}

	public void playerInit()
	{
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }

		hoe = GetSkill("hoe");
		pitchFork = GetSkill("pitchForkAtk");
		sickleA = GetSkill("sickleAtkA");
		sickleB = GetSkill("sickleAtkB");
		shovel = GetSkill("shovel");
		shovelUp = GetSkill("shovelUp");
		vine = GetSkill("vineAtk");
		stomp = GetSkill("stomp");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);

		Hijack(hoe, MobState.ShieldSlash, 0.5);
		Hijack(pitchFork, MobState.ShieldBash, 0.6);
		Hijack(sickleA, MobState.Slash1, 0.5);
		Hijack(sickleB, MobState.Slash2, 0.5);
		Hijack(shovel, MobState.ShieldSlash, 0.6);
		Hijack(shovelUp, MobState.ShieldBash, 0.6);
		Hijack(vine, MobState.Slash1, 0.7);
		Hijack(stomp, MobState.Slash2, 0.8);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = dc.pr.Game.Class.ME.hero; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroGardenerBoss init done: skills="
			+ (hoe != null ? "hoe" : "-") + "/"
			+ (pitchFork != null ? "pitchFork" : "-") + "/"
			+ (sickleA != null ? "sickleA" : "-") + "/"
			+ (sickleB != null ? "sickleB" : "-") + "/"
			+ (shovel != null ? "shovel" : "-") + "/"
			+ (shovelUp != null ? "shovelUp" : "-") + "/"
			+ (vine != null ? "vine" : "-") + "/"
			+ (stomp != null ? "stomp" : "-"));
	}

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroGardenerBoss: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroGardenerBoss base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	private void Hijack(OldMobSkill? sk, MobState st, double cd)
	{
		if (sk == null) return;
		HlAction origStart = sk.dynOnChargeStart;
		sk.dynOnChargeStart = (HlAction)delegate { origStart?.Invoke(); canTurn = false; canMove = false; };
		HlAction<double> origInterrupt = sk.dynOnInterrupt;
		sk.dynOnInterrupt = delegate(double r) { origInterrupt?.Invoke(r); reset(); };
		HlAction<double> origExecute = sk.dynOnExecute;
		sk.dynOnExecute = delegate(double r) { origExecute?.Invoke(r); curState = st; stateCd = cd; };
	}

	public override void fixedUpdate()
	{
		if (((Entity)this).destroyed) return;
		try { base.fixedUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroGardenerBoss base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		bool charging = (hoe != null && hoe.chargeF > 0)
			|| (pitchFork != null && pitchFork.chargeF > 0)
			|| (sickleA != null && sickleA.chargeF > 0)
			|| (sickleB != null && sickleB.chargeF > 0)
			|| (shovel != null && shovel.chargeF > 0)
			|| (shovelUp != null && shovelUp.chargeF > 0)
			|| (vine != null && vine.chargeF > 0)
			|| (stomp != null && stomp.chargeF > 0);
		if (!charging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUse("J/hoe", hoe);
			if (SkillInput.Take(this, 2)) TryUse("K/pitchFork", pitchFork);
			if (SkillInput.Take(this, 3)) TryUse("L/sickleA", sickleA);
			if (SkillInput.Take(this, 4)) TryUse("U/sickleB", sickleB);
			if (SkillInput.Take(this, 5)) TryUse("I/shovel", shovel);
			if (SkillInput.Take(this, 6)) TryUse("H/shovelUp", shovelUp);
			if (SkillInput.Take(this, 7)) TryUse("X/vine", vine);
			if (SkillInput.Take(this, 8)) TryUse("C/stomp", stomp);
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
		if (sk == null) { Utils.log("HeroGardenerBoss: " + label + " pressed but skill not loaded"); return; }
		bool ready = sk.isReady();
		bool ok = Utils.PreparePlayerSkill(sk, aimAtOwnerTarget: true);
		Utils.log("HeroGardenerBoss: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		hoe?.interrupt(); pitchFork?.interrupt(); sickleA?.interrupt(); sickleB?.interrupt();
		shovel?.interrupt(); shovelUp?.interrupt(); vine?.interrupt(); stomp?.interrupt();
		base.onDie();
	}

	public override void destroy() { inst = null; base.destroy(); }
}
