using dc.h2d;
using dc.hxd;
using dc.pr;
using HaxeProxy.Runtime;
using ModCore.Utilities;
using Hero = dc.en.Hero;
using Math = System.Math;
using Node = dc.h2d.Object;

namespace PlayableMOB;

internal sealed class MonsterPicker : IDisposable
{
	internal sealed record Entry(int Index, string Name, string Category, string MobId, string? Skills);
	private sealed record Category(string Name, Entry[] Entries);

	private const int Columns = 4;
	private const int PageSize = Columns * 2;
	private const int Width = 1000;
	private const int Height = 608;
	private const int TextColor = 0xF1F4F7;
	private const int Muted = 0xAABCCB;
	private const int Accent = 0x77E3DA;
	private const int Steel = 0x405F73;
	private const int ButtonColor = 0x243F52;
	private readonly Node root;
	private readonly Node panel;
	private readonly Node content;
	private readonly Category[] categories;
	private readonly Dictionary<string, Tile?> portraits = new();
	private int category;
	private int selection;
	private bool needsRedraw = true;
	private Entry[] CurrentEntries => categories[category].Entries;
	private int Page => selection / PageSize;
	private int PageCount => (CurrentEntries.Length + PageSize - 1) / PageSize;

	internal Game Game { get; }
	internal Level Level { get; }
	internal Hero Hero { get; }
	internal bool CloseRequested { get; private set; }
	internal int? ConfirmedIndex { get; private set; }

	internal MonsterPicker(Game game, Level level, Hero hero, IReadOnlyList<Entry> entries, int currentIndex)
	{
		var scene = dc.Main.Class.ME.root.getScene()
			?? throw new InvalidOperationException("Cannot open the monster picker without a game scene.");
		Game = game;
		Level = level;
		Hero = hero;
		categories = entries.GroupBy(entry => entry.Category).Select(group => new Category(group.Key, group.ToArray())).ToArray();
		for (int i = 0; i < categories.Length; i++)
		{
			int current = Array.FindIndex(categories[i].Entries, entry => entry.Index == currentIndex);
			if (current < 0) continue;
			category = i;
			selection = current;
			break;
		}

		root = new Node(null);
		try
		{
			panel = new Node(root);
			Box(panel, 0, 0, Width, Height, 0x101A28, Steel);
			Rect(panel, 22, 23, 4, 24, Accent);
			Label(panel, "选择变身", 36, 22, TextColor, 1.55);
			Label(panel, "方向键选择    Tab 切换分类    Enter 确认    Esc 返回", 22, 574, Muted);
			Box(panel, 20, 106, 700, 446, 0x16283C, 0x30495D);
			Box(panel, 734, 106, 246, 446, 0x121F31, 0x30495D);
			var scroll = new Interactive(700, 446, panel, null) { x = 20, y = 106, posChanged = true };
			scroll.onWheel = new HlAction<Event>(Scroll);
			content = new Node(panel);
			Button(panel, "取消", 750, 566, 88, Cancel);
			if (entries.Count > 0) Button(panel, "确认变身", 850, 566, 130, Confirm, 0x246056);

			scene.addChild(root);
			Update();
		}
		catch
		{
			root.remove();
			throw;
		}
	}

	internal void Update()
	{
		if (needsRedraw)
		{
			needsRedraw = false;
			DrawContent();
		}

		var scene = root.getScene();
		if (scene == null) return;
		double scale = Math.Min(scene.width / (Width + 28d), scene.height / (Height + 28d));
		panel.scaleX = panel.scaleY = scale;
		panel.x = (scene.width - Width * scale) * 0.5;
		panel.y = (scene.height - Height * scale) * 0.5;
		panel.posChanged = true;
	}

	internal bool HandleKey(int key)
	{
		switch (key)
		{
			case 9: CycleCategory(); return true;
			case 13: Confirm(); return true;
			case 27: Cancel(); return true;
			case 33: TurnPage(-1); return true;
			case 34: TurnPage(1); return true;
			case 37: MoveHorizontal(-1); return true;
			case 38: MoveVertical(-1); return true;
			case 39: MoveHorizontal(1); return true;
			case 40: MoveVertical(1); return true;
			default: return false;
		}
	}

	private void DrawContent()
	{
		content.removeChildren();
		if (categories.Length == 0)
		{
			Label(content, "请先在 Playable MOB 设置中启用怪物。", 44, 136, Muted);
			return;
		}

		for (int i = 0; i < categories.Length; i++)
		{
			int tab = i;
			Button(content, categories[i].Name, 20 + i * 128, 62, 116, () => ChooseCategory(tab),
				tab == category ? 0x246056 : ButtonColor);
		}

		int end = Math.Min((Page + 1) * PageSize, CurrentEntries.Length);
		for (int i = Page * PageSize; i < end; i++)
		{
			int slot = i % PageSize;
			DrawCard(i, 33 + slot % Columns * 173, 120 + slot / Columns * 190);
		}

		if (PageCount > 1)
		{
			if (Page > 0) Button(content, "上一页", 33, 508, 86, () => TurnPage(-1));
			if (Page + 1 < PageCount) Button(content, "下一页", 621, 508, 86, () => TurnPage(1));
			Label(content, $"{Page + 1} / {PageCount}", 344, 519, Muted);
		}

		DrawDetails(CurrentEntries[selection]);
	}

	private void DrawCard(int index, int x, int y)
	{
		const int cardWidth = 166;
		const int cardHeight = 176;
		var entry = CurrentEntries[index];
		bool selected = index == selection;
		var card = new Node(content) { x = x, y = y, posChanged = true };
		Box(card, 0, 0, cardWidth, cardHeight, selected ? 0x214C57 : 0x1B2C40, selected ? Accent : Steel);
		Rect(card, 11, 11, 144, 128, 0x0E1C2C);
		DrawPortrait(card, entry, 14, 14, 138, 122);
		Label(card, entry.Name, 11, 149, selected ? Accent : TextColor);
		int visibleCategory = category;
		int visiblePage = Page;
		var hit = Hit(card, cardWidth, cardHeight, () =>
		{
			if (category == visibleCategory && Page == visiblePage) Choose(index);
		});
		hit.onWheel = new HlAction<Event>(Scroll);
	}

	private void DrawDetails(Entry entry)
	{
		Box(content, 754, 124, 206, 186, 0x0E1C2C, Steel);
		DrawPortrait(content, entry, 760, 130, 194, 174);
		Label(content, entry.Name, 754, 325, TextColor, 1.35);
		Label(content, entry.Category, 754, 357, Accent);
		if (entry.Skills != null)
		{
			Rect(content, 754, 388, 206, 1, Steel);
			Label(content, entry.Skills, 754, 404, Muted, maxWidth: 206);
		}
	}

	private void DrawPortrait(Node parent, Entry entry, int x, int y, int width, int height)
	{
		if (!portraits.TryGetValue(entry.MobId, out var tile))
		{
			tile = LoadPortrait(entry.MobId);
			portraits.Add(entry.MobId, tile);
		}
		if (tile == null)
		{
			Label(parent, entry.Name[..1], x + width / 2 - 12, y + height / 2 - 15, Muted, 2);
			return;
		}

		double scale = Math.Min((double)width / tile.width, (double)height / tile.height);
		_ = new Bitmap(tile, parent)
		{
			x = x + (width - tile.width * scale) / 2,
			y = y + (height - tile.height * scale) / 2,
			scaleX = scale,
			scaleY = scale,
			smooth = false,
			posChanged = true,
		};
	}

	private static Tile? LoadPortrait(string mobId)
	{
		try
		{
			var ui = dc.Assets.Class.ui;
			var portraitId = $"iconBRCustom{mobId}".AsHaxeString();
			Tile? tile = ui != null && ui.groups.exists(portraitId)
				? ui.getTile(portraitId, Ref<int>.In(0), Ref<double>.Null, Ref<double>.Null, null)
				: null;
			tile ??= dc.Assets.Class.getMob.Invoke(mobId.AsHaxeString());
			if (tile is not { width: > 0, height: > 0 }) return null;
			var portrait = tile.clone();
			portrait.dx = 0;
			portrait.dy = 0;
			return portrait;
		}
		catch (Exception ex)
		{
			Utils.log($"PlayableMOB: portrait unavailable for {mobId}: {ex.Message}");
			return null;
		}
	}

	private void CycleCategory()
	{
		if (categories.Length > 0) ChooseCategory((category + 1) % categories.Length);
	}

	private void ChooseCategory(int next)
	{
		if (CloseRequested || next == category) return;
		category = next;
		selection = 0;
		needsRedraw = true;
	}

	private void Choose(int index)
	{
		if (CloseRequested || index == selection || categories.Length == 0
			|| (uint)index >= CurrentEntries.Length) return;
		selection = index;
		needsRedraw = true;
	}

	private void MoveHorizontal(int direction)
	{
		if (categories.Length == 0) return;
		int count = CurrentEntries.Length;
		Choose((selection + direction + count) % count);
	}

	private void MoveVertical(int direction)
	{
		if (categories.Length == 0) return;
		int row = selection / Columns + direction;
		if (row >= 0 && row * Columns < CurrentEntries.Length)
			Choose(Math.Min(row * Columns + selection % Columns, CurrentEntries.Length - 1));
	}

	private void TurnPage(int direction)
	{
		if (categories.Length == 0) return;
		int page = Math.Clamp(Page + direction, 0, PageCount - 1);
		if (page != Page) Choose(Math.Min(page * PageSize + selection % PageSize, CurrentEntries.Length - 1));
	}

	private void Scroll(Event e)
	{
		if (e.wheelDelta == 0) return;
		e.propagate = false;
		TurnPage(e.wheelDelta > 0 ? 1 : -1);
	}

	private void Confirm()
	{
		if (CloseRequested || categories.Length == 0) return;
		ConfirmedIndex = CurrentEntries[selection].Index;
		CloseRequested = true;
	}

	private void Cancel() => CloseRequested = true;

	private static void Button(Node parent, string text, int x, int y, int width, Action action, int fill = ButtonColor)
	{
		var node = new Node(parent) { x = x, y = y, posChanged = true };
		Box(node, 0, 0, width, 34, fill, Steel);
		Label(node, text, 10, 9);
		Hit(node, width, 34, action);
	}

	private static Interactive Hit(Node parent, int width, int height, Action action)
	{
		var hit = new Interactive(width, height, parent, null) { propagateEvents = false };
		hit.set_cursor(new Cursor.Button());
		hit.onClick = new HlAction<Event>(e => { e.propagate = false; action(); });
		return hit;
	}

	private static void Box(Node parent, int x, int y, int w, int h, int fill, int border)
	{
		Rect(parent, x, y, w, h, border);
		Rect(parent, x + 2, y + 2, w - 4, h - 4, fill);
	}

	private static void Rect(Node parent, int x, int y, int w, int h, int color)
	{
		var shape = new Graphics(parent);
		shape.beginFill(Ref<int>.In(color), Ref<double>.In(1));
		shape.drawRect(x, y, w, h);
		shape.endFill();
	}

	private static void Label(Node parent, string text, int x, int y, int color = TextColor, double scale = 1, int? maxWidth = null)
	{
		var label = new Text(dc.Assets.Class.font12, parent) { x = x, y = y, scaleX = scale, scaleY = scale, posChanged = true };
		label.set_textColor(color);
		if (maxWidth is int w) label.set_maxWidth(w);
		label.set_text(text.AsHaxeString());
	}

	public void Dispose() => root.remove();
}
