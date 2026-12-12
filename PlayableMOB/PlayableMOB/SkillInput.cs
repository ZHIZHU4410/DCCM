using System;
using System.Diagnostics;
using dc.en;

namespace PlayableMOB;

internal static class SkillInput
{
	private static readonly string[] ConfiguredKeys = { "skill1", "skill2", "skill3", "skill4", "skill5" };
	private static readonly int[] ExtraKeys = { 72, 88, 67 }; // H, X, C
	private static readonly int JumpIndex = ConfiguredKeys.Length + ExtraKeys.Length;
	private static readonly int TeleportIndex = JumpIndex + 1;
	private static readonly bool[] VirtualHeld = new bool[TeleportIndex + 1];
	private static readonly long[] PressedAt = new long[VirtualHeld.Length];
	private static readonly TimeSpan BufferWindow = TimeSpan.FromMilliseconds(300);
	private static readonly TimeSpan JumpBufferWindow = TimeSpan.FromMilliseconds(130);
	private static Mob? pendingOwner;
	private static bool takenThisFrame;
	private static bool teleportDown;

	internal static void RecordPress(Mob owner, int key)
	{
		if (owner != pendingOwner) Clear();
		pendingOwner = owner;
		var bindings = PlayableMOB.config.Value.enforcer.bindings;
		if (bindings.TryGetValue("jump", out var jump) && Matches(jump, key))
			PressedAt[JumpIndex] = Stopwatch.GetTimestamp();
		if (Matches(PlayableMOB.config.Value.platformTeleport, key))
		{
			PressedAt[TeleportIndex] = Stopwatch.GetTimestamp();
			teleportDown = bindings.TryGetValue("down", out var down) && Utils.held(down);
		}
		for (int i = 0; i < ConfiguredKeys.Length; i++)
		{
			if (bindings.TryGetValue(ConfiguredKeys[i], out var bind) && Matches(bind, key))
			{
				PressedAt[i] = Stopwatch.GetTimestamp();
				return;
			}
		}
		int extraSlot = Array.IndexOf(ExtraKeys, key);
		if (extraSlot >= 0) PressedAt[ConfiguredKeys.Length + extraSlot] = Stopwatch.GetTimestamp();
	}

	internal static void Capture(Mob? owner)
	{
		if (owner != pendingOwner) Clear();
		pendingOwner = owner;
		takenThisFrame = false;
		var bindings = PlayableMOB.config.Value.enforcer.bindings;
		for (int i = 0; i < VirtualHeld.Length; i++)
		{
			bool held;
			if (i == TeleportIndex)
				held = IsVirtualDown(PlayableMOB.config.Value.platformTeleport);
			else if (i < ConfiguredKeys.Length || i == JumpIndex)
			{
				bindings.TryGetValue(i == JumpIndex ? "jump" : ConfiguredKeys[i], out var bind);
				held = IsVirtualDown(bind);
			}
			else held = IsVirtualDown(ExtraKeys[i - ConfiguredKeys.Length]);

			if (owner != null && held && !VirtualHeld[i])
			{
				PressedAt[i] = Stopwatch.GetTimestamp();
				if (i == TeleportIndex) teleportDown = bindings.TryGetValue("down", out var down) && Utils.held(down);
			}
			VirtualHeld[i] = held;
		}
	}

	internal static bool Take(Mob owner, int slot)
	{
		if (takenThisFrame || pendingOwner != owner) return false;
		int index = slot - 1;
		long timestamp = PressedAt[index];
		if (timestamp == 0) return false;
		if (Stopwatch.GetElapsedTime(timestamp) > BufferWindow)
		{
			PressedAt[index] = 0;
			return false;
		}
		if (owner.destroyed || owner.life <= 0 || owner.isUnconscious() || owner.hasSkillCharging()) return false;

		PressedAt[index] = 0;
		takenThisFrame = true;
		return true;
	}

	internal static bool TakeJump(Mob owner) => TakeMovement(owner, JumpIndex);

	internal static bool TakePlatformTeleport(Mob owner, out bool down)
	{
		down = teleportDown;
		return TakeMovement(owner, TeleportIndex);
	}

	private static bool TakeMovement(Mob owner, int index)
	{
		if (pendingOwner != owner || PressedAt[index] == 0) return false;
		long timestamp = PressedAt[index];
		PressedAt[index] = 0;
		return Stopwatch.GetElapsedTime(timestamp) <= JumpBufferWindow;
	}

	internal static void Clear()
	{
		pendingOwner = null;
		Array.Clear(PressedAt);
	}

	private static bool IsVirtualDown(int? key) => key is int code && (uint)code < Utils.VKB.Length && Utils.VKB[code];
	private static bool IsVirtualDown(KeyBind? bind) => IsVirtualDown(bind?.primary) || IsVirtualDown(bind?.secondary) || IsVirtualDown(bind?.third);
	private static bool Matches(KeyBind? bind, int key) => bind?.primary == key || bind?.secondary == key || bind?.third == key;
}
