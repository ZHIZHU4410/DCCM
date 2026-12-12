using System.Collections.Generic;
using HaxeProxy.Runtime;
using dc;
using dc.en;
using dc.en.hero;
using dc.en.mob;
using dc.level;
using dc.pr;
using dc.tool.skill;

namespace PlayableMOB;

public class HeroComboter : Comboter
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroComboter? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;
	private OldSkill? s1, s2, s3, s4;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroComboter(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroComboter(Level l, int x, int y, int d, int lt) : base(l, x, y, d, lt) { }

	public void playerInit()
	{
		s1 = Utils.FindOldSkill(this, "slash0");
		s2 = Utils.FindOldSkill(this, "slash1");
		s3 = Utils.FindOldSkill(this, "slash2");
		s4 = Utils.FindOldSkill(this, "blink");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}
	public override void behaviourAi() { }

	public override void fixedUpdate() { base.fixedUpdate(); if (!PlayableMOB.config.Value.enabled) return;
		if (s1 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(s1); }
		if (s2 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(s2); }
		if (s3 != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(s3); }
		if (s4 != null && SkillInput.Take(this, 4)) { Utils.PreparePlayerSkill(s4); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
