using System.Collections.Generic;
using HaxeProxy.Runtime;
using dc; using dc.en; using dc.en.hero; using dc.en.mob; using dc.level; using dc.pr; using dc.tool.skill;

namespace PlayableMOB;

public class HeroRampager : Rampager
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroRampager? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? jumpBack, rampage, chain1, chain2;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroRampager(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir; ((Entity)m).init(); m.playerInit();
		}
	}
	public HeroRampager(Level lv, int x, int y, int dt, int lt) : base(lv, x, y, dt, lt) { }

	public void playerInit()
	{
		jumpBack = Utils.FindOldSkill(this, "jumpBack");
		chain1 = Utils.FindOldSkill(this, "chain 1");
		chain2 = Utils.FindOldSkill(this, "chain 2");
		rampage = Utils.FindOldSkill(this, "rampage");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;
		if (jumpBack != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(jumpBack); }
		if (chain1 != null && SkillInput.Take(this, 2))   { Utils.PreparePlayerSkill(chain1); }
		if (chain2 != null && SkillInput.Take(this, 3))   { Utils.PreparePlayerSkill(chain2); }
		if (rampage != null && SkillInput.Take(this, 4))  { Utils.PreparePlayerSkill(rampage); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
