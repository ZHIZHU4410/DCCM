using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.en.mob.boss;
using dc.level;
using dc.pr;
using dc.tool.skill;

namespace PlayableMOB;

public class HeroMedusa : Medusa
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroMedusa? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;
	private OldSkill? s1, s2, s3, s4, s5;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var room = dc.pr.Game.Class.ME.curLevel.map.getRoomAt(((Entity)h).cx, ((Entity)h).cy);
			bool f = false;
			if (room.getMarker(StringUtils.AsHaxeString("CustomSpot"), StringUtils.AsHaxeString("battleZone"), new Ref<bool>(ref f)) == null)
			{
				var m0 = Utils.copyMarker((dynamic)((dynamic)room.markers).getDyn(0));
				m0.kind = StringUtils.AsHaxeString("CustomSpot"); m0.cx = 0; m0.cy = 0; m0.width = 100; m0.height = 100;
				m0.customId = StringUtils.AsHaxeString("battleZone"); room.markers.push((object)m0);
			}
			var m = new HeroMedusa(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroMedusa(Level l, int x, int y, int d, int lt) : base(l, x, y, d, lt) { }

	public override void giveAchievements() { }
	public override void giveHeads() { }
	public override void tpHeroBackToTraining() { }

	public void playerInit()
	{
		Utils.bossInit((dc.en.mob.Boss)this);
		// Keep isOutOfGame=true (set by bossInit)
		s1 = Utils.FindOldSkill(this, "headSnakes");
		s2 = Utils.FindOldSkill(this, "gorgonLook");
		s3 = Utils.FindOldSkill(this, "frenzy");
		s4 = Utils.FindOldSkill(this, "frenzyFollowUp");
		s5 = Utils.FindOldSkill(this, "tailWhip");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}
	public override void fixedUpdate() { base.fixedUpdate(); if (!PlayableMOB.config.Value.enabled) return;
		if (s1 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(s1); }
		if (s2 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(s2); }
		if (s3 != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(s3); }
		if (s4 != null && SkillInput.Take(this, 4)) { Utils.PreparePlayerSkill(s4); }
		if (s5 != null && SkillInput.Take(this, 5)) { Utils.PreparePlayerSkill(s5); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
