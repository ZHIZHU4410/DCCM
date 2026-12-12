using System.Runtime.CompilerServices;
using dc;
using dc.hl.types;
using dc.level;
using dc.tool;

namespace PlayableMOB;

internal static class MapScrolls
{
	private sealed record ScrollCount(int Value);

	// The room generation records persist after loot is picked up.
	private static readonly ConditionalWeakTable<LevelMap, ScrollCount> counts = new();

	internal static int Count(LevelMap? map) =>
		map?.rooms == null ? 0 : counts.GetValue(map, CountGeneratedScrolls).Value;

	private static ScrollCount CountGeneratedScrolls(LevelMap map)
	{
		int count = 0;
		var rooms = map.rooms;
		for (int i = 0; i < rooms.length; i++)
		{
			if (rooms.getDyn(i) is not Room room) continue;
			count += CountRoomLoot(room.loots);
			var mobs = room.mobs;
			if (mobs == null) continue;
			for (int j = 0; j < mobs.length; j++)
				if (mobs.getDyn(j) is Mob mob) count += CountItems(mob.loots);
		}
		return new ScrollCount(count);
	}

	private static int CountRoomLoot(ArrayObj? loots)
	{
		if (loots == null) return 0;
		int count = 0;
		for (int i = 0; i < loots.length; i++)
		{
			count += loots.getDyn(i) switch
			{
				RoomLoot.FreeItem item => CountIfScroll(item.Param2),
				RoomLoot.Chest chest => CountItems(chest.Param0),
				RoomLoot.HiddenBlock block => CountIfScroll(block.Param3),
				RoomLoot.LoreEventExaminableDrop drop => CountIfScroll(drop.Param0),
				RoomLoot.LoreEventGlobalDrop drop => CountIfScroll(drop.Param0),
				_ => 0,
			};
		}
		return count;
	}

	private static int CountItems(ArrayObj? items)
	{
		if (items == null) return 0;
		int count = 0;
		for (int i = 0; i < items.length; i++)
		{
			count += items.getDyn(i) switch
			{
				InventItem item => CountIfScroll(item),
				LootType.InvItem loot => CountIfScroll(loot.Param0),
				_ => 0,
			};
		}
		return count;
	}

	private static int CountIfScroll(InventItem? item) =>
		item?.getItemKind()?.ToString() is "AnyUp" or "AllUp" or "BTUp" or "BSUp" or "TSUp"
			or "TwitchAnyUp" or "TwitchBTUp" or "TwitchBSUp" or "TwitchTSUp" ? 1 : 0;
}
