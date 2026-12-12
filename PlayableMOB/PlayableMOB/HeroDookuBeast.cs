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
using dc.en.mob.boss.dooku;
using dc.h2d;
using dc.hl.types;
using dc.hxd;
using dc.level;
using dc.libs;
using dc.pr;
using dc.tool;
using dc.tool.atk;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled DookuBeast (Dracula final form).
///
/// Every vanilla skill is wired to the Dooku castle arena (floating
/// platforms, wall spots, boss manager, breakable floors), so none of them
/// can be cast outside that fight: kindleFire crashes in getPfOnXPos,
/// the head lasers dereference arena targets, wallRocks/stomp/grab/batVolley
/// all read arena structures. This class therefore re-implements all skills
/// as self-contained moves:
///   J fireBall        - custom fireball from the head (in place)
///   K kindleFire      - frontal fire burst
///   L onHeroHeadLaser - forward beam from the head
///   U targetHeadLaser - tracking beam aimed at the hero
///   I wallRocks       - rock rain around the hero
///   H platformStomp   - in-place ground slam (bounce + shake + AoE)
///   X grab            - frontal strike + knockback
///   C batVolley       - fan of fireballs from the head
/// After every skill the state timer resets and the original flying
/// animation (the sprite's idle spine loop + y offset) is preserved.
/// </summary>
public class HeroDookuBeast : DookuBeast
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private int errLogCd;

	// H/platformStomp: in-place slam driven by a short visual bounce of the
	// sprite (spine animations cannot be triggered from C#), a screen shake
	// and a ground AoE once the slam lands.
	private bool stompActive;
	private int stompFrame;
	private const int StompTotal = 42; // ~0.7s at 60fps
	private bool stompHitDone;

	// Generic skill-action driver: on press we play the vanilla charge
	// animation (safe closures only), the custom effect lands once at ~40%
	// of the action window, and the flight pose is restored at the end.
	private bool skillAnimActive;
	private int skillAnimFrame;
	private int skillAnimTotal;
	private bool skillAnimHitDone;
	private System.Action? skillAnimHit;

	public static HeroDookuBeast? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldMobSkill? fireBall, kindleFire, onHeroHeadLaser, targetHeadLaser;
	private OldMobSkill? wallRocks, platformStomp, grab, batVolley;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		HeroDookuBeast? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			m = new HeroDookuBeast(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			// DookuBeast.initMove() is arena-only (dereferences combatRoom /
			// rseed fields); fall back to the standard ground mover and drive
			// the flight manually from fixedUpdate.
			Utils.bossInit((dc.en.mob.Boss)m, true);
			m.playerInit();
			Utils.log("HeroDookuBeast created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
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

	public HeroDookuBeast(Level lvl, int x, int y, int dmgTier, int lifeTier)
		: base(lvl, x, y, dmgTier, lifeTier) { }

	public override void giveAchievements() { }
	public override void giveHeadFeedback(dc.String h) { }
	public override void giveHeads() { }
	public override void tpHeroBackToTraining() { }

	private void StateReset()
	{
		canTurn = true; canMove = true; curState = MobState.Idle; stateCd = 0;
		stompActive = false; stompFrame = 0; stompHitDone = false;
		skillAnimActive = false; skillAnimFrame = 0; skillAnimTotal = 0;
		skillAnimHitDone = false; skillAnimHit = null;
	}

	public void playerInit()
	{
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }
		try { ((Entity)this).visible = true; } catch { }
		try { ((dc.h2d.Object)((Entity)this).spr).set_visible(true); } catch { }

		// Seed the RNG / arena fields that the vanilla boss init normally
		// fills; some base update paths still read them defensively.
		try { rseed = new Rand(((Entity)this)._level.map.seed); } catch { }
		try { combatRoom = ((Entity)this)._level.map.getRoomAt(((Entity)this).cx, ((Entity)this).cy); } catch { }
		try
		{
			Room val = combatRoom;
			if (val == null) val = ((Entity)this)._level.map.getRoomAt(((Entity)this).cx, ((Entity)this).cy);
			if (val != null)
			{
				var wp = (ArrayObj)ArrayUtils.CreateDyn().array;
				wp.push((object)new CPoint(val.x + 1, val.y + val.hei - 2));
				wp.push((object)new CPoint(val.x + val.wid - 1, val.y + val.hei - 2));
				wallPos = wp;
				pickedWallIdx = 0;
			}
		}
		catch (Exception ex) { Utils.log("HeroDookuBeast wallPos setup FAILED: " + ex); }
		try { basePos = new CPoint(((Entity)this).cx, ((Entity)this).cy); } catch { }
		try { floatingPlatforms = (ArrayObj)ArrayUtils.CreateDyn().array; } catch { }
		try { aerialSpawnPos = (ArrayObj)ArrayUtils.CreateDyn().array; } catch { }
		try { phasefloatingPlatforms = (ArrayObj)ArrayUtils.CreateDyn().array; } catch { }
		try { ((Entity)this).removeAllAffects(18); } catch { }
		try { ((Entity)this).removeAllAffects(21); } catch { }

		fireBall = GetSkill("fireBall");
		kindleFire = GetSkill("kindleFire");
		onHeroHeadLaser = GetSkill("onHeroHeadLaser");
		targetHeadLaser = GetSkill("targetHeadLaser");
		wallRocks = GetSkill("wallRocks");
		platformStomp = GetSkill("platformStomp");
		grab = GetSkill("grab");
		batVolley = GetSkill("batVolley");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = dc.pr.Game.Class.ME.hero; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		StateReset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroDookuBeast init done: skills="
			+ (fireBall != null ? "fireBall" : "-") + "/"
			+ (kindleFire != null ? "kindleFire" : "-") + "/"
			+ (onHeroHeadLaser != null ? "onHeroHeadLaser" : "-") + "/"
			+ (targetHeadLaser != null ? "targetHeadLaser" : "-") + "/"
			+ (wallRocks != null ? "wallRocks" : "-") + "/"
			+ (platformStomp != null ? "platformStomp" : "-") + "/"
			+ (grab != null ? "grab" : "-") + "/"
			+ (batVolley != null ? "batVolley" : "-") + " (all custom)");
	}

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	// The vanilla DookuBeast AI selects attacks from its arena action deck;
	// swallow every AI request so the boss only acts on player input.
	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroDookuBeast: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void postUpdate()
	{
		try { base.postUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast base.postUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}

		// Keep the flying sprite pinned at its normal offset, with a short
		// bounce during the in-place stomp so the move has a visible action.
		try
		{
			var spr = sprite;
			if (spr != null && spr.anim != null)
			{
				double y = 96.0;
				if (stompActive)
				{
					double t = (double)stompFrame / (double)StompTotal;
					if (t < 0.30) y = 96.0 - 42.0 * (t / 0.30);
					else if (t < 0.50) y = 54.0 + 74.0 * ((t - 0.30) / 0.20);
					else y = 128.0 - 32.0 * ((t - 0.50) / 0.50);
				}
				((dc.h2d.Object)spr.anim).y = y;

				// Move the separate head along with the sprite (a touch above
				// the bone so the whole silhouette reads a bit higher).
				if (head != null)
				{
					double shiftTiles = 3.0;
					if (stompActive) shiftTiles += (y - 96.0) / 24.0;
					((Entity)head).cy = (int)(get_headY() / 24.0) + (int)System.Math.Round(shiftTiles);
				}
			}
		}
		catch { }
	}

	public override void fixedUpdate()
	{
		if (((Entity)this).destroyed) return;
		try { base.fixedUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { StateReset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		if (curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) StateReset();
		}

		// H stomp animation driver: the bounce finishes by itself, the AoE
		// lands once at the lowest point of the slam.
		if (stompActive)
		{
			stompFrame++;
			if (!stompHitDone && stompFrame >= (int)(StompTotal * 0.5))
			{
				stompHitDone = true;
				DoStompHit();
			}
			if (stompFrame >= StompTotal) stompActive = false;
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUseFireBall();
			if (SkillInput.Take(this, 2)) TryUseKindleFire();
			if (SkillInput.Take(this, 3)) TryUseHeadLaser();
			if (SkillInput.Take(this, 4)) TryUseTargetLaser();
			if (SkillInput.Take(this, 5)) TryUseWallRocks();
			if (SkillInput.Take(this, 6)) TryUseStomp(); // H
			if (SkillInput.Take(this, 7)) TryUseGrab();  // X
			if (SkillInput.Take(this, 8)) TryUseBatVolley(); // C
		}

		// Generic skill action: apply the effect at ~40% of the window, then
		// restore the flying animation when the window ends.
		if (skillAnimActive)
		{
			skillAnimFrame++;
			if (!skillAnimHitDone && skillAnimHit != null && skillAnimFrame >= skillAnimTotal * 2 / 5)
			{
				skillAnimHitDone = true;
				try { skillAnimHit(); }
				catch (Exception ex) { Utils.log("HeroDookuBeast skillAnimHit FAILED: " + ex); }
			}
			if (skillAnimFrame >= skillAnimTotal)
			{
				skillAnimActive = false;
				RestoreFlightAnim();
			}
		}

		// Full flight control: A/D horizontal, W/S vertical. Velocities are
		// always player-driven so the base AI can never push the beast.
		if (canMove && !((Entity)this).moveBlocked())
		{
			if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).dx = 0.22 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).dx = -0.22 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else ((Entity)this).dx = 0;

			if (Utils.held(keys["jump"])) ((Entity)this).dy = -0.35;
			else if (Utils.held(keys["down"])) ((Entity)this).dy = 0.35;
			else ((Entity)this).dy = 0;
		}
		else
		{
			try { ((Entity)this).dx = 0; } catch { }
			try { ((Entity)this).dy = 0; } catch { }
		}

		// Keep the flying beast inside the current room.
		try
		{
			var map = ((Entity)this)._level.map;
			if (map != null)
			{
				Room room = map.getRoomAt(((Entity)this).cx, ((Entity)this).cy);
				if (room != null)
				{
					int minX = room.x + 1, maxX = room.x + room.wid - 1;
					int minY = room.y + 1, maxY = room.y + room.hei - 1;
					if (((Entity)this).cx < minX) ((Entity)this).cx = minX;
					if (((Entity)this).cx > maxX) ((Entity)this).cx = maxX;
					if (((Entity)this).cy < minY) ((Entity)this).cy = minY;
					if (((Entity)this).cy > maxY) ((Entity)this).cy = maxY;
				}
			}
		}
		catch { }
	}

	// --------------------------------------------------- anim helpers
	/// <summary>
	/// Plays the vanilla charge animation of a skill by invoking its
	/// dynOnChargeStart closure directly (these closures only play the spine
	/// animation / set cosmetic fields, so they are safe outside the arena).
	/// The onLastAnimEnd arena callback is cleared so the vanilla attack
	/// chains (fire pillars, arena lasers...) can never fire.
	/// </summary>
	private void PlayChargeAnim(OldMobSkill? sk, bool keepChain = false)
	{
		try { if (sk != null && sk.dynOnChargeStart != null) sk.dynOnChargeStart.Invoke(); }
		catch (Exception ex) { Utils.log("HeroDookuBeast PlayChargeAnim FAILED: " + ex); }
		if (!keepChain)
		{
			try { onLastAnimEnd = null; } catch { }
		}
		canTurn = false; canMove = false;
	}

	/// <summary>Starts the generic skill-action window (total frames).</summary>
	private void StartSkillAnim(int totalFrames, System.Action? hitAction)
	{
		skillAnimActive = true;
		skillAnimFrame = 0;
		skillAnimTotal = totalFrames;
		skillAnimHitDone = false;
		skillAnimHit = hitAction;
	}

	/// <summary>
	/// Restores the original flying animation. "atkFireballEnd" is the name
	/// the vanilla onAnimEnd() maps to "play idle", so feeding it that name
	/// safely returns the beast to its flight loop.
	/// </summary>
	private void RestoreFlightAnim()
	{
		try { onLastAnimEnd = null; } catch { }
		try { ((DookuBeast)this).onAnimEnd(StringUtils.AsHaxeString("atkFireballEnd")); } catch { }
	}

	// ---------------------------------------------------------------- J
	private void TryUseFireBall()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			Hero hero = dc.pr.Game.Class.ME.hero;
			if (hero == null || ((Entity)hero).destroyed)
			{
				Utils.log("HeroDookuBeast: J/fireBall no hero target");
				return;
			}
			// Play the vanilla fireball charge animation as the visible action.
			PlayChargeAnim(fireBall);
			// Fireball origin: just below the head (headY + 96 keeps it a
			// touch lower than the visible head).
			double hx = get_headX();
			double hy = get_headY() + 96.0;
			double tx = ((double)((Entity)hero).cx + ((Entity)hero).xr) * 24.0;
			double ty = ((double)((Entity)hero).cy + ((Entity)hero).yr) * 24.0 - ((Entity)hero).hei * 0.5;
			double ang = System.Math.Atan2(ty - hy, tx - hx);
			AttackData atk = AttackUtils.Class.createFromMob.Invoke((Entity)this, (object)4.0, null);
			var fb = new DookuBFireBall((Entity)this, atk, ang, 2.2, 10289152);
			((Entity)fb).init();
			((Bullet)fb).initOrigin(hx, hy);
			((Bullet)fb).maxDist = 2040.0;
			StartSkillAnim(27, null); // hit already applied; just hold the pose briefly
			curState = MobState.ShieldSlash; stateCd = 0.55;
			Utils.log("HeroDookuBeast: J/fireBall custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: J/fireBall FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	// ---------------------------------------------------------------- K
	private void TryUseKindleFire()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			PlayChargeAnim(kindleFire);
			StartSkillAnim(36, DoKindleFireHit);
			curState = MobState.Slash2; stateCd = 0.7;
			Utils.log("HeroDookuBeast: K/kindleFire custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: K/kindleFire FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoKindleFireHit()
	{
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			double fxpx = px + ((Entity)this).dir * 70.0;
			double fxpy = py + 10.0;
			HitFront(200.0, 100.0);
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.dispShockWave(fxpx, fxpy, 110.0, null, null);
				fx.electricCharge(fxpx, fxpy, 16711680, 2.4);
				fx.dotsExplosion(fxpx, fxpy + 30.0, 70.0, 16711680);
			}
			catch { }
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_kindleFire_release.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoKindleFireHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- L
	private void TryUseHeadLaser()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			// Charge animation "atkLaserLoad", then the vanilla execute sets
			// onLastAnimEnd to play "atkLaserHit" when the load completes, so
			// this skill gets the full load + hit animation pair.
			PlayChargeAnim(onHeroHeadLaser);
			try { if (onHeroHeadLaser != null && onHeroHeadLaser.dynOnExecute != null) onHeroHeadLaser.dynOnExecute.Invoke(0.0); } catch { }
			StartSkillAnim(54, DoHeadLaserHit);
			curState = MobState.ShieldSlash; stateCd = 0.95;
			Utils.log("HeroDookuBeast: L/onHeroHeadLaser custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: L/onHeroHeadLaser FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoHeadLaserHit()
	{
		try
		{
			double hx = get_headX();
			double hy = get_headY() + 72.0;
			double tx = hx + ((Entity)this).dir * 360.0;
			double ty = hy;
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.dookuLaser(hx, hy, tx, ty, ((Entity)this).dir, 1.0);
			}
			catch { }
			HitLaserLine(hx, hy, tx, ty, 48.0);
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_laser_shot.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoHeadLaserHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- U
	private void TryUseTargetLaser()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			Hero hero = dc.pr.Game.Class.ME.hero;
			if (hero == null || ((Entity)hero).destroyed)
			{
				Utils.log("HeroDookuBeast: U/targetHeadLaser no hero target");
				return;
			}
			// The vanilla targetHeadLaser charge needs an arena platform
			// (targetHLPf); reuse the onHeroHeadLaser "atkLaserLoad" pose.
			PlayChargeAnim(onHeroHeadLaser);
			StartSkillAnim(42, () => DoTargetLaserHit(hero));
			curState = MobState.Slash1; stateCd = 0.8;
			Utils.log("HeroDookuBeast: U/targetHeadLaser custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: U/targetHeadLaser FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoTargetLaserHit(Hero hero)
	{
		try
		{
			double hx = get_headX();
			double hy = get_headY() + 72.0;
			double tx = ((double)((Entity)hero).cx + ((Entity)hero).xr) * 24.0;
			double ty = ((double)((Entity)hero).cy + ((Entity)hero).yr) * 24.0 - ((Entity)hero).hei * 0.5;
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.dookuLaser(hx, hy, tx, ty, ((Entity)this).dir, 1.0);
				fx.electricCharge(tx, ty, 16711706, 2.0);
			}
			catch { }
			HitLaserLine(hx, hy, tx, ty, 42.0);
			HitRadius(tx, ty, 80.0);
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_laser_shot.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoTargetLaserHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- I
	private void TryUseWallRocks()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			Hero hero = dc.pr.Game.Class.ME.hero;
			// Reuse the fireball load pose (the beast rears up) as the action.
			PlayChargeAnim(fireBall);
			StartSkillAnim(42, () => DoWallRocksHit(hero));
			curState = MobState.Slash2; stateCd = 0.75;
			Utils.log("HeroDookuBeast: I/wallRocks custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: I/wallRocks FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoWallRocksHit(Hero hero)
	{
		try
		{
			double tx = 0.0, ty = 0.0;
			if (hero != null && !((Entity)hero).destroyed)
			{
				tx = ((double)((Entity)hero).cx + ((Entity)hero).xr) * 24.0;
				ty = ((double)((Entity)hero).cy + ((Entity)hero).yr) * 24.0 - ((Entity)hero).hei * 0.5 * 24.0;
			}
			else
			{
				tx = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0 + ((Entity)this).dir * 90.0;
				ty = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0;
			}
			HitRadius(tx, ty, 115.0);
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.stoneExplosion(tx - 45.0, ty - 60.0, 7.2, 1997013, null, null);
				fx.stoneExplosion(tx, ty - 30.0, 7.2, 1997013, null, null);
				fx.stoneExplosion(tx + 45.0, ty - 60.0, 7.2, 1997013, null, null);
				fx.dotsExplosion(tx, ty - 20.0, 85.0, 1997013);
			}
			catch { }
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_wallRocks_release.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoWallRocksHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- H
	private void TryUseStomp()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			// Vanilla landing-platform load animation + our bounce slam.
			PlayChargeAnim(platformStomp);
			stompActive = true; stompFrame = 0; stompHitDone = false;
			// The stomp hit is driven by the stompActive block below (lands at
			// the lowest point of the bounce); only hold the pose + restore.
			StartSkillAnim(StompTotal, null);
			curState = MobState.ShieldBash; stateCd = 0.85;
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_platform_stomp.wav", (Entity)this); } catch { }
			Utils.log("HeroDookuBeast: H/platformStomp custom in-place");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: H/platformStomp FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoStompHit()
	{
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0 + ((Entity)this).dir * 40.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 + 20.0;
			HitRadius(px, py, 155.0);
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.dispShockWave(px, py, 140.0, null, null);
				fx.stoneExplosion(px, py, 7.2, 1997013, null, null);
				fx.dotsExplosion(px, py, 90.0, 1997013);
			}
			catch { }
			try { ((Entity)this)._level.viewport.shakeS(2.2, 2.2, 0.4); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoStompHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- X
	private void TryUseGrab()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			PlayChargeAnim(grab);
			StartSkillAnim(48, DoGrabHit);
			curState = MobState.Slash1; stateCd = 0.85;
			Utils.log("HeroDookuBeast: X/grab custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: X/grab FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoGrabHit()
	{
		try
		{
			double px = ((double)((Entity)this).cx + ((Entity)this).xr) * 24.0;
			double py = ((double)((Entity)this).cy + ((Entity)this).yr) * 24.0 - ((Entity)this).hei * 0.5 * 24.0;
			HitFront(150.0, 110.0);
			KnockFront(150.0, 110.0);
			try
			{
				var fx = ((Entity)this)._level.fx;
				fx.electricCharge(px + ((Entity)this).dir * 90.0, py, 16711706, 2.0);
			}
			catch { }
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_grab_release.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoGrabHit FAILED: " + ex);
		}
	}

	// ---------------------------------------------------------------- C
	private void TryUseBatVolley()
	{
		Utils.SyncHeroToFront((Entity)this);
		if (curState != MobState.Idle) return;
		try
		{
			Hero hero = dc.pr.Game.Class.ME.hero;
			PlayChargeAnim(batVolley);
			StartSkillAnim(48, () => DoBatVolleyHit(hero));
			curState = MobState.Slash2; stateCd = 0.85;
			Utils.log("HeroDookuBeast: C/batVolley custom");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast: C/batVolley FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			StateReset();
		}
	}

	private void DoBatVolleyHit(Hero hero)
	{
		try
		{
			double hx = get_headX();
			double hy = get_headY() + 72.0;
			double tx = hx + ((Entity)this).dir * 300.0;
			double ty = hy;
			if (hero != null && !((Entity)hero).destroyed)
			{
				tx = ((double)((Entity)hero).cx + ((Entity)hero).xr) * 24.0;
				ty = ((double)((Entity)hero).cy + ((Entity)hero).yr) * 24.0 - ((Entity)hero).hei * 0.5;
			}
			double baseAng = System.Math.Atan2(ty - hy, tx - hx);
			AttackData atk = AttackUtils.Class.createFromMob.Invoke((Entity)this, (object)4.0, null);
			int count = 5;
			for (int i = 0; i < count; i++)
			{
				double ang = baseAng + (i - (count - 1) / 2) * 0.16;
				var fb = new DookuBFireBall((Entity)this, atk, ang, 2.6, 10289152);
				((Entity)fb).init();
				((Bullet)fb).initOrigin(hx, hy);
				((Bullet)fb).maxDist = 1800.0;
			}
			try { Utils.playEventOn("sfx/enm/enm_purpleDLC_dookuBeast_batVolley_charge.wav", (Entity)this); } catch { }
		}
		catch (Exception ex)
		{
			Utils.log("HeroDookuBeast DoBatVolleyHit FAILED: " + ex);
		}
	}

	// ----------------------------------------------------------- helpers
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
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast HitFront FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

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
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast HitRadius FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	private void HitLaserLine(double x0, double y0, double x1, double y1, double halfWidthPx)
	{
		try
		{
			if (((Entity)this)._team == null) return;
			double dx = x1 - x0, dy = y1 - y0;
			double len2 = dx * dx + dy * dy;
			var it = ((Entity)this)._team.opponentsIterator.reset(((Entity)this)._team);
			while (it.hasNext())
			{
				Entity e = it.next();
				if (e == null || e.life <= 0 || e.destroyed || !e.canBeHitBy((Entity)this)) continue;
				double ex = ((double)e.cx + e.xr) * 24.0;
				double ey = ((double)e.cy + e.yr) * 24.0 - e.hei * 0.5 * 24.0;
				double t = 0.0;
				if (len2 > 0.0001) t = ((ex - x0) * dx + (ey - y0) * dy) / len2;
				if (t < -0.25 || t > 1.25) continue;
				double cx = x0 + t * dx, cy = y0 + t * dy;
				double px = ex - cx, py = ey - cy;
				if (px * px + py * py > halfWidthPx * halfWidthPx) continue;
				DamageEnemy(e);
			}
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast HitLaserLine FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	private void KnockFront(double reachPx, double halfHeightPx)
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
				if (e == null || e.life <= 0 || e.destroyed) continue;
				double ex = ((double)e.cx + e.xr) * 24.0;
				double ey = ((double)e.cy + e.yr) * 24.0 - e.hei * 0.5 * 24.0;
				double dx = (ex - px) * ((Entity)this).dir;
				if (dx < 0 || dx > reachPx) continue;
				if (System.Math.Abs(ey - py) > halfHeightPx) continue;
				try { e.dx = ((Entity)this).dir * 0.55; e.dy = -0.25; } catch { }
			}
		}
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast KnockFront FAILED: " + ex); errLogCd = 300; }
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
			if (errLogCd <= 0) { Utils.log("HeroDookuBeast DamageEnemy FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		stompActive = false;
		fireBall?.interrupt(); kindleFire?.interrupt(); onHeroHeadLaser?.interrupt();
		targetHeadLaser?.interrupt(); wallRocks?.interrupt(); platformStomp?.interrupt();
		grab?.interrupt(); batVolley?.interrupt();
		base.onDie();
	}

	public override void destroy()
	{
		// Remove the separate head entity so it can never stay behind as a
		// stray visual after the transformation ends.
		try { if (head != null) ((Entity)head).destroy(); } catch { }
		inst = null;
		base.destroy();
	}
}
