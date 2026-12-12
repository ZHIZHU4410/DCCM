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

public class HeroBatKamikaze : BatKamikaze
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroBatKamikaze? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;
	private OldSkill? s1, s2;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroBatKamikaze(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroBatKamikaze(Level l, int x, int y, int d, int lt) : base(l, x, y, d, lt) { }

	public void playerInit()
	{
		s1 = Utils.FindOldSkill(this, "core");
		s2 = Utils.FindOldSkill(this, "turbo");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}
	public override void behaviourAi() { }

	public override void fixedUpdate() { base.fixedUpdate(); if (!PlayableMOB.config.Value.enabled) return;
		if (s1 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(s1); }
		if (s2 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(s2); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
