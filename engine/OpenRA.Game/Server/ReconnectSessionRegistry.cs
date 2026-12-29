using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenRA.Server
{
	public sealed class ReconnectTicket
	{
		public int PlayerId { get; }
		public string Token { get; }

		public ReconnectTicket(int playerId, string token)
		{
			PlayerId = playerId;
			Token = token;
		}
	}

	// Capability storage only. Callers verify signatures and authoritative sync evidence separately.
	public sealed class ReconnectSessionRegistry
	{
		sealed class Lease
		{
			public int Player, Connection;
			public string Identity, Epoch, Core, Map, Token, PendingToken;
			public long Deadline, CatchupDeadline;
			public bool Disconnected, CatchingUp, Confirmed;
		}

		readonly object gate = new();
		readonly Dictionary<int, Lease> leases = new();
		readonly Func<long> clock;
		readonly int graceMilliseconds, capacity;

		public ReconnectSessionRegistry(Func<long> monotonicMilliseconds, int graceMilliseconds = 30000, int capacity = 64)
		{
			if (graceMilliseconds < 1000 || graceMilliseconds > 600000)
				throw new ArgumentOutOfRangeException(nameof(graceMilliseconds));
			if (capacity < 1 || capacity > 64)
				throw new ArgumentOutOfRangeException(nameof(capacity));
			clock = monotonicMilliseconds ?? throw new ArgumentNullException(nameof(monotonicMilliseconds));
			this.graceMilliseconds = graceMilliseconds;
			this.capacity = capacity;
		}

		static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
		static bool Equal(string a, string b) => a != null && b != null && a.Length == 64 && b.Length == 64 &&
			CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

		static void RequireScope(params string[] values)
		{
			if (values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 256))
				throw new ArgumentException("Invalid reconnect scope");
		}

		public ReconnectTicket Register(int playerId, string identity, string epoch, string core, string map)
		{
			RequireScope(identity, epoch, core, map);
			if (playerId < 0)
				throw new ArgumentOutOfRangeException(nameof(playerId));
			lock (gate)
			{
				if (leases.ContainsKey(playerId))
					throw new InvalidOperationException("Slot already leased");
				if (leases.Count >= capacity)
					throw new InvalidOperationException("Reconnect capacity exceeded");
				var lease = new Lease
				{
					Player = playerId, Connection = playerId, Identity = identity,
					Epoch = epoch, Core = core, Map = map, Token = Token(),
				};
				leases.Add(playerId, lease);
				return new ReconnectTicket(playerId, lease.Token);
			}
		}

		public void Disconnect(int playerId)
		{
			lock (gate)
			{
				if (!leases.TryGetValue(playerId, out var lease))
					return;
				if (!lease.Disconnected && !lease.CatchingUp)
					{
					lease.Deadline = checked(clock() + graceMilliseconds);
					lease.CatchupDeadline = 0;
				}
				lease.Disconnected = true;
				lease.CatchingUp = false;
				lease.Confirmed = false;
				// During an incomplete activation, either delivered capability may retry.
				// Exclusive claiming prevents either alias from admitting a second transport.
			}
		}

		// The server serializes admission and transport retirement on its event loop.
		// Authenticate before touching the old socket: IP addresses are not identities.
		public bool TryAuthorizeTransportReplacement(string token, string identity, string epoch, string core, string map,
			out int playerId)
		{
			playerId = -1;
			if (token == null || token.Length != 64) return false;
			lock (gate)
			{
				var lease = leases.Values.FirstOrDefault(l => Equal(token, l.Token) || Equal(token, l.PendingToken));
				if (lease == null || lease.Identity != identity || lease.Epoch != epoch || lease.Core != core || lease.Map != map ||
					(lease.Disconnected || lease.CatchingUp) && clock() >= (lease.CatchupDeadline == 0 ? lease.Deadline : lease.CatchupDeadline))
					return false;
				playerId = lease.Player;
				return true;
			}
		}

		public bool TryClaim(string token, string identity, string epoch, string core, string map,
			int connectionId, out ReconnectTicket ticket)
		{
			ticket = null;
			if (token == null || token.Length != 64 || connectionId < 0)
				return false;
			lock (gate)
			{
				var lease = leases.Values.FirstOrDefault(l => Equal(token, l.Token) || Equal(token, l.PendingToken));
				if (lease == null || !lease.Disconnected || lease.CatchingUp || clock() >= (lease.CatchupDeadline == 0 ? lease.Deadline : lease.CatchupDeadline) ||
					lease.Identity != identity || lease.Epoch != epoch || lease.Core != core || lease.Map != map)
					return false;
				if (lease.CatchupDeadline == 0) lease.CatchupDeadline = checked(clock() + 120000);
				lease.Token = token;
				lease.PendingToken = null;
				lease.CatchingUp = true;
				lease.Confirmed = false;
				lease.Disconnected = false;
				lease.Connection = connectionId;
				ticket = new ReconnectTicket(lease.Player, lease.Token);
				return true;
			}
		}

		public bool Confirm(int playerId, int connectionId, int frame, int hash,
			int authoritativeFrame, int authoritativeHash, out ReconnectTicket ticket) =>
			Confirm(playerId, connectionId, frame, hash, authoritativeFrame, authoritativeHash, false, out ticket);

		public bool StageConfirm(int playerId, int connectionId, int frame, int hash,
			int authoritativeFrame, int authoritativeHash, out ReconnectTicket ticket) =>
			Confirm(playerId, connectionId, frame, hash, authoritativeFrame, authoritativeHash, true, out ticket);

		bool Confirm(int playerId, int connectionId, int frame, int hash,
			int authoritativeFrame, int authoritativeHash, bool staged, out ReconnectTicket ticket)
		{
			ticket = null;
			lock (gate)
			{
				if (!leases.TryGetValue(playerId, out var lease) || !lease.CatchingUp || lease.Confirmed ||
					lease.Connection != connectionId || clock() >= lease.CatchupDeadline || frame < 1 ||
					frame != authoritativeFrame || hash != authoritativeHash)
					return false;
				lease.PendingToken = Token();
				lease.Confirmed = true;
				ticket = new ReconnectTicket(playerId, lease.PendingToken);
				if (!staged)
					Commit(lease);
				return true;
			}
		}

		public bool CommitActivation(int playerId, int connectionId)
		{
			lock (gate)
			{
				if (!leases.TryGetValue(playerId, out var lease) || !lease.CatchingUp || !lease.Confirmed ||
					lease.Connection != connectionId || clock() >= lease.CatchupDeadline)
					return false;
				Commit(lease);
				return true;
			}
		}

		static void Commit(Lease lease)
		{
			lease.Token = lease.PendingToken;
			lease.PendingToken = null;
			lease.CatchingUp = false;
			lease.Confirmed = false;
		}

		public bool CanIssueOrders(int playerId, int connectionId)
		{
			lock (gate)
				return leases.TryGetValue(playerId, out var lease) && !lease.Disconnected &&
					!lease.CatchingUp && lease.Connection == connectionId;
		}

		public void Remove(int playerId)
		{
			lock (gate)
				leases.Remove(playerId);
		}
	}
}
