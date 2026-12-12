using System;
using System.Collections.Generic;
using ModCore;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.hl;
using dc.hxd;
using dc.hxd.res;
using dc.level;
using dc.libs;
using dc.libs.data;
using dc.libs.heaps.slib;
using dc.libs.misc;
using dc.pr;
using dc.tool;
using dc.tool.skill;

namespace PlayableMOB;

public static class Utils
{
	public static Random random = new Random();

	public static bool[] VKB = new bool[255];

	public static int MapScrollCount() => MapScrolls.Count(dc.pr.Game.Class.ME?.curLevel?.map);

	public static int DamageTier() => MapScrollCount() + 10;

	public static int LifeTier() => System.Math.Max(1, MapScrollCount() * 2);

	public static void log(string str)
	{
		PlayableMOB? inst = PlayableMOB.inst;
		if (inst != null)
		{
			((Module)inst).Logger.Information(str);
		}
	}

	public static dc.String getI18n(string text)
	{
		return Lang.Class.t.get(StringUtils.AsHaxeString(text), (object)null);
	}

	public static void setI18n(GetText gt, string lang)
	{
		string key = lang;
		if (!I18n.text.ContainsKey(key))
		{
			key = "en";
		}
		foreach (var (text3, text4) in I18n.text[key])
		{
			gt.texts.set(StringUtils.AsHaxeString(text3), (object)StringUtils.AsHaxeString(text4));
		}
	}

	public static void VK_press(KeyBind vk)
	{
		if (vk.primary.HasValue)
		{
			VKB[vk.primary.Value] = true;
		}
		else if (vk.secondary.HasValue)
		{
			VKB[vk.secondary.Value] = true;
		}
		else if (vk.third.HasValue)
		{
			VKB[vk.third.Value] = true;
		}
	}

	public static void VK_release(KeyBind vk)
	{
		if (vk.primary.HasValue)
		{
			VKB[vk.primary.Value] = false;
		}
		else if (vk.secondary.HasValue)
		{
			VKB[vk.secondary.Value] = false;
		}
		else if (vk.third.HasValue)
		{
			VKB[vk.third.Value] = false;
		}
	}

	/// <summary>
	/// Instantly re-anchors the hidden hero a few tiles in front of the mob.
	/// Boss skills call lookAt(hero) / check hero.cx vs own cx at cast time;
	/// the per-frame hero tracking lags one frame behind a recent turn, which
	/// makes those skills flip and hit behind. Syncing right before prepare()
	/// fixes the direction.
	/// </summary>
	public static void SyncHeroToFront(Entity monster)
	{
		try
		{
			Hero h = dc.pr.Game.Class.ME.hero;
			if (h == null || ((Entity)h).destroyed || monster == null || monster.destroyed) return;
			((Entity)h).cx = monster.cx + monster.dir * 1;
			((Entity)h).cy = monster.cy;
			((Entity)h).dir = monster.dir;
		}
		catch { }
	}

	public static bool pressed(KeyBind vk)
	{
		return vk != null && ((vk.primary.HasValue && (Key.Class.isPressed.Invoke(vk.primary.Value) || VKB[vk.primary.Value])) || (vk.secondary.HasValue && (Key.Class.isPressed.Invoke(vk.secondary.Value) || VKB[vk.secondary.Value])) || (vk.third.HasValue && (Key.Class.isPressed.Invoke(vk.third.Value) || VKB[vk.third.Value])));
	}

	public static bool held(KeyBind vk)
	{
		return vk != null && ((vk.primary.HasValue && (Key.Class.isDown.Invoke(vk.primary.Value) || VKB[vk.primary.Value])) || (vk.secondary.HasValue && (Key.Class.isDown.Invoke(vk.secondary.Value) || VKB[vk.secondary.Value])) || (vk.third.HasValue && (Key.Class.isDown.Invoke(vk.third.Value) || VKB[vk.third.Value])));
	}

	public static bool PreparePlayerSkill(OldSkill skill, bool aimAtOwnerTarget = false)
	{
		// Keep the normal charge and release callbacks, but cap the AI's telegraph.
		const double maxWindupFrames = 18.0;
		if (!skill.hasDynamicCharge && skill.chargeMaxF > maxWindupFrames)
			skill.chargeMul = System.Math.Min(skill.chargeMul, maxWindupFrames / skill.chargeMaxF);
		skill.coolDownF = 0;
		if (skill.owner is dc.en.Mob owner && UsesMonsterTargeting(owner))
		{
			var keys = PlayableMOB.config.Value.enforcer.bindings;
			if (!owner.moveBlocked())
			{
				if (held(keys["right"])) owner.dir = 1;
				else if (held(keys["left"])) owner.dir = -1;
			}
			SetMonsterTarget(owner, AcquireMonsterTarget(owner));
			bool prepared = skill is OldMobSkill attack
				? attack.prepareOnOwnerTarget(true, null)
				: skill.prepare(null);
			log($"{owner.GetType().Name}: {skill.id} prepared={prepared} charge={skill.chargeF}");
			return prepared;
		}
		return aimAtOwnerTarget && skill is OldMobSkill mobSkill
			? mobSkill.prepareOnOwnerTarget(true, null)
			: skill.prepare(null);
	}

	internal static bool UsesMonsterTargeting(dc.en.Mob mob) => mob is not dc.en.mob.Boss || mob is HeroMedusa;

	internal static void SetMonsterTarget(dc.en.Mob owner, Entity? target)
	{
		if (target == null && PlayableMOB.config.Value.enforcer.overrideHero)
		{
			SyncHeroToFront(owner);
			target = Game.Class.ME.hero;
		}
		owner.aTarget = owner.nemesisTarget = target ?? owner;
	}

	private static Entity? AcquireMonsterTarget(dc.en.Mob owner)
	{
		var team = owner._team;
		if (team?.opponentsIterator == null) return null;
		var opponents = team.opponentsIterator.reset(team);
		Entity? nearest = null;
		double distance = double.PositiveInfinity;
		while (opponents.hasNext())
		{
			Entity target = opponents.next();
			if (target == null || target.destroyed || target.life <= 0 || !target.canBeHitBy(owner)) continue;
			double dx = target.cx + target.xr - owner.cx - owner.xr;
			if (dx * owner.dir < 0) continue;
			double dy = target.cy + target.yr - owner.cy - owner.yr;
			double squared = dx * dx + dy * dy;
			if (squared >= distance) continue;
			nearest = target;
			distance = squared;
		}
		return nearest;
	}

	internal static OldSkill? FindOldSkill(dc.en.Mob mob, string id)
	{
		var skills = mob.oldSkills;
		if (skills == null) return null;
		for (int i = 0; i < skills.length; i++)
		{
			if (skills.getDyn(i) is OldSkill skill && skill.id?.ToString() == id) return skill;
		}
		log($"{mob.GetType().Name}: skill {id} is missing");
		return null;
	}

	internal static void SetSkillsManual(dc.en.Mob mob)
	{
		var skills = mob.oldSkills;
		if (skills == null) return;
		for (int i = 0; i < skills.length; i++)
		{
			if (skills.getDyn(i) is OldMobSkill skill) skill.manual = true;
		}
	}

	public static void mobInit(dc.en.Mob e)
	{
		((Entity)e).delayer = new Delayer(60.0);
		((Entity)e).tw = new Tweenie(60.0);
		((Entity)e).createAttackSource();
		((Entity)e).createAttackTarget();
		((Entity)e).initGfx();
		((Entity)e).initClonesGfx();
		if (((Entity)e)._level != null && ((Entity)e)._level.minimap != null && !((Process)((Entity)e)._level.minimap).destroyed)
		{
			((Entity)e).minimapTracking();
		}
		((Entity)e).initDone = true;
		((Entity)e).isOnScreen = false;
		((Entity)e).isOutOfGame = true;
		if (((Entity)e).isInQuadTree())
		{
			((Entity)e)._level.qTree.tryInsert(((Entity)e).cx, ((Entity)e).cy, (Entity)(object)e);
		}
		e.initCDBData();
		e.baseMoveSpeedMul = (e._infos.props.moveSpeedMul.HasValue ? e._infos.props.moveSpeedMul.Value : 1.0);
		e.baseMovePauseMul = (e._infos.props.movePauseMul.HasValue ? e._infos.props.movePauseMul.Value : 1.0);
		if (e._infos != null && e._infos.glowInnerColor.HasValue)
		{
			int value = e._infos.glowInnerColor.Value;
			int? num = null;
			try
			{
				num = e._infos.glowOuterColor;
			}
			catch
			{
			}
			((Entity)e).setGlowColor(value, num, (double?)null, (HSprite)null);
		}
		e.initSkills();
		e.initMove();
		if (DLC.Class.mobIsPressHidden.Invoke(e.type))
		{
			((Entity)e).destroy();
		}
		if (e.canApplyColorSwap())
		{
			e.applyColorSwap();
		}
		((Entity)e).onSprAlphaChanged = e.onMobAlphaChanged;
		((Entity)e).removeAllAffects(5);
	}

	public static void bossInit(dc.en.mob.Boss e, bool skipMove = false)
	{
		((Entity)e).delayer = new Delayer(60.0);
		((Entity)e).tw = new Tweenie(60.0);
		((Entity)e).createAttackSource();
		((Entity)e).createAttackTarget();
		((Entity)e).initGfx();
		((Entity)e).initClonesGfx();
		if (((Entity)e)._level != null && ((Entity)e)._level.minimap != null && !((Process)((Entity)e)._level.minimap).destroyed)
			((Entity)e).minimapTracking();
		((Entity)e).initDone = true;
		((Entity)e).isOnScreen = false;
		((Entity)e).isOutOfGame = true;
		if (((Entity)e).isInQuadTree())
			((Entity)e)._level.qTree.tryInsert(((Entity)e).cx, ((Entity)e).cy, (Entity)(object)e);
		((dc.en.Mob)e).initCDBData();
		((dc.en.Mob)e).baseMoveSpeedMul = (((dc.en.Mob)e)._infos.props.moveSpeedMul.HasValue ? ((dc.en.Mob)e)._infos.props.moveSpeedMul.Value : 1.0);
		((dc.en.Mob)e).baseMovePauseMul = (((dc.en.Mob)e)._infos.props.movePauseMul.HasValue ? ((dc.en.Mob)e)._infos.props.movePauseMul.Value : 1.0);
		if (((dc.en.Mob)e)._infos != null && ((dc.en.Mob)e)._infos.glowInnerColor.HasValue)
		{
			int value = ((dc.en.Mob)e)._infos.glowInnerColor.Value;
			int? num = null;
			try { num = ((dc.en.Mob)e)._infos.glowOuterColor; } catch { }
			((Entity)e).setGlowColor(value, num, (double?)null, (HSprite)null);
		}
		((dc.en.Mob)e).initSkills();
		if (skipMove)
		{
			// Some bosses (DookuBeast) override initMove() with arena-only
			// code that dereferences null fields outside their fight (e.g.
			// rseed / combatRoom). Fall back to the standard ground mover.
			try { ((dc.en.Mob)e).move = new dc.tool.mv.MobWalk((dc.en.Mob)e); } catch { }
		}
		else
		{
			((dc.en.Mob)e).initMove();
		}
		if (DLC.Class.mobIsPressHidden.Invoke(((dc.en.Mob)e).type))
			((Entity)e).destroy();
		if (((dc.en.Mob)e).canApplyColorSwap())
			((dc.en.Mob)e).applyColorSwap();
		((Entity)e).onSprAlphaChanged = ((dc.en.Mob)e).onMobAlphaChanged;
		// Boss-specific: get boss room (may return current room if no boss room)
		try { e.bossRoom = e.getBossRoom(); } catch { e.bossRoom = ((Entity)e)._level.map.getRoomAt(((Entity)e).cx, ((Entity)e).cy); }
		((dc.en.Mob)e).removeFlawlessLoots();
		e.cameraTrackingDisabled = true;
		e.ready = true;
		((Entity)e).removeAllAffects(5);
	}

	public static dc.level._LevelAudio.Event playEvent(string path)
	{
		dc.level.LevelAudio lAudio = Game.Class.ME.curLevel.lAudio;
		dc.hxd.res.Loader val = Res.Class.get_loader.Invoke();
		dc.hxd.res.Resource val2 = val.loadCache(StringUtils.AsHaxeString(path), (Class)(object)Sound.Class);
		return lAudio.playEvent((Sound)val2, (double?)null, (double?)null, (dc.String?)null);
	}

	public static dc.level._LevelAudio.Event playEventOn(string path, Entity e)
	{
		dc.level.LevelAudio lAudio = Game.Class.ME.curLevel.lAudio;
		dc.hxd.res.Loader val = Res.Class.get_loader.Invoke();
		dc.hxd.res.Resource val2 = val.loadCache(StringUtils.AsHaxeString(path), (Class)(object)Sound.Class);
		return lAudio.playEventOn((Sound)val2, e, (double?)null, (double?)null, (dc.String?)null);
	}

	public static Marker copyMarker(Marker m)
	{
		if (m == null)
		{
			return new Marker((dc.String?)null, 0, 0, 0, 0, 0.0, 0.0, 0, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, (dc.String?)null, false, (dc.String?)null);
		}
		return new Marker(m.kind, m.cx, m.cy, m.width, m.height, m.xr, m.yr, m.dir, m.customId, m.itemId, m.lightId, m.mobId, m.levelId, m.layerId, m.offset, m.playMode, m.playSpeed, m.blendMode, m.color, m.color2, m.ignoreTwitch, m.rotation);
	}
}
