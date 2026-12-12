using System.Collections.Generic;
using HaxeProxy.Runtime;
using dc; using dc.en; using dc.en.hero; using dc.en.mob; using dc.level; using dc.pr; using dc.tool.skill;

namespace PlayableMOB;

public class HeroTick : Tick
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroTick? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? highSlash, followHigh, longSlash, followLong, jumpOver;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroTick(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier());
			((Entity)m).dir = ((Entity)h).dir;
			// Tick overrides init() — go through Entity.init chain
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroTick(Level lv, int x, int y, int dt, int lt) : base(lv, x, y, dt, lt) { }

	public void playerInit()
	{
		highSlash = Utils.FindOldSkill(this, "highSlash");
		followHigh = Utils.FindOldSkill(this, "followUp_highSlash");
		longSlash = Utils.FindOldSkill(this, "longSlash");
		followLong = Utils.FindOldSkill(this, "followUp_longSlash");
		jumpOver = Utils.FindOldSkill(this, "jumpOver");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;
		if (highSlash != null && SkillInput.Take(this, 1))  { Utils.PreparePlayerSkill(highSlash); }
		if (followHigh != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(followHigh); }
		if (longSlash != null && SkillInput.Take(this, 3))  { Utils.PreparePlayerSkill(longSlash); }
		if (followLong != null && SkillInput.Take(this, 4)) { Utils.PreparePlayerSkill(followLong); }
		if (jumpOver != null && SkillInput.Take(this, 5))   { Utils.PreparePlayerSkill(jumpOver); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
