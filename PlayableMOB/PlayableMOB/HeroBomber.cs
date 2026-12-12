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

public class HeroBomber : Bomber
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroBomber? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? ccSkill, bombSkill, diveSkill;

	public static void create(Hero hero)
	{
		if (inst == null)
		{
			var m = new HeroBomber(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			((Entity)m).init();
			m.playerInit();
		}
	}

	public HeroBomber(Level lvl, int x, int y, int dmgTier, int lifeTier) : base(lvl, x, y, dmgTier, lifeTier) { }

	public void playerInit()
	{
		ccSkill = Utils.FindOldSkill(this, "cc");
		bombSkill = Utils.FindOldSkill(this, "bomb");
		diveSkill = Utils.FindOldSkill(this, "skyDive");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}


	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;

		if (ccSkill != null && SkillInput.Take(this, 1))   { Utils.PreparePlayerSkill(ccSkill); }
		if (bombSkill != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(bombSkill); }
		if (diveSkill != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(diveSkill); }

		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}

	public override void destroy() { inst = null; base.destroy(); }
}
