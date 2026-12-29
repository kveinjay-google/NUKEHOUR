using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenRA.Network
{
	public enum RoomModPhase { Stable, Preparing, Applying, RollingBack, Failed }

	/// <summary>Server-thread transaction. Owns no transport: room sockets and chat outlive every epoch.</summary>
	public sealed class RoomModTransaction
	{
		readonly HashSet<int> members = new() { -1 }; // -1 is the server's own verified gameplay context.
		readonly HashSet<int> prepared = new();
		readonly Dictionary<int, string> loaded = new();
		readonly HashSet<int> restored = new();
		readonly Dictionary<int, string> memberRuntime = new();
		readonly Dictionary<int, string> rollbackRuntime = new();
		long deadline;
		public int Host { get; private set; }
		public long Epoch { get; private set; }
		public RoomModPhase Phase { get; private set; }
		public string TargetId { get; private set; } = "";
		public string TargetVersion { get; private set; } = "";
		public string TargetDigest { get; private set; } = "";
		public string CommittedId { get; private set; } = "";
		public string CommittedVersion { get; private set; } = "";
		public string CommittedDigest { get; private set; } = "";
		public string CommittedRuntime { get; private set; }
		public string Failure { get; private set; } = "";
		public bool CanStart => Phase == RoomModPhase.Stable && members.All(p => memberRuntime.TryGetValue(p, out var runtime) && runtime == CommittedRuntime);
		public IReadOnlyCollection<int> Members => members.ToArray();
		public RoomModTransaction(int host, string baseRuntime = "")
		{
			if (host < 0) throw new ArgumentOutOfRangeException(nameof(host));
			Host = host; CommittedRuntime = baseRuntime; memberRuntime[-1] = baseRuntime;
		}
		public void Join(int player, string runtime = null)
		{
			if (player < 0) throw new ArgumentOutOfRangeException(nameof(player));
			// Admission during Apply/Rollback must wait on the control channel; it cannot alter the frozen barrier.
			if (Phase == RoomModPhase.Applying || Phase == RoomModPhase.RollingBack)
				throw new InvalidOperationException("Wait for the active Mod change before admitting a new participant.");
			if (members.Add(player))
			{
				memberRuntime[player] = runtime ?? CommittedRuntime;
				if (Phase == RoomModPhase.Preparing) rollbackRuntime[player] = memberRuntime[player];
			}
		}
		public void Leave(int player, long now)
		{
			if (player < 0) throw new ArgumentOutOfRangeException(nameof(player));
			members.Remove(player); memberRuntime.Remove(player); rollbackRuntime.Remove(player); prepared.Remove(player); loaded.Remove(player); restored.Remove(player);
			if (player == Host && Phase != RoomModPhase.Stable) Fail("Host left during Mod change", now);
			Advance(now);
		}
		public void SetHost(int host)
		{
			if (!members.Contains(host) || host < 0) throw new InvalidOperationException("Host must be a room member.");
			Host = host;
		}
		public long Begin(int sender, string id, string version, string digest, long now)
		{
			if (sender != Host || !members.Contains(sender)) throw new InvalidOperationException("Only the room host can select a Mod.");
			if (Phase != RoomModPhase.Stable && Phase != RoomModPhase.Preparing)
				throw new InvalidOperationException("A Mod application or rollback is already in progress.");
			if (string.IsNullOrEmpty(digest))
			{
				if (id != "" || version != "" || digest != "") throw new InvalidDataException("Invalid base selection.");
			}
			else if (!ValidDigest(digest) || string.IsNullOrEmpty(id) || id.Length > 128 || string.IsNullOrEmpty(version) || version.Length > 128)
				throw new InvalidDataException("Invalid package identity.");
			Epoch = checked(Epoch + 1); TargetId = id; TargetVersion = version; TargetDigest = digest;
			prepared.Clear(); loaded.Clear(); restored.Clear(); rollbackRuntime.Clear();
			foreach (var member in memberRuntime) rollbackRuntime[member.Key] = member.Value;
			Failure = ""; deadline = 0;
			Phase = RoomModPhase.Preparing;
			return Epoch;
		}
		public static bool ValidDigest(string value) => value != null && value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
		void Expect(int sender, long epoch, RoomModPhase phase)
		{
			if (epoch != Epoch || Phase != phase || !members.Contains(sender)) throw new InvalidOperationException("Stale or unauthorized Mod acknowledgement.");
		}
		public void Prepared(int sender, long epoch, string digest, long now)
		{
			Expect(sender, epoch, RoomModPhase.Preparing);
			if (digest != TargetDigest) throw new InvalidDataException("Prepared package differs from selected package.");
			prepared.Add(sender); Advance(now);
		}
		public void Loaded(int sender, long epoch, string digest, string runtime, long now)
		{
			Expect(sender, epoch, RoomModPhase.Applying);
			if (digest != TargetDigest || string.IsNullOrEmpty(runtime) || runtime.Length > 1024)
			{ Fail("Gameplay identity does not match", now); return; }
			if (loaded.TryGetValue(sender, out var previous) && previous != runtime)
			{ Fail("Conflicting gameplay acknowledgement", now); return; }
			loaded[sender] = runtime;
			if (loaded.Values.Distinct(StringComparer.Ordinal).Skip(1).Any())
			{ Fail("Clients resolved different gameplay content", now); return; }
			Advance(now);
		}
		public void Fail(string reason, long now)
		{
			if (Phase == RoomModPhase.Stable || Phase == RoomModPhase.Failed) return;
			Failure = reason?.Length > 512 ? reason.Substring(0, 512) : reason ?? "Mod change failed";
			if (Phase == RoomModPhase.Preparing)
			{
				Phase = RoomModPhase.Stable; TargetId = CommittedId; TargetVersion = CommittedVersion; TargetDigest = CommittedDigest;
				return;
			}
			if (Phase != RoomModPhase.RollingBack) { restored.Clear(); deadline = now + 120000; Phase = RoomModPhase.RollingBack; }
		}
		public void RolledBack(int sender, long epoch, string runtime)
		{
			Expect(sender, epoch, RoomModPhase.RollingBack);
			if (!rollbackRuntime.TryGetValue(sender, out var expected) || runtime != expected) { Failure = "Previous gameplay context could not be restored"; Phase = RoomModPhase.Failed; return; }
			restored.Add(sender); Advance(0);
		}
		void Advance(long now)
		{
			if (Phase == RoomModPhase.Preparing && members.All(prepared.Contains))
			{ Phase = RoomModPhase.Applying; deadline = now + 120000; }
			else if (Phase == RoomModPhase.Applying && members.All(loaded.ContainsKey))
			{
				CommittedId = TargetId; CommittedVersion = TargetVersion; CommittedDigest = TargetDigest;
				CommittedRuntime = loaded[-1]; foreach (var member in loaded) memberRuntime[member.Key] = member.Value; Phase = RoomModPhase.Stable;
			}
			else if (Phase == RoomModPhase.RollingBack && members.All(restored.Contains))
			{
				TargetId = CommittedId; TargetVersion = CommittedVersion; TargetDigest = CommittedDigest; Phase = RoomModPhase.Stable;
			}
		}
		public void Tick(long now)
		{
			if (Phase == RoomModPhase.Applying && now >= deadline) Fail("Timed out applying Mod", now);
			else if (Phase == RoomModPhase.RollingBack && now >= deadline)
			{ Phase = RoomModPhase.Failed; Failure = "Timed out restoring previous Mod"; }
		}
	}
}
