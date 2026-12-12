using System;
using System.Collections.Generic;
using HaxeProxy.Runtime;
using ModCore;
using ModCore.Events.Interfaces.Game;
using ModCore.Events.Interfaces.Game.Hero;
using ModCore.Menu;
using ModCore.Mods;
using ModCore.Modules;
using ModCore.Storage;
using ModCore.Utilities;
using ModCore.Events.Interfaces.Game.Save;
using dc;
using dc.en;
using dc.en.hero;
using dc.level;
using dc.pr;
using dc.tool;
using Game = dc.pr.Game;
using Key = dc.hxd.Key;

namespace PlayableMOB;

public class PlayableMOB : ModBase, IOnHeroUpdate, IModMenu, IOnBeforeSavingSave, IOnAfterLoadingSave,
	IOnFrameUpdate, IOnGameExit
{
	private Hero? overriddenHero;
	private MonsterPicker? picker;
	private Game? pickerRequest;
	private (dc.ui.Options Menu, dc.ui.OptionWidget Row, dc.ui.Text Label)? pickerKeyCapture;
	private readonly HashSet<int> pickerKeysDown = new();

	public static PlayableMOB? inst { get; private set; }
	public static Config<Configs> config { get; } = new Config<Configs>("PlayableMOB");

	// Active monster tracking — each Hero class sets this in create() and clears in destroy()
	public static Entity? activeMonster;

	// 怪物注册表（按类型分组排列，分类参考 res/data.cdb 的 group）
	// —— 普通怪（group 0-3，索引 0..14，共 15 个）——
	private static readonly List<Action<Hero>> monsterFactories = new()
	{
		HeroEnforcer.create,
		HeroMage360.create,
		HeroShield.create,
		HeroBomber.create,
		HeroGolem.create,
		HeroFatZombie.create,
		HeroEarthquaker.create,
		HeroStomper.create,
		HeroRampager.create,
		HeroArbiter.create,
		HeroLibrarian.create,
		HeroComboter.create,
		HeroU28VacuumCleaner.create,
		HeroHurler.create,
		HeroBatKamikaze.create,
		// —— 特殊怪（group 4，索引 15..18，共 4 个）——
		HeroShopMimic.create,
		HeroMedusa.create,
		HeroAxeStatue.create,
		HeroTick.create,
	// —— BOSS（group 5，索引 19..29，共 11 个）——
		HeroKingsHand.create,
		HeroQueen.create,
		HeroDooku.create,
		HeroDeath.create,
		HeroGardenerBoss.create,
		HeroCollectorBoss.create,
		HeroTimeKeeper.create,
		HeroBehemoth.create,
		HeroGiant.create,
		HeroBeholder.create,
		HeroDookuBeast.create,
	};

	// 怪物英文显示名（也是配置项 monsterEnabled 的键，顺序必须与 monsterFactories 一致）
	private static readonly List<string> monsterNames = new()
	{
		"Enforcer",
		"Mage 360",
		"Shield",
		"Bomber",
		"Golem",
		"Fat Zombie",
		"Earthquaker",
		"Stomper",
		"Rampager",
		"Arbiter",
		"Librarian",
		"Comboter",
		"Vacuum Cleaner",
		"Hurler",
		"Bat Kamikaze",
		"Shop Mimic",
		"Medusa",
		"Axe Statue",
		"Tick",
		"Kings Hand",
		"Queen",
		"Dooku",
		"Death",
		"Gardener Boss",
		"Collector",
		"Time Keeper",
		"Behemoth",
		"Giant",
		"Beholder",
		"DookuBeast",
	};

	// 怪物中文名
	private static readonly List<string> monsterNamesCn = new()
	{
		"盾斧", "360法师", "盾牌兵", "轰炸机", "魔像", "胖子僵尸", "撼地者", "践踏者",
		"狂暴者", "仲裁者", "图书管理员", "连击者", "吸尘器", "投掷者", "自爆蝙蝠",
		"宝箱怪", "美杜莎", "斧头雕像", "蜱虫",
		"国王之手", "女王", "德古拉", "死神", "稻草人", "收藏家", "时光守护者", "看守者", "巨人",
		"肿胀眼魔", "德古拉（二阶段）",
	};

	private static readonly string[] monsterPortraitIds =
	{
		"Enforcer", "Mage360", "Shield", "Bomber", "Golem", "FatZombie", "Earthquaker", "Stomper",
		"Rampager", "Arbiter", "Librarian", "Comboter", "U28_VacuumCleaner", "Hurler", "BatKamikaze",
		"ShopMimic", "Medusa", "AxeStatue", "Tick", "KingsHand", "Queen", "Dooku", "Death",
		"GardenerBoss", "Collector", "TimeKeeper", "Behemoth", "Giant", "Beholder", "DookuBeast",
	};

	// 设置菜单分类：分类名 -> 在 monsterFactories 中的起止索引（前闭后开）
	private static readonly (string Category, int Start, int End)[] monsterCategories =
	{
		("普通怪", 0, 15),
		("特殊怪", 15, 19),
		("Boss", 19, 30),
	};

	// Boss 技能说明按注册顺序排列。
	private static readonly string[] bossSkillDocs = new string[]
	{
		"技能：J圆斩 K冲锋 L重斩 U践踏 I地裂 H盾冲 X手雷 C大炸弹",
		"技能：J突刺 K火波 L冲击波 U抓取 H后跳 X过载盾 C嘲讽 I次元斩",
		"技能：J射击 K岩浆球 U弹幕 I地刺 H隐身 X抓取 C噬魂",
		"技能：J镰刀连击 K大镰下劈 L大镰上挑 U掷镰 I魂弹 H魂爆 X魂终极",
		"技能：J锄头 K叉子 L镰刀A U镰刀B I铲子 H上铲 X藤蔓 C践踏",
		"技能：J冲刺 K旋转 L激光 U践踏 I火墙",
		"技能：J前斩 K冲刺 L暴击钩爪 I暴击重击 H手里剑 X烟雾弹+环形飞镖",
		"技能：J普攻 K冲击波 L跳砸 U火焰护甲",
		"技能：J激光",
		"技能：J冲刺 K尖刺 L召唤触手 U强化尖刺 I冲击波",
		"技能：J火球 K点燃 L头部激光 U追踪激光 I墙岩 H践踏 X抓取 C蝙蝠弹幕",
	};

	/// <summary>Returns true if the monster at the given index is enabled (defaults to true).</summary>
	private static bool IsMonsterEnabled(int index)
	{
		if (index < 0 || index >= monsterNames.Count) return false;
		string name = monsterNames[index];
		return !config.Value.monsterEnabled.TryGetValue(name, out bool en) || en;
	}

	private static int currentIndex = 0;
	private static int MonsterCount => monsterFactories.Count;

	public PlayableMOB(ModInfo info) : base(info)
	{
		inst = this;
		info.Version = "1.0.0";
		info.DCCMVersion = "35.9.23";
	}

	public override void Initialize()
	{
		var bindings = config.Value.enforcer.bindings;
		if (bindings.Remove("cyclePrev") | bindings.Remove("cycleNext")) SavePickerSettings();
		Hook_Game.update += CaptureSkillInput;
		Hook_Level.registerEntity += RegisterEntity;
		Hook_Level.onDispose += OnLevelDispose;
		Hook__Save.syncGameData += SyncGameData;
		dc.hxd.Hook__Key.onEvent += OnKeyEvent;
		TimeKeeperCombat.Install();
		((Module)this).Logger.Information("PlayableMOB mod initialized");
	}

	private static dc.en.Mob? InputOwner(dc.pr.Game? game)
	{
		if (game?.curLevel is not { } level || level.destroyed || game.paused || game.hero?._level != level
			|| inst?.pickerRequest == game
			|| !config.Value.enabled || activeMonster is not dc.en.Mob { destroyed: false } mob || mob._level != level)
			return null;
		return mob;
	}

	private static void OnLevelDispose(Hook_Level.orig_onDispose orig, Level level)
	{
		if (inst?.picker?.Level == level) inst.ClosePicker();
		if (activeMonster?._level == level) DetachCurrent();
		if (inst?.overriddenHero?._level == level) inst.enableHero();
		CollectPlayerForms(level);
		orig(level);
	}

	private static bool IsPlayerForm(Entity? entity) =>
		entity is dc.en.Mob && entity.GetType().Assembly == typeof(PlayableMOB).Assembly;

	private static void RegisterEntity(Hook_Level.orig_registerEntity orig, Level level, Entity entity)
	{
		orig(level, entity);
		// Player forms have no native Hxbit class ID. Keep their gameplay registration.
		if (IsPlayerForm(entity)) level.savedEntities.remove(entity);
	}

	private static void SyncGameData(Hook__Save.orig_syncGameData orig, User user, GameData data, Game game)
	{
		inst?.ReleaseForSave(game);
		orig(user, data, game);
	}

	private static void OnKeyEvent(dc.hxd.Hook__Key.orig_onEvent orig, dc.hxd.Event e)
	{
		var kind = e.kind.Index;
		if (kind == dc.hxd.EventKind.Indexes.EFocusLost)
		{
			SkillInput.Clear();
			inst?.pickerKeysDown.Clear();
			if (inst != null) inst.pickerRequest = null;
		}
		if (kind == dc.hxd.EventKind.Indexes.EKeyUp && inst?.pickerKeysDown.Remove(e.keyCode) == true) return;
		if (kind == dc.hxd.EventKind.Indexes.EKeyDown || kind == dc.hxd.EventKind.Indexes.EPush)
		{
			int key = kind == dc.hxd.EventKind.Indexes.EKeyDown ? e.keyCode : e.button;
			if (kind == dc.hxd.EventKind.Indexes.EKeyDown && inst?.HandlePickerKeyDown(key) == true) return;
			if (key >= 0 && InputOwner(Game.Class.ME) is { } owner && !Key.Class.isDown.Invoke(key))
				SkillInput.RecordPress(owner, key);
		}
		orig(e);
	}

	private static void CaptureSkillInput(Hook_Game.orig_update orig, dc.pr.Game game)
	{
		var owner = InputOwner(game);
		if (owner != null && Utils.UsesMonsterTargeting(owner)
			&& (owner.aTarget == null || owner.aTarget.destroyed || owner.aTarget.life <= 0))
			Utils.SetMonsterTarget(owner, null);
		SkillInput.Capture(owner);
		orig(game);
	}

	public string GetName() => "Playable MOB";

	public void BuildMenu(dc.ui.Options options)
	{
		((dc.ui.Text)((dc.ui.OptionsBase)options).title).set_text(StringUtils.AsHaxeString("Playable MOB Settings".ToUpper()));
		((dc.ui.OptionsBase)options).createScroller(0.0);

		bool enabled = config.Value.enabled;
		((dc.ui.OptionsBase)options).addToggleWidget(
			StringUtils.AsHaxeString("Activate mod"),
			StringUtils.AsHaxeString("Achievements disabled while active"),
			(HlFunc<bool>)delegate { config.Value.enabled = !config.Value.enabled; return config.Value.enabled; },
			new Ref<bool>(ref enabled), ((dc.ui.OptionsBase)options).scrollerFlow);

		bool flag = !config.Value.enforcer.overrideHero;
		((dc.ui.OptionsBase)options).addToggleWidget(
			StringUtils.AsHaxeString("Disable override"),
			StringUtils.AsHaxeString("Play as both mob and Beheaded"),
			(HlFunc<bool>)delegate { config.Value.enforcer.overrideHero = !config.Value.enforcer.overrideHero; return !config.Value.enforcer.overrideHero; },
			new Ref<bool>(ref flag), ((dc.ui.OptionsBase)options).scrollerFlow);

		AddPickerKeySetting(options);

		// ── 按类型分组的怪物开关 ──
		foreach (var cat in monsterCategories)
		{
			// 分类标题（如：普通怪 / 特殊怪 / BOSS）
			((dc.ui.OptionsBase)options).addSeparator(
				StringUtils.AsHaxeString(cat.Category),
				((dc.ui.OptionsBase)options).scrollerFlow);
			for (int i = cat.Start; i < cat.End; i++)
			{
				string name = monsterNames[i];
				string cnName = (i < monsterNamesCn.Count) ? monsterNamesCn[i] : "";
				string label = string.IsNullOrEmpty(cnName) ? name : name + "（" + cnName + "）";
				int idx = i;
				bool en = IsMonsterEnabled(idx);
				((dc.ui.OptionsBase)options).addToggleWidget(
					StringUtils.AsHaxeString(label),
					StringUtils.AsHaxeString(""),
					(HlFunc<bool>)delegate {
						config.Value.monsterEnabled[name] = !IsMonsterEnabled(idx);
						return config.Value.monsterEnabled[name];
					},
					new Ref<bool>(ref en),
					((dc.ui.OptionsBase)options).scrollerFlow);
				// BOSS 开关下方直接附上该 Boss 的技能键位介绍
				int docIdx = i - 19;
				if (docIdx >= 0 && docIdx < bossSkillDocs.Length)
				{
					((dc.ui.OptionsBase)options).addSeparator(
						StringUtils.AsHaxeString(bossSkillDocs[docIdx]),
						((dc.ui.OptionsBase)options).scrollerFlow);
				}
			}
		}

		((dc.ui.OptionsBase)options).updateScroller();
	}

	private void AddPickerKeySetting(dc.ui.Options options)
	{
		pickerKeyCapture = null;
		var row = options.addSimpleWidget("变身面板按键".AsHaxeString(), null!, (HlAction)(() => { }),
			Ref<int>.In(0), options.scrollerFlow);
		var label = Assets.Class.makeText.Invoke(PickerKeyLabel(), null, true, row);
		row.onValidate = (HlAction)(() =>
		{
			pickerKeyCapture = (options, row, label);
			label.set_text("按下新按键（Esc 取消）".AsHaxeString());
		});
		row.onUpdate = (HlAction)(() =>
		{
			if (pickerKeyCapture is { } capture && capture.Row == row && !IsCapturingPickerKey(capture))
			{
				pickerKeyCapture = null;
				label.set_text(PickerKeyLabel());
			}
		});
	}

	private static bool IsCapturingPickerKey((dc.ui.Options Menu, dc.ui.OptionWidget Row, dc.ui.Text Label) capture) =>
		!capture.Menu.destroyed && dc.ui.Options.Class.ME == capture.Menu && capture.Row.parent != null
		&& capture.Menu.curWidgetId == capture.Menu.widgets.indexOf(capture.Row, null);

	private static dc.String PickerKeyLabel()
	{
		int key = config.Value.monsterPickerKey;
		if (key is >= '0' and <= '9') return ((char)key).ToString().AsHaxeString();
		string name = Enum.IsDefined((ConsoleKey)key) ? ((ConsoleKey)key).ToString() : $"键码 {key}";
		return name.AsHaxeString();
	}

	private static void SavePickerSettings()
	{
		try { config.Save(); }
		catch (Exception ex) { Utils.log("PlayableMOB: could not save key settings: " + ex.Message); }
	}

	private bool HandlePickerKeyDown(int key)
	{
		if (pickerKeysDown.Contains(key)) return true;
		if (key <= 0 || Key.Class.isDown.Invoke(key)) return false;

		if (pickerKeyCapture is { } capture && IsCapturingPickerKey(capture))
		{
			pickerKeyCapture = null;
			if (key != 27)
			{
				config.Value.monsterPickerKey = key;
				SavePickerSettings();
			}
			capture.Label.set_text(PickerKeyLabel());
		}
		else if (picker != null)
		{
			if (!picker.HandleKey(key)) return false;
		}
		else
		{
			var game = Game.Class.ME;
			if (key != config.Value.monsterPickerKey || !CanOpenPicker(game)) return false;
			pickerRequest = game;
		}

		pickerKeysDown.Add(key);
		return true;
	}

	private static bool CanOpenPicker(Game? game) =>
		config.Value.enabled && game is { destroyed: false, paused: false, curLevel: { destroyed: false } level,
			hero: { destroyed: false, life: > 0 } hero }
		&& hero._level == level && !Main.Class.ME.isLoading && !game.hasCinematic();

	void IOnFrameUpdate.OnFrameUpdate(double dt)
	{
		try
		{
			if (picker is { } open)
			{
				bool sameContext = config.Value.enabled && Game.Class.ME == open.Game && !open.Game.destroyed
					&& !Main.Class.ME.isLoading && open.Game.curLevel == open.Level && !open.Level.destroyed
					&& open.Game.hero == open.Hero && open.Hero._level == open.Level && !open.Hero.destroyed && open.Hero.life > 0;
				if (!sameContext || !open.Game.paused)
				{
					ClosePicker();
					return;
				}
				if (!open.CloseRequested)
				{
					open.Update();
					return;
				}

				ClosePicker();
				if (open.ConfirmedIndex is int index && CanOpenPicker(open.Game))
					TransformInto(open.Hero, index);
			}
			else if (pickerRequest is { } game)
			{
				pickerRequest = null;
				if (game == Game.Class.ME && CanOpenPicker(game)) OpenPicker(game);
			}
		}
		catch (Exception ex)
		{
			Utils.log("PlayableMOB: monster picker failed: " + ex);
			ClosePicker();
		}
	}

	private void OpenPicker(Game game)
	{
		var entries = new List<MonsterPicker.Entry>();
		foreach (var (category, start, end) in monsterCategories)
		{
			for (int i = start; i < end; i++)
			{
				if (!IsMonsterEnabled(i)) continue;
				int docIdx = i - monsterCategories[2].Start;
				string? skills = (uint)docIdx < (uint)bossSkillDocs.Length ? bossSkillDocs[docIdx] : null;
				entries.Add(new MonsterPicker.Entry(i, monsterNamesCn[i], category, monsterPortraitIds[i], skills));
			}
		}

		picker = new MonsterPicker(game, game.curLevel, game.hero, entries, currentIndex);
		SkillInput.Clear();
		game.modalPause(Ref<bool>.In(false));
		dc.hxd.System.Class.setCursor.Invoke(new dc.hxd.Cursor.Default());
	}

	private void ClosePicker()
	{
		pickerRequest = null;
		var open = picker;
		picker = null;
		if (open == null) return;
		try { open.Dispose(); }
		finally
		{
			if (open.Game == Game.Class.ME && !open.Game.destroyed && open.Game.paused) open.Game.resume();
		}
	}

	void IOnGameExit.OnGameExit() => ClosePicker();

	private void disableHero(Hero hero)
	{
		((Entity)hero).visible = false;
		hero.heroHead.heroHasHead = false;
		hero.controller.manualLock = true;
		((Entity)hero).setAffectS(5, 99999.0, Ref<double>.Null, (bool?)null);
		bool hasEntityTouchChecks = ((Entity)hero).hasEntityTouchChecks;
		((Entity)hero).disableAllPhysics(new Ref<bool>(ref hasEntityTouchChecks));
		overriddenHero = hero;
	}

	private void enableHero()
	{
		var hero = overriddenHero;
		overriddenHero = null;
		if (hero == null || hero.destroyed || hero._level == null) return;
		((Entity)hero).visible = true;
		hero.heroHead.heroHasHead = true;
		hero.controller.manualLock = false;
		((Entity)hero).removeAllAffects(5);
		((Entity)hero).set_sprAlpha(1.0);
		bool hasEntityTouchChecks = ((Entity)hero).hasEntityTouchChecks;
		((Entity)hero).enableAllPhysics(new Ref<bool>(ref hasEntityTouchChecks));
	}

	private void heroTrack(Entity? e)
	{
		if (config.Value.enforcer.overrideHero && e != null)
		{
			Hero hero = dc.pr.Game.Class.ME.hero;
			// Keep the (hidden) hero a few tiles in front of the mob.
			// Many boss skills aim/turn using aTarget.cx < self.cx; with the
			// hero exactly on top of the boss those checks degenerate and the
			// skills fire in the wrong direction.
			((Entity)hero).cx = e.cx + e.dir * 1;
			((Entity)hero).cy = e.cy;
			((Entity)hero).dir = e.dir;
		}
	}

	private static bool AnyAlive => activeMonster != null && !activeMonster.destroyed;

	private static void DestroyCurrent()
	{
		var monster = DetachCurrent();
		if (monster is { destroyed: false, _level: { destroyed: false } }) monster.destroy();
	}

	private static Entity? DetachCurrent()
	{
		var monster = activeMonster;
		activeMonster = null;
		SkillInput.Clear();
		return monster;
	}

	private static void CreateByIndex(Hero hero, int index)
	{
		if (index >= 0 && index < MonsterCount)
		{
			if (!IsMonsterEnabled(index)) return;
			Utils.log("PlayableMOB: CreateByIndex index=" + index
				+ " name=" + (index < monsterNames.Count ? monsterNames[index] : "?"));
			try
			{
				monsterFactories[index](hero);
				if (AnyAlive && activeMonster is dc.en.Mob mob && Utils.UsesMonsterTargeting(mob))
				{
					Utils.SetSkillsManual(mob);
					mob.resetQueuedOldSkill();
					mob.isOutOfGame = false;
					Utils.SetMonsterTarget(mob, null);
				}
				if (AnyAlive) currentIndex = index;
			}
			catch (Exception ex)
			{
				((Module)inst!).Logger.Error($"Failed to create monster at index {index}: {ex.Message}");
			}
		}
	}

	// The transition snapshot enters through syncGameData before the save event.
	void IOnBeforeSavingSave.OnBeforeSavingSave(IOnBeforeSavingSave.EventData data)
	{
		if (Game.Class.ME is { } game && game.user == data.Data) ReleaseForSave(game);
	}

	private void ReleaseForSave(Game game)
	{
		if (picker?.Game == game) ClosePicker();
		var formLevel = activeMonster?._level;
		try
		{
			if (formLevel?.game == game)
			{
				Utils.log("PlayableMOB: releasing active monster before save snapshot");
				DestroyCurrent();
			}
		}
		finally
		{
			if (overriddenHero?._level?.game == game) enableHero();
		}

		// Destroy queues disposal. Finish it before Hxbit walks the saved teams.
		if (formLevel?.game == game) PrepareLevelForSave(formLevel);
		var currentLevel = game.curLevel;
		if (currentLevel != null && currentLevel != formLevel) PrepareLevelForSave(currentLevel);
		if (game.subLevels is { } levels)
		{
			for (int i = 0; i < levels.length; i++)
				if (levels.getDyn(i) is Level level && level != formLevel && level != currentLevel)
					PrepareLevelForSave(level);
		}
	}

	private static void PrepareLevelForSave(Level level)
	{
		if (level.destroyed) return;
		if (IsPlayerForm(level.boss)) level.boss = null!;

		// A failed spawn may have registered an entity before assigning activeMonster.
		var entities = level.entities;
		for (int i = entities.length - 1; i >= 0; i--)
			if (entities.getDyn(i) is Entity { destroyed: false } entity && IsPlayerForm(entity))
				entity.destroy();

		CollectPlayerForms(level);
	}

	private static void CollectPlayerForms(Level level)
	{
		if (level.destroyed) return;
		var pending = level.entitiesGC;
		for (int i = 0; i < pending.length; i++)
		{
			if (pending.getDyn(i) is not Entity entity || !IsPlayerForm(entity)) continue;
			level.runEntitiesGC();
			return;
		}
	}

	void IOnAfterLoadingSave.OnAfterLoadingSave(dc.User data)
	{
		ClosePicker();
		// Never keep a monster reference across a save load; each monster
		// create() re-checks its own singleton anyway.
		DetachCurrent();
		overriddenHero = null;
	}

	void IOnHeroUpdate.OnHeroUpdate(double dt)
	{
		var game = dc.pr.Game.Class.ME;
		if (game?.curLevel is not { destroyed: false, map: not null } level || game.paused
			|| game.hero is not { destroyed: false } hero || hero._level != level) return;
		if (activeMonster is { } monster && (monster.destroyed || monster._level != level)) DestroyCurrent();
		if (overriddenHero != null && overriddenHero != hero) enableHero();

		if (config.Value.enforcer.overrideHero)
		{
			if (AnyAlive && overriddenHero == null) disableHero(hero);
			else if (!AnyAlive) enableHero();
		}
		else enableHero();

		if (!config.Value.enabled)
		{
			if (AnyAlive) DestroyCurrent();
			enableHero();
			return;
		}

		if (pickerRequest == null && Utils.pressed(config.Value.enforcer.bindings["toggle"]))
		{
			if (AnyAlive) { DestroyCurrent(); ((Entity)hero).set_sprAlpha(1.0); }
			else
			{
				int index = IsMonsterEnabled(currentIndex)
					? currentIndex
					: Enumerable.Range(0, MonsterCount).FirstOrDefault(IsMonsterEnabled, -1);
				TransformInto(hero, index);
			}
		}

		if (activeMonster != null && !activeMonster.destroyed) heroTrack(activeMonster);
	}

	private static void TransformInto(Hero hero, int index)
	{
		if (!IsMonsterEnabled(index) || (index == currentIndex && AnyAlive)
			|| hero._level?.map?.getRoomAt(hero.cx, hero.cy) == null) return;

		DestroyCurrent();
		CreateByIndex(hero, index);
		if (!AnyAlive) inst?.enableHero();
		hero.set_sprAlpha(1.0);
	}
}
