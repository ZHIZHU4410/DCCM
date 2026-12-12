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

public class HeroHurler : Hurler
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroHurler? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;
	private OldSkill? s1, s2, s3;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroHurler(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroHurler(Level l, int x, int y, int d, int lt) : base(l, x, y, d, lt) { }

	public void playerInit()
	{
		s1 = Utils.FindOldSkill(this, "jumpBack");
		s2 = Utils.FindOldSkill(this, "melee");
		s3 = Utils.FindOldSkill(this, "hurl");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}
	public override void behaviourAi() { }

	public override void fixedUpdate() { base.fixedUpdate(); if (!PlayableMOB.config.Value.enabled) return;
		if (s1 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(s1); }
		if (s2 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(s2); }
		if (s3 != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(s3); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy()
	{
		if (inst == this) inst = null;
		// The native destructor clears barrelSpr and dereferences it on every call.
		if (!destroyed) base.destroy();
	}
}
