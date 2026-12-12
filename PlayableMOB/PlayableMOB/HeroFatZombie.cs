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

public class HeroFatZombie : FatZombie
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroFatZombie? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? rollSkill, jumpSkill;

	public static void create(Hero hero)
	{
		if (inst == null)
		{
			var m = new HeroFatZombie(dc.pr.Game.Class.ME.curLevel, ((Entity)hero).cx, ((Entity)hero).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)hero).dir;
			((Entity)m).init();
			m.playerInit();
		}
	}

	public HeroFatZombie(Level lvl, int x, int y, int dmgTier, int lifeTier) : base(lvl, x, y, dmgTier, lifeTier) { }

	public void playerInit()
	{
		rollSkill = Utils.FindOldSkill(this, "rollUp");
		jumpSkill = Utils.FindOldSkill(this, "jump");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}


	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;

		if (rollSkill != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(rollSkill); }
		if (jumpSkill != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(jumpSkill); }

		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}

	public override void destroy() { inst = null; base.destroy(); }
}
