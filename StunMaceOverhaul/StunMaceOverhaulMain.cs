using dc;
using dc.en;
using dc.pr;
using dc.tool;
using dc.tool.atk;
using dc.tool.skill;
using dc.tool.weap;
using HaxeProxy.Runtime;
using ModCore.Events.Interfaces.Game;
using ModCore.Events.Interfaces.Game.Hero;
using ModCore.Mods;
using SkillInfo = Hashlink.Virtuals.virtual_animId_animSpd_area_breachBonus_canCrit_charge_coolDown_critMul_dynamicCharge_earlyCombo_fxId_fxProps_glowColor_hitFrame_lockCtrlAfter_onionSkinFrame_onionSkinOffX_power_props_sfxCharge_sfxHit_sfxProps_sfxRelease_;

namespace StunMaceOverhaul;

public sealed class StunMaceOverhaulMain(ModInfo info) : ModBase(info), IOnHeroDispose, IOnGameExit
{
    private const double RangeScale = 3;
    private const double AttackSpeedScale = 3;
    private const double RootedDamageScale = 3;
    private const double RootSeconds = 3;
    private const int RootAffect = 15;
    private readonly List<RootWave> _waves = [];

    public override void Initialize()
    {
        Hook__Weapon.create += OnCreateWeapon;
        Hook_Weapon.canHit += OnCanHit;
        Hook_Weapon.get_attackSpeed += OnGetAttackSpeed;
        Hook_Weapon.initSkill += OnInitSkill;
        Hook_Weapon.dynOnFxFrame += OnWeaponFx;
        Hook_StunMace.onExecute += OnMaceExecute;
        Hook__AttackUtils.hit += OnHit;
        Hook_Level.postUpdate += OnLevelPostUpdate;
        Logger.Information("胡桃夹子强化已加载。攻速三倍，定身波与挥锤可命中墙后的敌人。");
    }

    void IOnHeroDispose.OnHeroDispose() => ClearWaves();

    void IOnGameExit.OnGameExit()
    {
        Hook__Weapon.create -= OnCreateWeapon;
        Hook_Weapon.canHit -= OnCanHit;
        Hook_Weapon.get_attackSpeed -= OnGetAttackSpeed;
        Hook_Weapon.initSkill -= OnInitSkill;
        Hook_Weapon.dynOnFxFrame -= OnWeaponFx;
        Hook_StunMace.onExecute -= OnMaceExecute;
        Hook__AttackUtils.hit -= OnHit;
        Hook_Level.postUpdate -= OnLevelPostUpdate;
        ClearWaves();
    }

    private static Weapon OnCreateWeapon(Hook__Weapon.orig_create orig, Hero hero, InventItem item)
    {
        var weapon = orig(hero, item);
        if (weapon is not StunMace mace || mace.areas is not { } areas)
            return weapon;

        for (int i = 0; i < areas.length; i++)
        {
            if ((Area?)areas.getDyn(i) is not { } area)
                continue;

            // Weapon construction places the centre at half the width plus the animation offset.
            double extraWidth = area.widPx * (RangeScale - 1);
            area.x += extraWidth * 0.5;
            area.widPx += extraWidth;
            area.heiPx *= RangeScale;
        }
        return weapon;
    }

    private static double OnGetAttackSpeed(Hook_Weapon.orig_get_attackSpeed orig, Weapon weapon)
    {
        double speed = orig(weapon);
        return weapon is StunMace ? speed * AttackSpeedScale : speed;
    }

    private static void OnInitSkill(Hook_Weapon.orig_initSkill orig, Weapon weapon, int index,
        SkillInfo skillInfo, WeaponSkill skill)
    {
        orig(weapon, index, skillInfo, skill);
        // The skill timer uses attack speed, but post-hit control lock is measured in fixed seconds.
        if (weapon is StunMace)
            skill.lockControlsAfterUseS /= AttackSpeedScale;
    }

    private static bool OnCanHit(Hook_Weapon.orig_canHit orig, Weapon weapon, Entity target, Area? area)
    {
        // Keep normal hits and environmental interactions. Only add geometry-only hits against enemy mobs.
        if (orig(weapon, target, area))
            return true;
        if (weapon is not StunMace || weapon.destroyed || target is not Mob mob || mob.destroyed || mob.life <= 0 ||
            weapon.owner is not { } hero || hero.destroyed || hero.life <= 0 || hero._level is null ||
            mob._level != hero._level || !hero.isOpponent(mob) || !mob.canBeHit())
            return false;

        area ??= GetCurrentArea(weapon);
        if (area is not { isCircle: true })
            return false;

        var (x, y) = GetAreaCenter(area);
        double dx = mob.get_targetSprPosX() - x;
        double dy = mob.get_targetSprPosY() - mob.hei * 0.5 - y;
        double radius = area.widPx * 0.5;
        // Match the native circle's separate rectangular-target and circular-target hitboxes.
        if (mob.useRectHitbox)
            return System.Math.Abs(dx) < mob.radius + radius * 0.75 &&
                   System.Math.Abs(dy) < mob.hei * 0.5 + radius * 0.75;

        double reach = radius + mob.radius;
        return dx * dx + dy * dy <= reach * reach;
    }

    private static Area? GetCurrentArea(Weapon weapon)
    {
        int cycle = weapon.get_cycle();
        return weapon.areas is { } areas && cycle >= 0 && cycle < areas.length
            ? (Area?)areas.getDyn(cycle)
            : null;
    }

    private static (double X, double Y) GetAreaCenter(Area area)
    {
        var source = area.relativeTo;
        return source is null
            ? (area.x, area.y)
            : (source.get_targetSprPosX() + area.x * source.dir,
                source.get_targetSprPosY() - source.hei * 0.5 + area.y);
    }

    private static void OnWeaponFx(Hook_Weapon.orig_dynOnFxFrame orig, Weapon weapon, WeaponSkill skill,
        SkillInfo skillInfo)
    {
        nint? previousFx = weapon.lastFx?.HashlinkPointer;
        orig(weapon, skill, skillInfo);
        if (weapon is not StunMace || weapon.lastFx is not { } fx || fx.HashlinkPointer == previousFx)
            return;

        fx.scaleX *= RangeScale;
        fx.scaleY *= RangeScale;
        fx.posChanged = true;
    }

    private bool OnMaceExecute(Hook_StunMace.orig_onExecute orig, StunMace mace)
    {
        var hero = mace.owner;
        if (hero is null || hero.destroyed || hero.life <= 0 || hero._level is not { } level ||
            level.game is not { } game || game.hero != hero || game.curLevel != level || game.hasCinematic() ||
            level.scroller is null || GetCurrentArea(mace) is not { isCircle: true } area)
            return orig(mace);

        var (centerX, centerY) = GetAreaCenter(area);
        _waves.Add(new RootWave(level, centerX, centerY, area.widPx * 0.5));

        // Apply the root before the native combo checks the target's status for this hit.
        var targets = new List<Mob>();
        var entities = level.entities;
        for (int i = 0; i < entities.length; i++)
        {
            if ((Entity?)entities.getDyn(i) is Mob mob && !mob.destroyed && mob.life > 0 &&
                hero.isOpponent(mob) && mace.canHit(mob, area))
                targets.Add(mob);
        }

        foreach (var mob in targets)
        {
            if (!mob.destroyed && mob.life > 0 && mob._level == level)
                mob.setAffectS(RootAffect, RootSeconds, Ref<double>.Null, true);
        }
        return orig(mace);
    }

    private static void OnHit(Hook__AttackUtils.orig_hit orig, AttackData attack, Entity target)
    {
        // StunMace already marks root hits as critical and supplies each combo step's crit multiplier.
        if (attack.sourceWeapon is not StunMace || !target.hasAffect(RootAffect))
        {
            orig(attack, target);
            return;
        }

        double originalMultiplier = attack.dmgMultiplier;
        attack.dmgMultiplier *= RootedDamageScale;
        try
        {
            orig(attack, target);
        }
        finally
        {
            attack.dmgMultiplier = originalMultiplier;
        }
    }

    private void OnLevelPostUpdate(Hook_Level.orig_postUpdate orig, Level level)
    {
        orig(level);
        if (_waves.Count == 0 || level.game is not { } game || game.curLevel != level)
            return;

        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            var wave = _waves[i];
            if (wave.Level == level && wave.Update(game.paused ? 0 : level.tmod))
                continue;
            wave.Remove();
            _waves.RemoveAt(i);
        }
    }

    private void ClearWaves()
    {
        foreach (var wave in _waves)
            wave.Remove();
        _waves.Clear();
    }
}
