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

public class HeroShield : Shield
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroShield? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? dashSkill;

	public static void create(Hero hero)
	{
		if (inst == null)
		{
			var m = new HeroShield(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			((Entity)m).init();
			m.playerInit();
		}
	}

	public HeroShield(Level lvl, int x, int y, int dmgTier, int lifeTier) : base(lvl, x, y, dmgTier, lifeTier) { }

	public void playerInit()
	{
		dashSkill = Utils.FindOldSkill(this, "dash");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;

		// Skill 1: dash
		if (dashSkill != null && SkillInput.Take(this, 1))
		{
			Utils.PreparePlayerSkill(dashSkill);
		}

		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}

	public override void destroy() { inst = null; base.destroy(); }
}
