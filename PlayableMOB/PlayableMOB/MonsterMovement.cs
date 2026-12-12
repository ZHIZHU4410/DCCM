using System.Collections.Generic;
using dc.en;

namespace PlayableMOB;

public static class MonsterMovement
{
	public struct JumpState
	{
		internal int HoldFrames;
		internal int GroundGraceFrames;
		internal bool AirJumpUsed;
	}

	internal static void Apply(Mob mob, Dictionary<string, KeyBind> keys, ref JumpState jump)
	{
		bool canMove = !mob.moveBlocked();
		if (canMove)
		{
			if (Utils.held(keys["right"]))
			{
				mob.dir = 1;
				mob.dx = 0.15 * mob.getMoveSpeedMul();
			}
			else if (Utils.held(keys["left"]))
			{
				mob.dir = -1;
				mob.dx = -0.15 * mob.getMoveSpeedMul();
			}
		}

		ApplyJump(mob, keys, ref jump, canMove);
	}

	internal static bool IsOnGround(Mob mob)
	{
		if (mob.dy < -0.02 || mob._level?.map == null || mob.ignoreGround != null) return false;
		double distance = mob.distToGroundCase();
		return distance >= -0.10 && distance <= 0.12;
	}

	internal static void ApplyJump(Mob mob, Dictionary<string, KeyBind> keys, ref JumpState jump, bool canMove)
	{
		if (mob.destroyed || mob.life <= 0 || mob._level == null) return;
		bool onGround = IsOnGround(mob);
		if (onGround)
		{
			jump.GroundGraceFrames = 6;
			jump.AirJumpUsed = false;
			if (Utils.held(keys["down"])) mob.dx = 0;
		}
		else if (jump.GroundGraceFrames > 0) jump.GroundGraceFrames--;

		if (!canMove || mob.isUnconscious())
		{
			jump.HoldFrames = 0;
			return;
		}
		if (SkillInput.TakePlatformTeleport(mob, out bool down) && !mob.hasSkillCharging()
			&& PlatformTeleport.TryMoveVertical(mob, down))
		{
			jump = default;
			SkillInput.TakeJump(mob);
			return;
		}

		bool groundedJump = onGround || jump.GroundGraceFrames > 0;
		if ((groundedJump || !jump.AirJumpUsed) && SkillInput.TakeJump(mob))
		{
			mob.dy = groundedJump ? -0.78 : -0.72;
			jump.GroundGraceFrames = 0;
			jump.AirJumpUsed = !groundedJump;
			jump.HoldFrames = 10;
		}

		if (!Utils.held(keys["jump"]) || mob.dy >= 0) jump.HoldFrames = 0;
		if (jump.HoldFrames > 0)
		{
			mob.dy -= 0.055;
			jump.HoldFrames--;
		}
	}
}
