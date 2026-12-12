using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.en.mob.boss.death;
using dc.hxd;
using dc.level;
using dc.pr;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled Death (Castlevania DLC boss). Skills are read from
/// Death's own public fields; base AI is disabled, stats scale with scrolls.
/// </summary>
public class HeroDeath : Death
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private int jumpHoldFrames;
	private int errLogCd;

	public static HeroDeath? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldMobSkill? scytheCombo, bigDown, bigUp, throwScythe, soulShot, soulBlast, soulUltimate;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		HeroDeath? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			m = new HeroDeath(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			// Death.init() -> base.init() overwrites bossRoom with
			// getBossRoom() (the level's "Boss"-typed room if one exists).
			// Resolve that room BEFORE init and inject the arena markers
			// there, or the arena reads fail with "Null access .cx".
			Room bossTarget = roomAt;
			try { bossTarget = ((Boss)m).getBossRoom() ?? roomAt; } catch { }
			InjectMarker(bossTarget, "battleZone", 0, 0, 100, 100);
			// Death's fight setup (Death.init) reads arenaLeft/arenaRight
			// markers from bossRoom and crashes without them.
			InjectMarker(bossTarget, "arenaLeft", 1, System.Math.Max(1, bossTarget.hei - 2), 1, 1);
			InjectMarker(bossTarget, "arenaRight", System.Math.Max(2, bossTarget.wid - 1), System.Math.Max(1, bossTarget.hei - 2), 1, 1);
			// Death needs its own init(): it sets up phases, arena bounds and
			// level-up steps (movementUpdate/scytheThrow crash without them).
			m.bossRoom = bossTarget;
			((Entity)m).init();
			m.playerInit();
			// Death.init() repositions the boss into its arena (far to the
			// right). Pull it back to the hero's spot so the transformation
			// happens where the player stands.
			try { ((Entity)m).cx = ((Entity)hero).cx; } catch { }
			try { ((Entity)m).cy = ((Entity)hero).cy; } catch { }
			Utils.log("HeroDeath created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroDeath.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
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

	public HeroDeath(Level lvl, int x, int y, int dmgTier, int lifeTier)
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
		try { ((dc.en.mob.Boss)this).removeFlawlessLoots(); } catch { }
		try { ((dc.en.mob.Boss)this).ready = true; } catch { }
		try { ((dc.en.mob.Boss)this).cameraTrackingDisabled = true; } catch { }
		// Stop the auto teleport/movement AI: clear arena destinations.
		try
		{
			dynamic dests = (dynamic)availableDests;
			if (dests != null) dests.splice(0, (int)((dynamic)dests).length);
		}
		catch { }
		// Death.movementUpdate() hovers toward the tracked hero every frame;
		// combined with hero tracking that makes Death float away forever.
		// movementUpdate() returns early while cd 1602224128 exists, so pin it
		// and let the player control dx/dy directly.
		try
		{
			var cd = ((Entity)this).cd;
			if (cd != null)
			{
				var cdInst = new dc.tool._Cooldown.CdInst(1602224128, 99999.0 * cd.baseFps);
				cd.fastCheck.set(1602224128, cdInst);
				cd.cdList.push((object)cdInst);
			}
		}
		catch (Exception ex) { Utils.log("HeroDeath hover lock FAILED: " + ex); }

		scytheCombo = this.scytheCombo ?? GetSkill("scytheCombo");
		bigDown = this.bigScytheAtkDown ?? GetSkill("bigScytheAtkDown");
		bigUp = this.bigScytheAtkUp ?? GetSkill("bigScytheAtkUp");
		throwScythe = this.scytheThrow ?? GetSkill("scytheThrow");
		soulShot = this.soulShot ?? GetSkill("soulShot");
		soulBlast = this.soulBlast ?? GetSkill("soulBlast");
		soulUltimate = this.soulUltimate ?? GetSkill("soulUltimate");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);

		Hijack(scytheCombo, MobState.ShieldSlash, 0.5);
		Hijack(bigDown, MobState.ShieldBash, 0.6);
		Hijack(bigUp, MobState.Slash1, 0.6);
		Hijack(throwScythe, MobState.Slash2, 0.6);
		Hijack(soulShot, MobState.ShieldSlash, 0.5);
		Hijack(soulBlast, MobState.Slash1, 0.7);
		Hijack(soulUltimate, MobState.Slash2, 0.9);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = dc.pr.Game.Class.ME.hero; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroDeath init done: skills="
			+ (scytheCombo != null ? "scytheCombo" : "-") + "/"
			+ (bigDown != null ? "bigScytheDown" : "-") + "/"
			+ (bigUp != null ? "bigScytheUp" : "-") + "/"
			+ (throwScythe != null ? "scytheThrow" : "-") + "/"
			+ (soulShot != null ? "soulShot" : "-") + "/"
			+ (soulBlast != null ? "soulBlast" : "-") + "/"
			+ (soulUltimate != null ? "soulUltimate" : "-"));
	}

	public override void behaviourAi() { }

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroDeath: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDeath base.preUpdate FAILED: " + ex); errLogCd = 300; }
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
			if (errLogCd <= 0) { Utils.log("HeroDeath base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		bool charging = (scytheCombo != null && scytheCombo.chargeF > 0)
			|| (bigDown != null && bigDown.chargeF > 0)
			|| (bigUp != null && bigUp.chargeF > 0)
			|| (throwScythe != null && throwScythe.chargeF > 0)
			|| (soulShot != null && soulShot.chargeF > 0)
			|| (soulBlast != null && soulBlast.chargeF > 0)
			|| (soulUltimate != null && soulUltimate.chargeF > 0);
		if (!charging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUse("J/scytheCombo", scytheCombo);
			if (SkillInput.Take(this, 2)) TryUse("K/bigScytheDown", bigDown);
			if (SkillInput.Take(this, 3)) TryUse("L/bigScytheUp", bigUp);
			if (SkillInput.Take(this, 4)) TryUse("U/scytheThrow", throwScythe);
			if (SkillInput.Take(this, 5)) TryUse("I/soulShot", soulShot);
			if (SkillInput.Take(this, 6)) TryUse("H/soulBlast", soulBlast);
			if (SkillInput.Take(this, 7)) TryUse("X/soulUltimate", soulUltimate);
		}

		if (canMove && !((Entity)this).moveBlocked())
		{
			if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).dx = 0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).dx = -0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			// Death is a flying boss: W/S give free vertical movement instead
			// of the ground jump logic (which never triggers while airborne).
			if (Utils.held(keys["jump"])) ((Entity)this).dy = -0.3;
			else if (Utils.held(keys["down"])) ((Entity)this).dy = 0.3;
			else ((Entity)this).dy = 0;
		}
	}

	private void TryUse(string label, OldMobSkill? sk)
	{
		Utils.SyncHeroToFront((Entity)this);
		if (sk == null) { Utils.log("HeroDeath: " + label + " pressed but skill not loaded"); return; }
		bool ready = sk.isReady();
		bool ok = Utils.PreparePlayerSkill(sk, aimAtOwnerTarget: true);
		Utils.log("HeroDeath: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		scytheCombo?.interrupt(); bigDown?.interrupt(); bigUp?.interrupt(); throwScythe?.interrupt();
		soulShot?.interrupt(); soulBlast?.interrupt(); soulUltimate?.interrupt();
		base.onDie();
	}

	public override void destroy() { inst = null; base.destroy(); }
}
