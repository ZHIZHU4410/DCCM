using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.hl.types;
using dc.hxd;
using dc.level;
using dc.pr;
using dc.tool.skill;

namespace PlayableMOB;

/// <summary>
/// Player-controlled Dooku. Skills fetched by id; base AI disabled; stats
/// scale with scrolls. Dooku relies on arena markers for a few skills
/// (battleZone + shoot grid), so a battleZone marker is injected on spawn.
/// </summary>
public class HeroDooku : Dooku
{
	private bool canTurn = true, canMove = true;
	private MobState curState = MobState.Idle;
	private double stateCd;
	private MonsterMovement.JumpState jumpMovement;
	private int errLogCd;
	private bool stealthActive;
	private int moveFrameCd;

	public static HeroDooku? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	// batVolley was removed: its bats are spawned by the castle arena
	// manager, which crashes when created outside the Dooku fight.
	private OldMobSkill? shoot, magmaBall, shootGrid, pillar, shadowStep, grab, soulEater;

	public static void create(Hero hero)
	{
		if (inst != null && !((Entity)inst).destroyed) return;
		Utils.log("HeroDooku.create: start");
		HeroDooku? m = null;
		try
		{
			Room roomAt = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)hero).cx, ((Entity)hero).cy);
			InjectMarker(roomAt, "battleZone", 0, 0, 100, 100);
			Utils.log("HeroDooku.create: marker ok");
			m = new HeroDooku(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			Utils.log("HeroDooku.create: constructed");
			((Entity)m).dir = ((Entity)hero).dir;
			// Dooku's initGfx hides the boss + locks it (affects 18/21) while
			// !started; the game flips started via setReady() during the arena
			// intro which we never run. Start it directly so it is visible and
			// fully controllable from the first frame.
			m.started = true;
			Utils.log("HeroDooku.create: bossInit start");
			Utils.bossInit((dc.en.mob.Boss)m);
			Utils.log("HeroDooku.create: bossInit ok");
			m.playerInit();
			Utils.log("HeroDooku.create: playerInit ok");
			Utils.log("HeroDooku created at " + ((Entity)m).cx + "," + ((Entity)m).cy
				+ " dmgTier=" + Utils.DamageTier() + " lifeTier=" + Utils.LifeTier()
				+ " mapScrolls=" + Utils.MapScrollCount());
		}
		catch (Exception ex)
		{
			Utils.log("HeroDooku.create FAILED: " + ex.GetType().FullName + " | " + ex.Message + "\n" + ex.StackTrace);
			if (m != null) { try { m.destroy(); } catch { } }
			if (inst != null) { try { inst.destroy(); } catch { } inst = null; }
			PlayableMOB.activeMonster = null;
		}
	}

	/// <summary>
	/// Several Dooku skills (magmaBall/shootGrid/batVolley) build their
	/// projectiles through DookuManager.dookuBatManager. The vanilla fight
	/// creates that manager from the castle arena; create a lightweight one
	/// here (constructor only, no castle-room init) so the skills work.
	/// </summary>
	private static void SetupManager(Hero hero, HeroDooku m)
	{
		try
		{
			var mgr = new DookuManager(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, hero);
			((Dooku)m).manager = mgr;
			var batMgr = new DookuBatManager(dc.pr.Game.Class.ME.curLevel);
			try { batMgr.init(); }
			catch (Exception ex) { Utils.log("HeroDooku batManager init FAILED: " + ex); }
			mgr.dookuBatManager = batMgr;
			Utils.log("HeroDooku: manager created");
		}
		catch (Exception ex)
		{
			Utils.log("HeroDooku SetupManager FAILED: " + ex);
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

	public HeroDooku(Level lvl, int x, int y, int dmgTier, int lifeTier)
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
		Utils.log("HeroDooku playerInit: step 1 (outOfGame)");
		((Entity)this).isOutOfGame = false;
		try { ((dc.en.mob.Boss)this).removeAllLevelUpSteps(); } catch { }
		// Defensive: undo any intro lock / invisibility.
		try { ((Entity)this).visible = true; } catch { }
		try { ((Entity)this).spr.set_visible(true); } catch { }
		try { ((Entity)this).removeAllAffects(18); } catch { }
		try { ((Entity)this).removeAllAffects(21); } catch { }

		Utils.log("HeroDooku playerInit: step 2 (skills)");
		shoot = GetSkill("shoot");
		magmaBall = GetSkill("magmaBall");
		shootGrid = GetSkill("shootGrid");
		pillar = GetSkill("pillar");
		shadowStep = GetSkill("shadowStep");
		grab = GetSkill("grab");
		soulEater = GetSkill("soulEater");

		// magmaBall/shootGrid projectiles are gated by a collision grid that
		// Dooku.init() builds from its attack patterns. Rebuild a simple
		// all-pass grid so the skills actually fire.
		InitProjectileGrids();
		// Tune projectile volumes: fewer barrage bolts, fewer bats.
		AdjustProjectileCounts();

		// Dooku.init() (which normally fills these taunt arrays) is skipped
		// because it dereferences the DookuManager entity list that only
		// exists inside the castle boss arena. Fill the arrays here so
		// sayCombatTaunt()/levelUptaunt()/deathTaunt() don't crash on null.
		try { InitTauntArrays(); }
		catch (Exception ex) { Utils.log("HeroDooku InitTauntArrays FAILED: " + ex); }
		Utils.log("HeroDooku playerInit: step 3 (taunts ok)");

		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		Utils.log("HeroDooku playerInit: step 4 (team ok)");

		Hijack(shoot, MobState.ShieldSlash, 0.5);
		Hijack(magmaBall, MobState.ShieldBash, 0.6);
		Hijack(shootGrid, MobState.Slash2, 0.7);
		Hijack(pillar, MobState.ShieldSlash, 0.6);
		// H is rebindable stealth (see ToggleStealth); shadowStep's own
		// execute crashes without the arena manager.
		Hijack(shadowStep, MobState.ShieldBash, 0.5);
		Hijack(grab, MobState.Slash1, 0.8);
		Hijack(soulEater, MobState.Slash2, 0.8);
		Utils.log("HeroDooku playerInit: step 5 (hijack ok)");

		((dc.en.Mob)this).interruptSkills();
		((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;
		try { ((dc.en.Mob)this).nemesisTarget = dc.pr.Game.Class.ME.hero; } catch { }
		try { ((dc.en.Mob)this).resetQueuedOldSkill(); } catch { }
		Utils.log("HeroDooku playerInit: step 6 (interrupt ok)");

		reset();
		inst = this; PlayableMOB.activeMonster = (Entity)this;

		Utils.log("HeroDooku init done: skills="
			+ (shoot != null ? "shoot" : "-") + "/"
			+ (magmaBall != null ? "magmaBall" : "-") + "/"
			+ (shootGrid != null ? "shootGrid" : "-") + "/"
			+ (pillar != null ? "pillar" : "-") + "/"
			+ (shadowStep != null ? "shadowStep" : "-") + "/"
			+ (grab != null ? "grab" : "-") + "/"
			+ (soulEater != null ? "soulEater" : "-"));
	}

	/// <summary>All-pass projectile grids for magmaBall / shootGrid.</summary>
	private void InitProjectileGrids()
	{
		try
		{
			var d = (Dooku)this;
			int mw = 100, mh = 100;
			var mg = (ArrayObj)ArrayUtils.CreateDyn().array;
			for (int i = 0; i < mw * mh; i++) mg.push((object)(int)1);
			d.magmaBall = mg;
			d.magmaBallWid = mw;
			d.magmaBallHei = mh;

			// shootGrid fires one projectile per grid column, so the grid
			// WIDTH is the barrage size (8 bolts; a 100-wide all-1 grid made
			// 100 bolts). Height only needs to be non-zero.
			int sw = 8, sh = 6;
			var sg = (ArrayObj)ArrayUtils.CreateDyn().array;
			for (int i = 0; i < sw * sh; i++) sg.push((object)(int)1);
			d.shootGrid = sg;
			d.shootGridWid = sw;
			d.shootGridHei = sh;
		}
		catch (Exception ex)
		{
			Utils.log("HeroDooku InitProjectileGrids FAILED: " + ex);
		}
	}

	/// <summary>Halves shootGrid (barrage) and batVolley projectile counts.</summary>
	private void AdjustProjectileCounts()
	{
		try
		{
			dynamic shootInfos = ((Dooku)this).getOldSkillInfos(StringUtils.AsHaxeString("shootGrid"));
			if (shootInfos != null && shootInfos.props != null && shootInfos.props.count != null)
			{
				int old = (int)((double)shootInfos.props.count);
				shootInfos.props.count = System.Math.Max(1, old / 2);
				Utils.log("HeroDooku shootGrid count: " + old + " -> " + (int)shootInfos.props.count);
			}
		}
		catch (Exception ex) { Utils.log("HeroDooku shootGrid count adjust FAILED: " + ex); }

	}

	/// <summary>H toggles stealth: invisible + untargetable until pressed again.</summary>
	private void ToggleStealth()
	{
		stealthActive = !stealthActive;
		try
		{
			if (stealthActive)
			{
				((Entity)this).visible = false;
				((Entity)this).spr.set_visible(false);
				((Entity)this).set_targetable(false);
			}
			else
			{
				((Entity)this).visible = true;
				((Entity)this).spr.set_visible(true);
				((Entity)this).set_targetable(true);
			}
		}
		catch { }
		Utils.log("HeroDooku: stealth " + (stealthActive ? "ON" : "OFF"));
	}

	/// <summary>Builds a Haxe ArrayObj of localized strings for Dooku taunts.</summary>
	private static ArrayObj MakeTauntArray(params dc.String[] values)
	{
		try
		{
			// ModCore's ArrayUtils.CreateDyn() is the supported way to create
			// a Haxe dynamic array; a bare "new ArrayObj()" crashes the
			// Hashlink VM natively (no .NET exception to catch).
			var arr = (ArrayObj)ArrayUtils.CreateDyn().array;
			foreach (dc.String v in values)
			{
				if (v != null) arr.push((object)v);
			}
			return arr;
		}
		catch (Exception ex)
		{
			Utils.log("HeroDooku MakeTauntArray FAILED: " + ex);
			return null;
		}
	}

	/// <summary>Localized taunt text; falls back to the English text.</summary>
	private static dc.String Taunt(string key, string fallback)
	{
		try
		{
			dc.String s = Utils.getI18n(key + " || " + fallback);
			if (s != null) return s;
		}
		catch { }
		return StringUtils.AsHaxeString(fallback);
	}

	/// <summary>
	/// Mirrors the taunt array initialisation done by Dooku.init() so every
	/// taunt method has a non-null, non-empty list to draw from.
	/// </summary>
	private void InitTauntArrays()
	{
		levelUptaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_TAUNT_1", "Dooku taunt 1"),
			Taunt("DLCP_DOOKU_TAUNT_2", "Dooku taunt 2"));
		levelUptauntsDooku = MakeTauntArray(
			Taunt("DLCP_DOOKU_TAUNT_DOOKU_1", "Dooku taunt vs Dooku"));
		levelUptauntsBourvil = MakeTauntArray(
			Taunt("DLCP_DOOKU_TAUNT_BOURVIL_1", "Dooku taunt vs Bourvil"));
		inCombatTaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_COMBAT_TAUNT_1", "Dooku in-combat taunt"),
			Taunt("DLCP_DOOKU_COMBAT_TAUNT_2", "Dooku in-combat taunt 2"));
		inCombatTauntsDooku = MakeTauntArray(
			Taunt("DLCP_DOOKU_COMBAT_DOOKU_TAUNT_1", "Dooku in-combat taunt vs Dooku"));
		inCombatTauntsBourvil = MakeTauntArray(
			Taunt("DLCP_DOOKU_COMBAT_BOURVIL_TAUNT_1", "Dooku in-combat taunt vs Bourvil"));
		hitByCatTaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_HIT_CAT_1", "Dooku hit by cat reaction"));
		playerUseBatVolleyTaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_HERO_USE_BAT_1", "Dooku reacts to bat volley"));
		hitVampireKillerAsBourvilTaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_HIT_VK_BOURVIL_1", "Dooku hit by Vampire Killer (Bourvil)"));
		hitVampireKillerAsAnyTaunts = MakeTauntArray(
			Taunt("DLCP_DOOKU_HIT_VK_1", "Dooku hit by Vampire Killer"));
		deathTauntsBourvil = MakeTauntArray(
			Taunt("DLCP_DOOKU_BOURVIL_DEATH_1", "Dooku kills Bourvil"));
		deathTauntsAlucard = MakeTauntArray(
			Taunt("DLCP_DOOKU_ALUCARD_DEATH_1", "Dooku kills Alucard"));
	}

	private OldMobSkill? GetSkill(string id)
	{
		try { return (OldMobSkill)((dc.en.Mob)this).getOldSkill(StringUtils.AsHaxeString(id)); }
		catch { return null; }
	}

	public override void behaviourAi() { }

	public override void queueAttack(OldMobSkill a, bool requiresTarget, int? data)
	{
		Utils.log("HeroDooku: AI attack swallowed (" + (a != null ? a.id.ToString() : "null") + ")");
	}

	public override void preUpdate()
	{
		try { base.preUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDooku base.preUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
	}

	public override void postUpdate()
	{
		try { base.postUpdate(); }
		catch (Exception ex)
		{
			if (errLogCd <= 0) { Utils.log("HeroDooku base.postUpdate FAILED: " + ex); errLogCd = 300; }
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
			if (errLogCd <= 0) { Utils.log("HeroDooku base.fixedUpdate FAILED: " + ex); errLogCd = 300; }
			else errLogCd--;
		}
		if (!PlayableMOB.config.Value.enabled) return;
		if (curState == MobState.Dead) return;
		if (((Entity)this).isUnconscious()) { reset(); return; }
		if (((dc.en.Mob)this).aTarget == null) ((dc.en.Mob)this).aTarget = dc.pr.Game.Class.ME.hero;

		bool charging = (shoot != null && shoot.chargeF > 0)
			|| (magmaBall != null && magmaBall.chargeF > 0)
			|| (shootGrid != null && shootGrid.chargeF > 0)
			|| (pillar != null && pillar.chargeF > 0)
			|| (shadowStep != null && shadowStep.chargeF > 0)
			|| (grab != null && grab.chargeF > 0)
			|| (soulEater != null && soulEater.chargeF > 0);
		if (!charging && curState != MobState.Idle)
		{
			stateCd -= 1.0 / 60.0;
			if (stateCd <= 0) reset();
		}

		if (curState == MobState.Idle)
		{
			if (SkillInput.Take(this, 1)) TryUse("J/shoot", shoot);
			if (SkillInput.Take(this, 2)) TryUse("K/magmaBall", magmaBall);
			if (SkillInput.Take(this, 4)) TryUse("U/shootGrid", shootGrid);
			if (SkillInput.Take(this, 5)) TryUse("I/pillar", pillar);
			if (SkillInput.Take(this, 6)) ToggleStealth();
			if (SkillInput.Take(this, 7)) TryUse("X/grab", grab);
			if (SkillInput.Take(this, 8)) TryUse("C/soulEater", soulEater);
		}

		if (canMove && stealthActive)
		{
			// Stealth movement: the hidden boss is untargetable/immaterial, so
			// move it directly and faster than normal (normal physics would
			// otherwise keep it stuck while invisible).
			if (moveFrameCd <= 0)
			{
				if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).cx += 1; moveFrameCd = 2; }
				else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).cx -= 1; moveFrameCd = 2; }
			}
			if (Utils.held(keys["jump"])) ((Entity)this).cy -= 1;
			if (Utils.held(keys["down"])) ((Entity)this).cy += 1;
		}
		else if (canMove && !((Entity)this).moveBlocked())
		{
			if (Utils.held(keys["right"])) { if (canTurn) ((Entity)this).dir = 1; ((Entity)this).dx = 0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
			else if (Utils.held(keys["left"])) { if (canTurn) ((Entity)this).dir = -1; ((Entity)this).dx = -0.15 * ((dc.en.Mob)this).getMoveSpeedMul(); }
		}
		if (moveFrameCd > 0) moveFrameCd--;
		if (stealthActive) jumpMovement = default;
		else MonsterMovement.ApplyJump(this, keys, ref jumpMovement, canMove && !moveBlocked());
	}

	private void TryUse(string label, OldMobSkill? sk)
	{
		Utils.SyncHeroToFront((Entity)this);
		if (sk == null) { Utils.log("HeroDooku: " + label + " pressed but skill not loaded"); return; }
		try
		{
			bool ready = sk.isReady();
			bool ok = Utils.PreparePlayerSkill(sk, aimAtOwnerTarget: true);
			Utils.log("HeroDooku: " + label + " pressed -> ready=" + ready + " prepared=" + ok);
		}
		catch (Exception ex)
		{
			Utils.log("HeroDooku: " + label + " FAILED: " + ex.GetType().FullName + " | " + ex.Message);
			// Fully unwind the failed skill so the boss is not left stuck
			// charging/invulnerable until the next key press.
			try { sk.interrupt(); } catch { }
			reset();
		}
	}

	public override void onDie()
	{
		curState = MobState.Dead; canTurn = canMove = false;
		shoot?.interrupt(); magmaBall?.interrupt(); shootGrid?.interrupt();
		pillar?.interrupt(); shadowStep?.interrupt(); grab?.interrupt(); soulEater?.interrupt();
		base.onDie();
	}

	public override void destroy() { inst = null; base.destroy(); }
}
