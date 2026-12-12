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

public class HeroGolem : Golem
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroGolem? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? punchSkill, teleSkill, stunSkill;

	public static void create(Hero hero)
	{
		if (inst == null)
		{
			var m = new HeroGolem(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			// The native init only registers stunGround for the angry variant.
			m.isAngry = true;
			((Entity)m).init();
			m.playerInit();
		}
	}

	public HeroGolem(Level lvl, int x, int y, int dmgTier, int lifeTier) : base(lvl, x, y, dmgTier, lifeTier) { }

	public void playerInit()
	{
		punchSkill = Utils.FindOldSkill(this, "megaPunch");
		teleSkill = Utils.FindOldSkill(this, "teleport");
		stunSkill = Utils.FindOldSkill(this, "stunGround");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}


	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;

		if (punchSkill != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(punchSkill); }
		if (teleSkill != null && SkillInput.Take(this, 2))  { Utils.PreparePlayerSkill(teleSkill); }
		if (stunSkill != null && SkillInput.Take(this, 3))  { Utils.PreparePlayerSkill(stunSkill); }

		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}

	public override void destroy() { inst = null; base.destroy(); }
}
