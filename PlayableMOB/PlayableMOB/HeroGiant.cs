using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.h2d.col;
using dc.hl.types;
using dc.hxd;
using dc.level;
using dc.pr;
using dc.tool.atk;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled Giant (Le Gigantus). The boss body is static, so the
/// player aims its laser by sliding the torso left/right. The separately
/// spawned Hand/Eye minions are AI-locked (visual only). Stats scale with
/// the hero's scrolls.
/// </summary>
public class HeroGiant : Giant
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private int errLogCd;
	private int moveFrameCd;

	public static HeroGiant? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldMobSkill? laserVise;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		HeroGiant? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			// battleZone is read by the Boss constructor; combatZone drives the
			// laser targeting (cacheCombatZone equivalent) and the hand AI.
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			InjectMarker(roomAt, "combatZone", 0, 0, 100, 100);
			m = new HeroGiant(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			((Entity)m).init();
			// The Giant constructor calls setPosCase(x, y+16), which drops the
			// torso 16 tiles below the hero (and below the floor in normal
			// rooms). Pull it back up so it stands on the ground; the huge
			// torso is ~138px tall, so lift it a bit extra above the hero.
			try { ((Entity)m).cy = ((Entity)hero).cy - 6; } catch { }
			Utils.log("HeroGiant created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
			// destroy() also cleans up the Hand/Eye minions; without this a
			// half-constructed Giant keeps running its update chain and can
			// crash the main loop.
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

	public HeroGiant(Level lvl, int x, int y, int dmgTier, int lifeTier)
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
		// The vanilla Giant.init() builds the hands array (and boss-room
		// setup) that initGfx -> setGlowAlpha reads via hands.length. That
		// init path throws in arbitrary rooms, so replicate the required
		// fields directly instead of calling base.init().
		BuildHandsArray();
		SeedBodyPoints();

		try { Utils.log("HeroGiant _infos set=" + (((dc.en.Mob)this)._infos != null)); }
		catch (Exception ex) { Utils.log("HeroGiant _infos check FAILED: " + ex); }

		Utils.bossInit((dc.en.mob.Boss)this);
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }

		SetupCombatZone();

		// Laser origin anchors; refined each frame from the sprite position.
		double ex0 = 0.0, ey0 = 0.0;
		try { leftEyePoint = new Point(new Ref<double>(ref ex0), new Ref<double>(ref ey0)); } catch { }
		try { rightEyePoint = new Point(new Ref<double>(ref ex0), new Ref<double>(ref ey0)); } catch { }
		try
		{
			var p = ((dc.en.Mob)this)._infos.props.speed;
			if (p.HasValue) moveSpeed = p.Value;
		}
		catch { }

		// Hands/eye are separate mobs with their own AI; lock them so they
		// stay purely decorative while the player controls the torso.
		LockMinions();

		laserVise = GetSkill("laserVise");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		try { ((Entity)this).set_targetable(true); } catch { }

		Hijack(laserVise, MobState.ShieldSlash, 0.8);

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = null; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroGiant init done: skills=" + (laserVise != null ? "laserVise" : "-")
			+ " combatZone=[" + combatZoneCXMin + "," + combatZoneCXMax + "]x["
			+ combatZoneCYMin + "," + combatZoneCYMax + "]");
	}

	/// <summary>hands is normally built by Giant.init(); initGfx needs it.</summary>
	private void BuildHandsArray()
	{
		try
		{
			var h = (ArrayObj)ArrayUtils.CreateDyn().array;
			if (leftHand != null) h.push((object)leftHand);
			if (rightHand != null) h.push((object)rightHand);
			hands = h;
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant BuildHandsArray FAILED: " + ex);
		}
	}

	/// <summary>
	/// Vanilla Giant.init() also seeds the torso/shoulder anchor points used
	/// by the body FX slots; provide them so combat FX never hit nulls.
	/// </summary>
	private void SeedBodyPoints()
	{
		try
		{
			double z0 = 0.0, z1 = 0.0;
			torsoPoint = new Point(new Ref<double>(ref z0), new Ref<double>(ref z1));
			leftShoulderPoint = new Point(new Ref<double>(ref z0), new Ref<double>(ref z1));
			rightShoulderPoint = new Point(new Ref<double>(ref z0), new Ref<double>(ref z1));

			var lsl = (ArrayObj)ArrayUtils.CreateDyn().array;
			double x, y;
			x = 96; y = 138; lsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			x = 73; y = 128; lsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			x = 52; y = 132; lsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			leftShoulderSlotPoints = lsl;

			var rsl = (ArrayObj)ArrayUtils.CreateDyn().array;
			x = 87; y = 138; rsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			x = 110; y = 128; rsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			x = 131; y = 132; rsl.push((object)new Point(new Ref<double>(ref x), new Ref<double>(ref y)));
			rightShoulderSlotPoints = rsl;
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant SeedBodyPoints FAILED: " + ex);
		}
	}

	/// <summary>Mirrors Giant.cacheCombatZone("combatZone") using the injected marker.</summary>
	private void SetupCombatZone()
	{
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)this).cx, ((Entity)this).cy);
			bool flag = false;
			Marker marker = roomAt.getMarker(StringUtils.AsHaxeString("CustomSpot"), StringUtils.AsHaxeString("combatZone"), new Ref<bool>(ref flag));
			if (marker == null)
			{
				// Fallback: whole room.
				combatZoneCXMin = roomAt.x;
				combatZoneCYMin = roomAt.y;
				combatZoneCXMax = roomAt.x + roomAt.wid;
				combatZoneCYMax = roomAt.y + roomAt.hei;
			}
			else
			{
				combatZoneCXMin = roomAt.x + marker.cx;
				combatZoneCYMin = roomAt.y + marker.cy;
				combatZoneCXMax = combatZoneCXMin + marker.width;
				combatZoneCYMax = combatZoneCYMin + marker.height;
			}
			combatZoneCWid = combatZoneCXMax - combatZoneCXMin;
			combatZoneCXMid = combatZoneCXMin + (combatZoneCWid >> 1);
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant SetupCombatZone FAILED: " + ex);
		}
	}

	private void LockMinions()
	{
		try
		{
			ArrayObj hs = hands;
			if (hs != null)
			{
				for (int i = 0; i < hs.length; i++)
				{
					object o = hs.getDyn(i);
					if (o != null) ((dc.en.Mob)o).lockAiS(99999.0);
				}
			}
			if (eye != null) ((dc.en.Mob)(object)eye).lockAiS(99999.0);
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant LockMinions FAILED: " + ex);
		}
	}

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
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

	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroGiant: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	// The vanilla Giant torso is a decoy (hands/eye are the real targets).
	// Make the playable body a normal hit target so its HP actually matters.
	public override bool canBeHitBy(Entity by) { return true; }
	public override bool canReceiveAttack(AttackData a) { return true; }

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroGiant base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	// Giant.postUpdate is a huge sprite-slot updater (it also re-anchors the
	// eye laser origins). Guard it so a missing sprite can never take down
	// the whole game loop.
	public override void postUpdate()
	{
		try { base.postUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroGiant base.postUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void fixedUpdate()
	{
		if (((Entity)this).destroyed) return;
		try { base.fixedUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroGiant base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		bool charging = laserVise != null && laserVise.chargeF > 0;
		if (!charging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUse("J/laserVise", laserVise);
		}

		// The Giant torso has physics disabled, so move it directly in tiles
		// to aim the laser sweep.
		if (canMove && moveFrameCd <= 0)
		{
			bool right = Utils.held(keys["right"]);
			bool left = Utils.held(keys["left"]);
			if (right && !left) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).cx += 1; moveFrameCd = 3; }
			else if (left && !right) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).cx -= 1; moveFrameCd = 3; }
		}
		if (moveFrameCd > 0) moveFrameCd--;
	}

	private void TryUse(string label, OldMobSkill? sk)
	{
		Utils.SyncHeroToFront((Entity)this);
		if (sk == null) { Utils.log("HeroGiant: " + label + " pressed but skill not loaded"); return; }
		try
		{
			bool ready = sk.isReady();
			bool ok = Utils.PreparePlayerSkill(sk, aimAtOwnerTarget: true);
			Utils.log("HeroGiant: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
		}
		catch (Exception ex)
		{
			Utils.log("HeroGiant: " + label + " FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			try { sk.interrupt(); } catch { }
			reset();
		}
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		laserVise?.interrupt();
		base.onDie();
	}

	public override void destroy()
	{
		// The Giant's constructor spawns separate Hand/Eye minions. When the
		// player ends the transformation, remove them too so they never stay
		// behind as stray unkillable mobs.
		try
		{
			ArrayObj hs = hands;
			if (hs != null)
			{
				for (int i = 0; i < hs.length; i++)
				{
					object o = hs.getDyn(i);
					if (o != null) { try { ((Entity)o).destroy(); } catch { } }
				}
			}
			// Belt and braces: the hands array may be null if creation
			// failed early, but the ctor always assigned leftHand/rightHand.
			if (leftHand != null) { try { ((Entity)leftHand).destroy(); } catch { } }
			if (rightHand != null) { try { ((Entity)rightHand).destroy(); } catch { } }
			if (eye != null) { try { ((Entity)(object)eye).destroy(); } catch { } }
		}
		catch { }
		// The torso sprite and body layer are separate visuals added to the
		// level; the vanilla destroy only removes the entity sprite, leaving
		// the giant's body behind. Remove them explicitly.
		try { if (torso != null) torso.remove(); } catch { }
		try { if (body != null) body.remove(); } catch { }
		inst = null;
		base.destroy();
	}
}
