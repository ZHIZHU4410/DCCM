using System.Collections.Generic;
using HaxeProxy.Runtime;
using dc; using dc.en; using dc.en.hero; using dc.en.mob; using dc.level; using dc.pr; using dc.tool.skill;

namespace PlayableMOB;

public class HeroEarthquaker : Earthquaker
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroEarthquaker? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? cc1, cc2, cc3, cc4, quake;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroEarthquaker(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir; ((Entity)m).init(); m.playerInit();
		}
	}
	public HeroEarthquaker(Level lv, int x, int y, int dt, int lt) : base(lv, x, y, dt, lt) { }

	public void playerInit()
	{
		cc1 = Utils.FindOldSkill(this, "cc1");
		cc2 = Utils.FindOldSkill(this, "cc2");
		cc3 = Utils.FindOldSkill(this, "cc3");
		cc4 = Utils.FindOldSkill(this, "cc4");
		quake = Utils.FindOldSkill(this, "earthquake");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;
		if (cc1 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(cc1); }
		if (cc2 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(cc2); }
		if (cc3 != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(cc3); }
		if (cc4 != null && SkillInput.Take(this, 4)) { Utils.PreparePlayerSkill(cc4); }
		if (quake != null && SkillInput.Take(this, 5)) { Utils.PreparePlayerSkill(quake); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
