using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.bu;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.hxd;
using dc.level;
using dc.pr;
using dc.tool;
using dc.tool.atk;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled Beholder.
///
/// The vanilla skills are wired to the boss arena / AI: the dash reads AI
/// target points, the shock relies on a shockArea that only exists on
/// bossLevel >= 3, and the tentacles spawn from BossDoor markers. Only the
/// spike volleys are self-contained once their counter fields are seeded,
/// so the key mapping is:
	///   J dash (custom: physics dash + path damage)
	///   K spikesShoot (custom: full-circle spike volley)
	///   L tentacles (custom: front slam)
	///   U megaSpikesShoot (custom: forward spike fan aimed at the hero)
	///   I shock (custom: AoE around the eye)
/// </summary>
public class HeroBeholder : Beholder
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private int errLogCd;
	private bool dashActive;
	private int dashFrames;
	// I/shock: multi-pulse channel (charge -> several expanding shocks).
	private bool shockActive;
	private int shockFrame;
	private int shockPulsesDone;
	private const int ShockPulseInterval = 15; // 0.25s between pulses at 60fps
	private const int ShockMaxPulses = 4;
	private const int ShockTotalFrames = 84;  // ~1.4s full channel
	// U/megaSpikesShoot: the vanilla release pans the camera to the eye's
	// anchor AND zooms in (0.5); restore the zoom after a short while.
	private int zoomRestoreFrames;

	public static HeroBeholder? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? spikesShoot, megaSpikesShoot;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		HeroBeholder? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			m = new HeroBeholder(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			Utils.bossInit((dc.en.mob.Boss)m);
			m.playerInit();
			Utils.log("HeroBeholder created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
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

	public HeroBeholder(Level lvl, int x, int y, int dmgTier, int lifeTier)
		: base(lvl, x, y, dmgTier, lifeTier) { }

	public override void giveAchievements() { }
	public override void giveHeadFeedback(dc.String h) { }
	public override void giveHeads() { }
	public override void tpHeroBackToTraining() { }

	void reset()
	{
		canTurn = true; canMove = true; curState = MobState.Idle; stateCd = 0;
		dashActive = false;
		shockActive = false; shockFrame = 0; shockPulsesDone = 0;
	}

	public void playerInit()
	{
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }
		// Beholder.init() normally creates rseed; that init is skipped here so
		// any code reading rseed.seed would null-crash. Seed it from the level.
		try { rseed = new dc.libs.Rand(((Entity)this)._level.map.seed); } catch { }
		// Beholder.fixedUpdate runs its inline boss AI after base.fixedUpdate
		// whenever ready==true. Keep the fight unstarted so the AI stays
		// dormant and the player is the only one who triggers skills.
		try { ((dc.en.mob.Boss)this).ready = false; } catch { }
		// The custom spike volleys use these counters (normally seeded by
		// Beholder.init()); the vanilla shootSpikes/megaSpikesShoot paths are
		// never started because their onCooldownEnd crashes outside the
		// boss fight (Null access .cx).
		try { numSpikesThrowed = 4; } catch { }
		try { curNumShootSpikes = 4; } catch { }
		// initialX/initialY (pixel coords) normally come from the arena
		// loader; the vanilla megaSpikesShoot moves the camera there. Seed
		// them with the spawn point so the U camera pan still works.
		try
		{
			if (initialX == 0.0 && initialY == 0.0)
			{
				initialX = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
				initialY = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0;
			}
		}
		catch { }

		spikesShoot = GetSkill("spikesShoot");
		megaSpikesShoot = GetSkill("megaSpikesShoot");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = dc.pr.Game.Class.ME.hero; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroBeholder init done: skills="
			+ "dash(custom)/" + (spikesShoot != null ? "spikesShoot" : "-") + "(custom)/"
			+ "tentacles(custom)/" + (megaSpikesShoot != null ? "megaSpikesShoot" : "-") + "(custom)/"
			+ "shock(custom)");
	}

	private OldSkill? GetSkill(string id)
	{
		try { return ((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroBeholder: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBeholder base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	private void Hijack(OldSkill? sk, MobState st, double cd)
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
			if (errLogCd <= 0) { Utils.log("HeroBeholder base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		if (curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		// Custom dash: physics forward dash with path damage.
		if (dashActive)
		{
			((Entity)this).dx = ((Entity)this).dir * 0.8;
			HitFront(140.0, 60.0);
			if (--dashFrames <= 0)
			{
				dashActive = false;
				reset();
			}
		}

		// I/shock channel: periodic expanding electric pulses while active.
		if (shockActive)
		{
			shockFrame++;
			if (shockFrame % ShockPulseInterval == 0 && shockPulsesDone < ShockMaxPulses)
			{
				DoShockPulse(shockPulsesDone);
				shockPulsesDone++;
			}
			if (shockFrame >= ShockTotalFrames) shockActive = false;
		}

		// Restore the camera zoom a couple of seconds after U was released.
		if (zoomRestoreFrames > 0)
		{
			zoomRestoreFrames--;
			if (zoomRestoreFrames == 0)
			{
				try
				{
					var vp = ((Entity)this)._level.viewport;
					if (vp != null) vp.zoomFromTo(vp.zoom, 1.0, 0.5, null);
				}
				catch { }
			}
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUseDash();
			if (SkillInput.Take(this, 2)) TryUseSpikes();
			if (SkillInput.Take(this, 3)) TryUseTentacles();
			if (SkillInput.Take(this, 4)) TryUseMegaSpikes();
			if (SkillInput.Take(this, 5)) TryUseShock();
		}

		// Full flight control: A/D horizontal, W/S vertical. Velocities are
		// always player-driven (zeroed when no key is held) so the base mob
		// AI can never push the eye around.
		if (canMove && !((Entity)this).moveBlocked())
		{
			if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).dx = 0.22 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).dx = -0.22 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else ((Entity)this).dx = 0;

			if (Utils.held(keys["jump"])) ((Entity)this).dy = -0.3;
			else if (Utils.held(keys["down"])) ((Entity)this).dy = 0.3;
			else ((Entity)this).dy = 0;
		}
		else
		{
			try { ((Entity)this).dx = 0; } catch { }
			try { ((Entity)this).dy = 0; } catch { }
		}

		// Keep the flying eye inside the current room.
		try
		{
			var map = ((Entity)this)._level.map;
			if (map != null)
			{
				Room room = map.getRoomAt(((Entity)this).cx, ((Entity)this).cy);
				if (room != null)
				{
					int minX = room.x + 1;
					int maxX = room.x + room.wid - 1;
					int minY = room.y + 1;
					int maxY = room.y + room.hei - 1;
					if (((Entity)this).cx < minX) ((Entity)this).cx = minX;
					if (((Entity)this).cx > maxX) ((Entity)this).cx = maxX;
					if (((Entity)this).cy < minY) ((Entity)this).cy = minY;
					if (((Entity)this).cy > maxY) ((Entity)this).cy = maxY;
				}
			}
		}
		catch { }
	}

	/// <summary>J: custom forward dash (the vanilla one needs AI target points).</summary>
	private void TryUseDash()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (dashActive) return;
		try
		{
			dashActive = true;
			dashFrames = 18; // ~0.3s
			canTurn = false; canMove = false;
			curState = MobState.ShieldBash; stateCd = 0.5;
			try { ((Entity)this)._level.fx.chargeDashBeholder(this, 1.0, radius * 2.0, 16711680); } catch { }
			Utils.log("HeroBeholder: J/dash custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: J/dash FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			reset();
		}
	}

	/// <summary>L: custom front tentacle slam (vanilla needs BossDoor markers).</summary>
	private void TryUseTentacles()
	{
		Utils.SyncHeroToFront((Entity)this);
		try
		{
			HitFront(130.0, 70.0);
			try
			{
				var fx = ((Entity)this)._level.fx;
				if (fx != null)
				{
					double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0 + ((Entity)this).dir * 60.0;
					double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
					fx.electricCharge(px, py, 16711680, 2.0);
				}
			}
			catch { }
			curState = MobState.Slash1; stateCd = 0.6;
			Utils.log("HeroBeholder: L/tentacles custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: L/tentacles FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			reset();
		}
	}

	/// <summary>
	/// I: custom multi-pulse shock around the eye. The vanilla shock is a
	/// channel that charges, warns, then releases several consecutive shock
	/// waves; the vanilla shockArea only exists on bossLevel >= 3, so this
	/// rebuilds the same multi-segment behaviour with the eye FX helpers.
	/// </summary>
	private void TryUseShock()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			try
			{
				var fx = ((Entity)this)._level.fx;
				if (fx != null)
				{
					fx.warningShockBeholder(px, py, 150.0, 15466502);
					fx.electricCharge(px, py, 15373589, 2.5);
				}
			}
			catch { }
			canTurn = false; canMove = false;
			shockActive = true; shockFrame = 0; shockPulsesDone = 0;
			curState = MobState.ShieldSlash; stateCd = 1.4;
			Utils.log("HeroBeholder: I/shock custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: I/shock FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			reset();
		}
	}

	/// <summary>One expanding electric pulse of the I/shock channel.</summary>
	private void DoShockPulse(int idx)
	{
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			double radius = 85.0 + idx * 35.0;
			HitRadius(px, py, radius);
			try
			{
				var fx = ((Entity)this)._level.fx;
				if (fx != null)
				{
					fx.shockBeholder(px, py, radius, 15373589, 15466502);
					fx.dispShockWave(px, py, radius, null, null);
					fx.electricCharge(px, py, 15373589, 2.0 + idx * 0.4);
				}
			}
			catch { }
			try { Utils.playEventOn("sfx/enm/enm_beholder_shot.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBeholder DoShockPulse FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	/// <summary>
	/// K: custom full-circle spike volley. Mirrors the vanilla shootSpikes()
	/// projectile pattern (numSpikesThrowed*2 spikes around the eye) without
	/// the arena/cooldown machinery that crashes outside the boss fight.
	/// </summary>
	private void TryUseSpikes()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			int n = 8;
			try { n = numSpikesThrowed * 2; if (n < 2) n = 2; } catch { }
			AttackData atk = AttackUtils.Class.createFromMob.Invoke((Entity)this, (object)4.0, null);
			bool offset = (curNumShootSpikes % 2) != 0;
			for (int i = 0; i < n; i++)
			{
				double ang = i * 2.0 * System.Math.PI / (double)n;
				if (offset) ang += System.Math.PI / (double)n;
				new BeholderSpike((Entity)this, atk, ang).init();
			}
			try
			{
				double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
				double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
				((Entity)this)._level.fx.electricCharge(px, py, 1826069, 2.0);
			}
			catch { }
			try { Utils.playEventOn("sfx/enm/enm_beholder_shot.wav", (Entity)this); } catch { }
			curState = MobState.ShieldSlash; stateCd = 0.7;
			Utils.log("HeroBeholder: K/spikesShoot custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: K/spikesShoot FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			reset();
		}
	}

	/// <summary>
	/// U: restores the original megaSpikesShoot fan pattern: numSpikesThrowed
	/// spikes at angle PI*(i+1)/(n+1) (the vanilla semicircle). The vanilla
	/// skill itself is never started because its cooldown-end handler crashes
	/// outside the boss fight (Null access .cx); only the vanilla fan shape is
	/// reproduced with the same spike projectile.
	/// </summary>
	private void TryUseMegaSpikes()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			// Original behaviour: pan the camera back to the eye's anchor
			// point and zoom in when the mega spike volley is released.
			try
			{
				var vp = ((Entity)this)._level.viewport;
				if (vp != null)
				{
					vp.goTo(initialX, initialY, null);
					vp.zoomFromTo(vp.zoom, 0.5, 0.5, null);
					zoomRestoreFrames = 150; // ~2.5s, then zoom back out
				}
			}
			catch { }
			AttackData atk = AttackUtils.Class.createFromMob.Invoke((Entity)this, (object)4.0, null);
			int n = 4;
			try { n = numSpikesThrowed; if (n < 2) n = 2; } catch { }
			for (int i = 0; i < n; i++)
			{
				// Original vanilla fan: PI*(i+1)/(n+1), i = 0..n-1.
				double ang = System.Math.PI * (i + 1) / (n + 1);
				new BeholderSpike((Entity)this, atk, ang).init();
			}
			try { ((Entity)this)._level.fx.electricCharge(px, py, 1826069, 2.0); } catch { }
			try { Utils.playEventOn("sfx/enm/enm_beholder_shot.wav", (Entity)this); } catch { }
			curState = MobState.Slash2; stateCd = 0.9;
			Utils.log("HeroBeholder: U/megaSpikesShoot custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: U/megaSpikesShoot FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			reset();
		}
	}

	private void TryUse(string label, OldSkill? sk)
	{
		Utils.SyncHeroToFront((Entity)this);
		if (sk == null) { Utils.log("HeroBeholder: " + label + " pressed but skill not loaded"); return; }
		try
		{
			bool ready = sk.isReady();
			bool ok = Utils.PreparePlayerSkill(sk);
			Utils.log("HeroBeholder: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
		}
		catch (Exception ex)
		{
			Utils.log("HeroBeholder: " + label + " FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			try { sk.interrupt(); } catch { }
			reset();
		}
	}

	/// <summary>Hits every alive opponent whose centre is in front of the eye.</summary>
	private void HitFront(double reachPx, double halfHeightPx)
	{
		try
		{
			if (((Entity)this)._team == null) return;
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			var it = ((Entity)this)._team.opponentsIterator.reset(((Entity)this)._team);
			while (it.hasNext())
			{
				Entity e = it.next();
				if (e == null || e.life <= 0 || e.destroyed || !e.canBeHitBy((Entity)this)) continue;
				double ex = ((double)e.cx + e.xr) * 24.0;
				double ey = ((double)e.cy + e.yr) * 24.0 - e.hei * 0.5 * 24.0;
				double dx = (ex - px) * ((Entity)this).dir;
				if (dx < 0 || dx > reachPx) continue;
				if (System.Math.Abs(ey - py) > halfHeightPx) continue;
				DamageEnemy(e);
			}
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBeholder HitFront FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	/// <summary>Hits every alive opponent inside a pixel radius around a point.</summary>
	private void HitRadius(double px, double py, double radiusPx)
	{
		try
		{
			if (((Entity)this)._team == null) return;
			double r2 = radiusPx * radiusPx;
			var it = ((Entity)this)._team.opponentsIterator.reset(((Entity)this)._team);
			while (it.hasNext())
			{
				Entity e = it.next();
				if (e == null || e.life <= 0 || e.destroyed || !e.canBeHitBy((Entity)this)) continue;
				double ex = ((double)e.cx + e.xr) * 24.0;
				double ey = ((double)e.cy + e.yr) * 24.0 - e.hei * 0.5 * 24.0;
				double dx = ex - px, dy = ey - py;
				if (dx * dx + dy * dy > r2) continue;
				DamageEnemy(e);
			}
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBeholder HitRadius FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	private void DamageEnemy(Entity e)
	{
		try
		{
			AttackData atk = AttackUtils.Class.createFromMob.Invoke((Entity)this, (object)4.0, null);
			AttackUtils.Class.hit.Invoke(atk, e);
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroBeholder DamageEnemy FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false; dashActive = false; shockActive = false;
		spikesShoot?.interrupt(); megaSpikesShoot?.interrupt();
		base.onDie();
	}

	public override void destroy() { inst = null; base.destroy(); }
}
