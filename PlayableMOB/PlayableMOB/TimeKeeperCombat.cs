using System;
using HaxeProxy.Runtime;
using dc;
using dc.en.bu;
using dc.en.mob.boss;
using dc.tool.atk;

namespace PlayableMOB;

internal static class TimeKeeperCombat
{
	private const int CriticalTag = 2;

	internal static void Install()
	{
		Hook__AttackUtils.updateHitResult += ApplyCriticalHit;
		Hook__AttackUtils.applyHitResult += DisplayCriticalHit;
		Hook__TimeKeeperShuriken.__constructor__ += AimShuriken;
	}

	private static void ApplyCriticalHit(Hook__AttackUtils.orig_updateHitResult orig, AttackData attack, Entity target)
	{
		orig(attack, target);
		if (attack.source is not HeroTimeKeeper keeper || PlayableMOB.activeMonster != keeper
			|| !PlayableMOB.config.Value.enabled || attack.hitResult?.Index != HitResult.Indexes.Normal
			|| !keeper.IsCriticalAttack(attack)) return;

		double multiplier = PlayableMOB.config.Value.timeKeeperCriticalMultiplier;
		if (!double.IsFinite(multiplier) || multiplier <= 1.0) return;
		attack.critMul = multiplier;
		attack.hitResult = new HitResult.Critical();
	}

	private static void DisplayCriticalHit(Hook__AttackUtils.orig_applyHitResult orig, AttackData attack, Entity target)
	{
		if (attack.source is not HeroTimeKeeper keeper || PlayableMOB.activeMonster != keeper
			|| !PlayableMOB.config.Value.enabled || attack.hitResult?.Index != HitResult.Indexes.Critical
			|| !keeper.IsCriticalAttack(attack) || attack.hasTag(CriticalTag))
		{
			orig(attack, target);
			return;
		}

		// HeroStudio reads the native critical tag when the damage number is drawn.
		// Scope it to this hit because the hook chain can reuse the same AttackData.
		attack.addTag(CriticalTag);
		try { orig(attack, target); }
		finally { attack.removeTag(CriticalTag); }
	}

	private static void AimShuriken(Hook__TimeKeeperShuriken.orig___constructor__ orig,
		TimeKeeperShuriken projectile, TimeKeeper source, AttackData attack, double angle, Ref<double> speed)
	{
		if (source is HeroTimeKeeper keeper && keeper.IsThrowingShuriken
			&& PlayableMOB.activeMonster == keeper && PlayableMOB.config.Value.enabled)
			angle = GetShurikenAngle(keeper);
		orig(projectile, source, attack, angle, speed);
	}

	private static double GetShurikenAngle(HeroTimeKeeper keeper)
	{
		const double cellSize = 24.0;
		const double aimRange = 12 * cellSize;
		int facing = keeper.dir < 0 ? -1 : 1;
		double angle = facing < 0 ? System.Math.PI : 0.0;
		var team = keeper._team;
		if (team?.opponentsIterator == null || keeper._level?.map == null) return angle;

		double x = keeper.get_shootX(), y = keeper.get_shootY();
		double bestDistance = aimRange * aimRange;
		var opponents = team.opponentsIterator.reset(team);
		while (opponents.hasNext())
		{
			var target = opponents.next();
			if (target == null || target.destroyed || target.life <= 0 || target._level != keeper._level
				|| !target.canBeHitBy(keeper)) continue;
			double dx = (target.cx + target.xr) * cellSize - x;
			double dy = (target.cy + target.yr) * cellSize - target.hei * 0.5 - y;
			double forward = dx * facing;
			double distance = dx * dx + dy * dy;
			if (forward <= 0.0 || System.Math.Abs(dy) > forward * 0.8 || distance >= bestDistance) continue;
			bool ignoreOneWay = true;
			if (!keeper.sightCheckCase(target.cx, target.cy, ref ignoreOneWay, null)) continue;
			bestDistance = distance;
			angle = System.Math.Atan2(dy, dx);
		}
		return angle;
	}
}
