using System;
using dc.level;
using Mob = dc.en.Mob;

namespace PlayableMOB;

internal static class PlatformTeleport
{
	private const int MinRise = 3;
	private const int MaxRise = 14;
	private const int ForwardRange = 9;
	private const double CellSize = 24.0;

	internal static bool TryMoveVertical(Mob mob, bool down)
	{
		var level = mob._level;
		if (level?.map is not { } map || map.getRoomAt(mob.cx, mob.cy) is not { } room) return false;
		if (!FindLanding(mob, map, room.id, down, out var landing)) return false;
		double fromX = (mob.cx + mob.xr) * CellSize;
		double fromY = (mob.cy + mob.yr) * CellSize;
		if (!TryLand(mob, map, landing.X, landing.Y, ignoreColl: true)) return false;
		try
		{
			bool bottomLayer = false, circleFx = true, opaque = false;
			double center = mob.hei * 0.5;
			level.fx?.entityTeleport(fromX, fromY - center,
				(mob.cx + mob.xr) * CellSize, (mob.cy + mob.yr) * CellSize - center, 9711313,
				ref bottomLayer, ref circleFx, ref opaque);
			Utils.playEventOn("sfx/enm/enm_tp.wav", mob);
		}
		catch (Exception ex) { Utils.log("Platform teleport effects failed: " + ex.Message); }
		return true;
	}

	internal static bool TryBlinkAlongPlatform(Mob mob)
	{
		var map = mob._level?.map;
		if (map == null || map.getRoomAt(mob.cx, mob.cy) is not { } room || mob.get_pf() is not { } platform) return false;
		int headroom = GetHeadroom(mob);
		int startX = mob.cx;
		int direction = mob.dir < 0 ? -1 : 1;
		for (int offset = 8; offset >= 2; offset--)
		{
			int x = startX + offset * direction;
			int y = platform.walkY;
			if (x < platform.left || x >= platform.left + platform.wid || !CanLand(mob, map, room.id, x, y, headroom)) continue;
			if (TryLand(mob, map, x, y, ignoreColl: false)) return true;
		}
		return false;
	}

	private static bool FindLanding(Mob mob, LevelMap map, int roomId, bool down, out (int X, int Y) landing)
	{
		int headroom = GetHeadroom(mob);
		int startX = mob.cx, startY = mob.cy;
		int direction = mob.dir < 0 ? -1 : 1;
		for (int offset = down ? 1 : MinRise; offset <= MaxRise; offset++)
		{
			int y = startY + (down ? offset : -offset);
			if (y < headroom - 1 || y >= map.hei - 1) break;
			for (int forward = 0; forward <= ForwardRange; forward++)
			{
				int x = startX + forward * direction;
				if ((uint)x >= (uint)map.wid) break;
				if (!CanLand(mob, map, roomId, x, y, headroom)) continue;
				landing = (x, y);
				return true;
			}
		}
		landing = default;
		return false;
	}

	private static int GetHeadroom(Mob mob) => Math.Max(1, (int)Math.Ceiling(mob.hei / CellSize));

	private static bool CanLand(Mob mob, LevelMap map, int roomId, int x, int y, int headroom)
	{
		if ((uint)x >= (uint)map.wid || y < headroom - 1 || y >= map.hei - 1) return false;
		if (map.getRoomAt(x, y)?.id != roomId || map.getGroundY(x, y) != y || !mob.isPositionEmpty(x, y)) return false;
		for (int height = 1; height < headroom; height++)
			if (!mob.isPositionEmptyWithoutOneWay(x, y - height)) return false;
		return true;
	}

	private static bool TryLand(Mob mob, LevelMap map, int x, int y, bool ignoreColl)
	{
		int fromCX = mob.cx, fromCY = mob.cy;
		double fromXR = mob.xr, fromYR = mob.yr;
		const double landingXR = 0.5;
		double localX = landingXR, localY = 1.0;
		double landingYR = map.getGroundYr(x, y, ref localX, ref localY);
		if (!mob.safeTpTo(x, y, landingXR, landingYR, ignoreColl) || mob.cx != x || mob.cy != y)
		{
			mob.setPosCase(fromCX, fromCY, fromXR, fromYR);
			return false;
		}
		mob.cancelVelocities();
		return true;
	}
}
