using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using dc; using dc.en; using dc.en.hero; using dc.en.mob; using dc.level; using dc.pr; using dc.tool.skill;

namespace PlayableMOB;

public class HeroArbiter : Arbiter
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroArbiter? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? shoot0, shoot1, shoot2;
	// dodge is base.dodge (OldSkill)

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroArbiter(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			// Arbiter overrides init() to load tracks — go through Entity.init chain
			((Entity)m).init();
			m.playerInit();
		}
	}
	public HeroArbiter(Level lv, int x, int y, int dt, int lt) : base(lv, x, y, dt, lt) { }

	public void playerInit()
	{
		shoot0 = Utils.FindOldSkill(this, "shoot0");
		shoot1 = Utils.FindOldSkill(this, "shoot1");
		shoot2 = Utils.FindOldSkill(this, "shoot2");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;
		if (shoot0 != null && SkillInput.Take(this, 1)) { Utils.PreparePlayerSkill(shoot0); }
		if (shoot1 != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(shoot1); }
		if (shoot2 != null && SkillInput.Take(this, 3)) { Utils.PreparePlayerSkill(shoot2); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
