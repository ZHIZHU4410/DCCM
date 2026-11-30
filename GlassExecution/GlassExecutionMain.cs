using dc.en;
using dc.hxd;
using dc.hxd.res;
using dc.pr;
using dc.tool.atk;
using dc.tool.weap;
using dc.ui;
using HaxeProxy.Runtime;
using ModCore.Events.Interfaces.Game;
using ModCore.Events.Interfaces.Game.Hero;
using ModCore.Menu;
using ModCore.Mods;
using ModCore.Storage;
using ModCore.Utilities;

namespace GlassExecution;

public sealed class GlassExecutionMain(ModInfo info) : ModBase(info), IOnFrameUpdate, IOnHeroDispose, IOnGameExit, IModMenu
{
    private const double CellSize = 24;
    private const int MinSlashCount = 1;
    private const int MaxSlashCount = 8;
    private static readonly Config<GlassExecutionSettings> Settings = new("GlassExecution");
    private GlassView? _view;
    private Sound? _shatterSound;
    private bool _soundUnavailable;
    private static int SlashCount => System.Math.Clamp(Settings.Value.SlashCount, MinSlashCount, MaxSlashCount);

    public override void Initialize()
    {
        _view = new GlassView(Logger);
        _view.Register();
        Hook_StartSword.onExecute += OnExecute;
        Logger.Information("碎界破刀已加载。生锈的刀可以击碎视野并处决屏幕内的敌人。");
    }

    void IOnFrameUpdate.OnFrameUpdate(double dt) => _view?.Update();

    void IOnHeroDispose.OnHeroDispose() => _view?.Clear();

    string IModMenu.GetName() => "碎界破刀";

    void IModMenu.BuildMenu(Options options)
    {
        options.title.set_text("碎界破刀".AsHaxeString());
        options.createScroller(1);
        options.addSliderWidget(
            "每次挥刀的斩击次数".AsHaxeString(),
            new HlAction<double>(value =>
            {
                int count = System.Math.Clamp((int)System.Math.Round(value), MinSlashCount, MaxSlashCount);
                if (Settings.Value.SlashCount == count)
                    return;

                Settings.Value.SlashCount = count;
                Settings.Save();
            }),
            SlashCount, Ref<double>.In(1), options.scrollerFlow,
            Ref<bool>.In(false), Ref<bool>.In(true), Ref<double>.In(MinSlashCount), Ref<double>.In(MaxSlashCount),
            null, Ref<int>.Null);
        options.updateScroller();
    }

    void IOnGameExit.OnGameExit()
    {
        Hook_StartSword.onExecute -= OnExecute;
        _view?.Dispose();
        _view = null;
    }

    private bool OnExecute(Hook_StartSword.orig_onExecute orig, StartSword sword)
    {
        var hero = sword.owner;
        var level = hero?._level;
        var skill = sword.get_curSkillInf();

        bool originalHit = orig(sword);
        if (hero is null || level is null || level.game is not { } game || game.hero != hero ||
            game.curLevel != level || hero._level != level || hero.destroyed || hero.life <= 0 ||
            game.paused || game.hasCinematic() || skill is null || level.viewport is not { } viewport)
            return originalHit;

        double x = (hero.cx + hero.xr) * CellSize + hero.dir * 17;
        double y = (hero.cy + hero.yr) * CellSize - hero.hei * 0.55;
        _view?.Request(level, x, y, SlashCount);
        PlayShatter();

        // 死亡回调可以增删实体，先取得本次挥刀的目标快照。
        var targets = new List<Mob>();
        var entities = level.entities;
        for (int i = 0; entities is not null && i < entities.length; i++)
        {
            if (entities.getDyn(i) is not Mob mob || !IsEligible(mob, hero, level))
                continue;

            double worldX = (mob.cx + mob.xr) * CellSize;
            double worldY = (mob.cy + mob.yr) * CellSize - mob.hei * 0.5;
            if (System.Math.Abs(worldX - viewport.x) < viewport.wid * 0.5 &&
                System.Math.Abs(worldY - viewport.y) < viewport.hei * 0.5)
                targets.Add(mob);
        }

        var attacks = AttackUtils.Class;
        bool hit = originalHit;
        int burstCount = 0;
        foreach (var mob in targets)
        {
            if (hero.destroyed || hero.life <= 0 || hero._level != level || game.hasCinematic())
                break;
            if (!IsEligible(mob, hero, level))
                continue;

            double impactX = (mob.cx + mob.xr) * CellSize;
            double impactY = (mob.cy + mob.yr) * CellSize - mob.hei * 0.5;
            var damage = attacks.createFromHeroWeapon.Invoke(sword, skill);
            // 处决按目标血量给出高额基础伤害，沿用原版受击、减伤和 Boss 阶段处理。
            damage.overrideBaseDamage((object)System.Math.Clamp(mob.life * 3.0, 50_000.0, 5_000_000.0));
            damage.useHeroScaling = false;
            damage.sourceTier = 1;
            damage.dmgMultiplier = 1;
            attacks.hit.Invoke(damage, mob);

            if (!damage.isSuccess())
                continue;

            hit = true;
            if (burstCount++ < 4 && hero._level == level)
                level.fx?.brokenGlass(impactX, impactY);
        }

        return hit;
    }

    private static bool IsEligible(Mob mob, Hero hero, Level level) =>
        mob._level == level && !mob.destroyed && mob.life > 0 && mob._targetable &&
        mob.visible && hero.isOpponent(mob) && mob.canBeHitBy(hero);

    private void PlayShatter()
    {
        if (_soundUnavailable)
            return;

        try
        {
            _shatterSound ??= (Sound)Res.Class.get_loader.Invoke()
                .loadCache("sfx/inter/glass_break.wav".AsHaxeString(), Sound.Class);
            _shatterSound.play(false, 0.65, null, null);
        }
        catch (Exception error)
        {
            _soundUnavailable = true;
            Logger.Warning(error, "无法播放玻璃碎裂音效");
        }
    }
}

public sealed class GlassExecutionSettings
{
    public int SlashCount { get; set; } = 3;
}
