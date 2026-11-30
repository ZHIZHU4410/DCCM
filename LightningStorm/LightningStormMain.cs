using dc;
using dc.en;
using dc.pr;
using dc.tool._Cooldown;
using dc.tool.atk;
using dc.tool.weap;
using Hashlink.Virtuals;
using ModCore.Events.Interfaces.Game;
using ModCore.Mods;

namespace LightningStorm;

public sealed class LightningStormMain(ModInfo info) : ModBase(info), IOnGameExit
{
    private const double RangeMultiplier = 1.25;
    private const double PulseIntervalSeconds = 0.2;
    private const double PulseDamageMultiplier = 18.0;
    private const double CellSize = 24.0;
    private const int CriticalHitTag = 2;
    private const int LightningTickCooldown = 1281359872;
    private const int ArcColor = 0xCFFFFF;
    private const int EdgeColor = 0x4C69FF;

    public override void Initialize()
    {
        Hook_Lightning.tick += OnLightningTick;
        Logger.Information("闪电风暴已加载。按住闪电光束攻击键，射程为原版的 1.25 倍。");
    }

    void IOnGameExit.OnGameExit()
    {
        Hook_Lightning.tick -= OnLightningTick;
    }

    private static void OnLightningTick(Hook_Lightning.orig_tick orig, Lightning lightning)
    {
        var hero = lightning.owner;
        var level = hero?._level;
        var game = level?.game;
        if (hero is null || level is null || game is null || game.hero != hero)
        {
            orig(lightning);
            return;
        }

        if (hero.destroyed || hero.life <= 0 || !hero.awake || lightning.destroyed ||
            game.paused || game.hasCinematic())
            return;

        var skill = lightning.get_curSkillInf();
        var cooldown = hero.cd;
        if (skill?.area is not { } attackArea || cooldown is null ||
            cooldown.fastCheck.exists(LightningTickCooldown))
            return;

        // 使用原版闪电光束的冷却项，让放电节奏随游戏时间推进。
        var pulse = new CdInst(LightningTickCooldown, cooldown.baseFps * PulseIntervalSeconds);
        cooldown.fastCheck.set(LightningTickCooldown, pulse);
        cooldown.cdList.push(pulse);

        double sourceX = lightning.get_shootX();
        double sourceY = lightning.get_shootY();
        double farEdge = attackArea.offsetCaseX + attackArea.width * RangeMultiplier;
        var fx = level.fx;
        var target = FindTarget(hero, level, attackArea, farEdge);
        if (target is null)
        {
            if (fx is not null && level.map is not null)
                DrawEmptyArc(fx, hero, sourceX, sourceY, farEdge);
            return;
        }

        double targetX = (target.cx + target.xr) * CellSize;
        double targetY = (target.cy + target.yr) * CellSize - target.hei * 0.5;
        fx?.lightningBolt(sourceX, sourceY, targetX, targetY, 14.0,
            ArcColor, EdgeColor, 3.0, true, true);

        var attacks = AttackUtils.Class;
        var attack = attacks.createFromHeroWeapon.Invoke(lightning, skill);
        attack.dmgType = new DamageType.Electricity();
        attack.addTag(CriticalHitTag);
        attack.dmgMultiplier *= PulseDamageMultiplier;
        attacks.hit.Invoke(attack, target);

        if (fx is not null && hero._level == level && attack.isSuccess())
        {
            fx.electricHit(targetX, targetY, ArcColor);
            fx.impact(targetX, targetY, 20, EdgeColor, 0.8);
        }
    }

    private static void DrawEmptyArc(Fx fx, Hero hero, double sourceX, double sourceY, double farEdge)
    {
        int facing = hero.dir < 0 ? -1 : 1;
        double originX = (hero.cx + hero.xr) * CellSize;
        double endX = originX + facing * farEdge * CellSize;
        int startColumn = (int)System.Math.Floor(originX / CellSize);
        int endColumn = (int)System.Math.Floor(endX / CellSize);
        int row = (int)System.Math.Floor(sourceY / CellSize);

        // 与命中区共用前向边界，并在电弧所在高度截到第一个实墙的迎面边缘。
        for (int column = startColumn; (column - endColumn) * facing <= 0; column += facing)
        {
            if (hero.isPositionEmpty(column, row))
                continue;

            double wallX = (facing > 0 ? column : column + 1) * CellSize;
            endX = facing > 0 ? System.Math.Max(originX, wallX) : System.Math.Min(originX, wallX);
            break;
        }

        // 紧贴墙时，施法点可能已经越过墙面。此时从角色的位置画到墙面。
        if ((endX - sourceX) * facing <= 0)
            sourceX = originX;

        if ((endX - sourceX) * facing > 0)
            fx.lightningBolt(sourceX, sourceY, endX, sourceY, 10.0,
                ArcColor, EdgeColor, 2.6, true, true);
        else
            fx.electricHit(sourceX, sourceY, ArcColor);
    }

    private static Mob? FindTarget(Hero hero, Level level, virtual_height_offsetCaseX_offsetCaseY_shape_width_ area,
        double farEdge)
    {
        var entities = level.entities;
        if (entities is null)
            return null;

        double heroX = hero.cx + hero.xr;
        double heroCenterY = hero.cy + hero.yr - hero.hei * 0.5 / CellSize;
        // 原版矩形从面向方向的偏移开始，中心位于矩形宽度的一半处。
        double nearEdge = area.offsetCaseX;
        double centerY = heroCenterY + area.offsetCaseY;
        double halfHeight = area.height * 0.5;
        double bestDistanceSquared = double.PositiveInfinity;
        Mob? best = null;

        for (int i = 0; i < entities.length; i++)
        {
            if (entities.getDyn(i) is not Mob mob || mob._level != level || mob.destroyed ||
                mob.life <= 0 || !mob.isOnScreen || !mob.visible || !mob._targetable)
                continue;

            double dx = mob.cx + mob.xr - heroX;
            double mobCenterY = mob.cy + mob.yr - mob.hei * 0.5 / CellSize;
            double dy = mobCenterY - heroCenterY;
            double distanceSquared = dx * dx + dy * dy;
            double forward = dx * hero.dir;
            double halfTargetWidth = mob.radius * (mob.useRectHitbox ? 1.0 : 0.75) / CellSize;
            double halfTargetHeight = mob.useRectHitbox ? mob.hei * 0.5 / CellSize : halfTargetWidth;
            if (forward < 0 || forward + halfTargetWidth <= nearEdge || forward - halfTargetWidth >= farEdge ||
                System.Math.Abs(mobCenterY - centerY) >= halfHeight + halfTargetHeight ||
                distanceSquared > bestDistanceSquared || !hero.isOpponent(mob) ||
                !mob.canBeHitBy(hero) || !mob.canBeDetected())
                continue;

            // 敌人满足可见性和射程条件时，可以直接隔墙命中。
            best = mob;
            bestDistanceSquared = distanceSquared;
        }

        return best;
    }
}
