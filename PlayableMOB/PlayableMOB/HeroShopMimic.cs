using System.Collections.Generic;
using HaxeProxy.Runtime;
using dc; using dc.en; using dc.en.hero; using dc.en.inter; using dc.en.mob; using dc.level; using dc.pr; using dc.tool.skill;

namespace PlayableMOB;

public class HeroShopMimic : ShopMimic
{
	private MonsterMovement.JumpState jumpMovement;
	public static HeroShopMimic? inst { get; private set; }
	public Dictionary<string, KeyBind> keys => PlayableMOB.config.Value.enforcer.bindings;

	private OldSkill? cc, midRange, ranged, hook, jumpAway;

	public static void create(Hero h)
	{
		if (inst == null)
		{
			var m = new HeroShopMimic(dc.pr.Game.Class.ME.curLevel, ((Entity)h).cx, ((Entity)h).cy, Utils.DamageTier(), Utils.LifeTier(), new MerchantType.Heals(), new BonusAttackType.All(), null);
			((Entity)m).dir = ((Entity)h).dir;
			// ShopMimic overrides init() — go through Entity.init chain
			((Entity)m).init(); m.playerInit();
		}
	}
	public HeroShopMimic(Level lv, int x, int y, int dt, int lt, MerchantType mt, BonusAttackType ba, ItemDrop? itm) : base(lv, x, y, dt, lt, mt, ba, itm) { }

	public void playerInit()
	{
		cc = Utils.FindOldSkill(this, "cc");
		midRange = Utils.FindOldSkill(this, "midRange");
		ranged = Utils.FindOldSkill(this, "ranged");
		hook = Utils.FindOldSkill(this, "hook");
		jumpAway = Utils.FindOldSkill(this, "jumpAway");
		((Entity)this).set_team(dc.pr.Game.Class.ME.curLevel.teamHero);
		inst = this; PlayableMOB.activeMonster = (Entity)this;
	}

	public override void behaviourAi() { }

	public override void fixedUpdate()
	{
		base.fixedUpdate();
		if (!PlayableMOB.config.Value.enabled) return;
		if (cc != null && SkillInput.Take(this, 1))       { Utils.PreparePlayerSkill(cc); }
		if (midRange != null && SkillInput.Take(this, 2)) { Utils.PreparePlayerSkill(midRange); }
		if (ranged != null && SkillInput.Take(this, 3))   { Utils.PreparePlayerSkill(ranged); }
		if (hook != null && SkillInput.Take(this, 4))     { Utils.PreparePlayerSkill(hook); }
		if (jumpAway != null && SkillInput.Take(this, 5)) { Utils.PreparePlayerSkill(jumpAway); }
		MonsterMovement.Apply(this, keys, ref jumpMovement);
	}
	public override void destroy() { inst = null; base.destroy(); }
}
