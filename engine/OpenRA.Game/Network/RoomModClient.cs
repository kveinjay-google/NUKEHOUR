using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.Mods;

namespace OpenRA.Network
{
	public sealed class RoomModClient : IDisposable
	{
		readonly OrderManager manager;
		ModData baseRuntime;
		ModData candidate;
		ModData previous;
		string baseMap;
		string previousRuntime;
		string currentRuntime;
		RoomModWire selection;
		RoomModDownload download;
		Task<(RoomModPreparation Profile, ModData Data)> preparing;
		CancellationTokenSource cancellation;
		long preparingEpoch;
		RoomModPreparation profile;
		Task<RoomModWire> exporting;
		long exportingEpoch;
		RoomModWire pendingUpload;
		Task<ModPackage> installing;
		long installingEpoch;
		string uploadPath;
		bool wantsDownload;
		bool prepared;
		bool disposed;
		RoomModWire pending;
		long nextSend;
		long nextHello;
		public bool Supported { get; private set; }
		public bool Busy { get; private set; }
		public bool CanSelect { get; private set; } = true;
		public bool Missing { get; private set; }
		public string Status { get; private set; } = "";
		public bool StatusIsDownloadProgress { get; private set; }
		public int? DownloadPercent => download == null ? null : (int)(download.Offset * 100 / download.Length);
		public string SelectedId { get; private set; } = "";
		public string SelectedName { get; private set; } = "基础游戏";
		public string SelectedDigest { get; private set; } = "";
		string previousName = "基础游戏";
		public event Action Changed = () => { };
		public RoomModClient(OrderManager manager) { this.manager = manager; }
		void Notify(string status, bool downloadProgress = false) { Status = status; StatusIsDownloadProgress = downloadProgress; Changed(); }
		void Send(RoomModWire message) => manager.IssueOrder(Order.FromTargetString("RoomMod", message.Serialize(), true));
		void Queue(RoomModWire message) { pending = message; nextSend = Environment.TickCount64 + 30; }
		public void Select(ModPackage package)
		{
			if (!Supported || !CanSelect || manager.LocalClient?.IsAdmin != true || manager.LocalClient.IsReady || manager.GameStarted) return;
			Send(new RoomModWire { Kind = "select", Id = package?.Id ?? "", Version = package?.Version ?? "", Digest = package?.PackageDigest ?? "" });
		}
		public void Download()
		{
			if (!Busy || !Missing || selection == null || download != null || wantsDownload || installing != null) return;
			wantsDownload = true; Queue(new RoomModWire { Kind = "get", Epoch = selection.Epoch }); Notify(FluentProvider.GetMessage("room-mod-waiting-download"));
		}
		void Prepare()
		{
			if (preparing != null || selection == null || prepared) return;
			var message = selection;
			cancellation?.Dispose(); cancellation = new CancellationTokenSource(); var token = cancellation.Token; preparingEpoch = message.Epoch;
			var mods = Game.Mods; var skirmish = manager.LobbyInfo.GlobalSettings.Skirmish;
			preparing = ModIoQueue.Run(() =>
			{
				var preparedProfile = RoomModPreparation.Prepare(baseRuntime, message.Id, message.Version, message.Digest, message.Map, token, skirmish);
				var data = Game.PrepareRoomRuntimeCandidate(preparedProfile.Manifest, mods, preparedProfile.MapUid, false, token);
				data.RoomDefaultFaction = preparedProfile.Package?.DefaultFaction;
				return (preparedProfile, data);
			}, token);
			Notify(FluentProvider.GetMessage("room-mod-verifying"));
		}
		public void Tick()
		{
			if (disposed || manager.GameStarted || manager.LocalClient == null || Game.ModData?.Manifest.Id != "ra2") return;
			var now = Environment.TickCount64;
			if (baseRuntime == null) { baseRuntime = Game.ModData; baseMap = manager.LobbyInfo.GlobalSettings.Map; currentRuntime = baseRuntime.RuntimeContract.Digest; }
			if (!Supported && now >= nextHello) { Send(new RoomModWire { Kind = "hello", Runtime = currentRuntime }); nextHello = now + 1000; }
			if (pending != null && now >= nextSend) { var send = pending; pending = null; Send(send); }
			if (preparing?.IsCompleted == true)
			{
				var finished = preparing; preparing = null;
				if (selection == null || preparingEpoch != selection.Epoch || !Busy) { DisposePreparation(finished); if (Busy) Prepare(); }
				else
				{
					try
					{
						var result = finished.GetAwaiter().GetResult();
						candidate = result.Data; candidate.AdoptRoomRuntime(); profile = result.Profile;
						SelectedName = profile.Package == null ? "基础游戏" : ModPackageDisplayName.Resolve(profile.Package.Name, FluentProvider.CurrentLanguage);
						prepared = true; Send(new RoomModWire { Kind = "prepared", Epoch = selection.Epoch, Digest = selection.Digest }); Notify(FluentProvider.GetMessage("room-mod-ready"));
					}
					catch (MissingRoomModPackageException) { Missing = true; Notify(FluentProvider.GetMessage("room-mod-missing")); }
					catch (Exception error) { Fail(error); }
				}
			}
			if (installing?.IsCompleted == true)
			{
				var finished = installing; installing = null;
				try { _ = finished.GetAwaiter().GetResult(); if (Busy && selection?.Epoch == installingEpoch) { Missing = false; wantsDownload = false; Prepare(); } }
				catch (Exception error) { if (Busy && selection?.Epoch == installingEpoch) Fail(error); }
			}

			if (exporting?.IsCompleted == true)
			{
				var finished = exporting; exporting = null;
				try { var offer = finished.GetAwaiter().GetResult(); if (Busy && selection?.Epoch == offer.Epoch) Send(offer); }
				catch (Exception error) { if (Busy && selection?.Epoch == exportingEpoch) Fail(error); }
				if (pendingUpload != null) { var request = pendingUpload; pendingUpload = null; if (Busy && selection?.Epoch == request.Epoch) Receive(request.Serialize()); }
			}
		}
		void Fail(Exception error)
		{
			var reason = error.GetBaseException().Message; if (reason.Length > 512) reason = reason.Substring(0, 512);
			Notify(reason); if (selection != null) Send(new RoomModWire { Kind = "fail", Epoch = selection.Epoch, Reason = reason });
		}
		public void Receive(string text)
		{
			if (disposed || manager.GameStarted) return;
			try
			{
				var message = RoomModWire.Parse(text);
				if (message.Kind == "hello") { Supported = true; Changed(); return; }
				if (message.Kind == "wait") { Notify(FluentProvider.GetMessage("room-mod-waiting-switch")); return; }
				if (message.Kind == "prepare")
				{
					if (selection != null && message.Epoch <= selection.Epoch) return;
					cancellation?.Cancel(); download?.Dispose(); download = null; pending = null; wantsDownload = false;
					if (candidate != null && !ReferenceEquals(candidate, Game.ModData)) Game.ReleaseRoomRuntime(candidate);
					candidate = null; previous = null; profile = null; prepared = false; Missing = false; selection = message; Busy = true; CanSelect = true; SelectedId = message.Id; SelectedDigest = message.Digest; Prepare(); return;
				}
				if (message.Kind == "error") { Notify(message.Reason); return; }
				if (selection == null || message.Epoch != selection.Epoch) return;
				switch (message.Kind)
				{
					case "upload-needed":
						if (manager.LocalClient?.IsAdmin != true) return;
						if (exporting != null) { pendingUpload = message; return; }
						exportingEpoch = message.Epoch;
						var target = selection; var library = ModPackageLibrary.Open(Platform.SupportDir);
						uploadPath = Path.Combine(Platform.SupportDir, "ModLibrary", "outgoing", target.Digest + ".nhmod");
						var outputPath = uploadPath;
						exporting = ModIoQueue.Run(() =>
						{
							var package = library.ReadCatalog().Single(p => p.Id == target.Id && p.Version == target.Version && p.PackageDigest == target.Digest);
							if (package.Redistribution != "room") throw new InvalidDataException("作者未允许房间分发，请先在服务器导入此 Mod。");
							using var cache = new ModTransferCache(Path.GetDirectoryName(outputPath), RoomModDownload.MaximumArchive);
							library.Export(package, outputPath); using var stream = File.OpenRead(outputPath); using var sha = SHA256.Create();
							return new RoomModWire { Kind = "offer", Epoch = target.Epoch, Digest = target.Digest, Length = stream.Length, ArchiveHash = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant() };
						}); Notify(FluentProvider.GetMessage("room-mod-sharing")); break;
					case "upload-ack":
						if (uploadPath == null || manager.LocalClient?.IsAdmin != true) return;
						Queue(new RoomModWire { Kind = "put", Epoch = selection.Epoch, Offset = message.Offset, Data = RoomModWire.ReadChunk(uploadPath, message.Offset) }); break;
					case "download-available":
					case "download-wait":
						if (wantsDownload) { Queue(new RoomModWire { Kind = "get", Epoch = selection.Epoch, Offset = download?.Offset ?? 0 }); nextSend = Environment.TickCount64 + 1000; } break;
					case "data":
						if (!wantsDownload || !Busy || installing != null || message.Digest != selection.Digest) return;
						download ??= new RoomModDownload(Path.Combine(Platform.SupportDir, "ModLibrary", "downloads"), message.ArchiveHash, message.Length);
						if (message.ArchiveHash != download.ArchiveHash || message.Length != download.Length) throw new InvalidDataException("Mod 下载身份发生变化。");
						if (download.Offset == download.Length) { FinishDownload(); return; }
						if (message.Offset != download.Offset) { Queue(new RoomModWire { Kind = "get", Epoch = selection.Epoch, Offset = download.Offset }); return; }
						download.Append(message.Offset, message.Chunk()); Notify(FluentProvider.GetMessage("lobby-poster-mod-downloading") + $" {DownloadPercent}%", true);
						if (download.Offset == message.Length)
						{
							FinishDownload();
						}
						else Queue(new RoomModWire { Kind = "get", Epoch = selection.Epoch, Offset = download.Offset }); break;
					case "apply":
						CanSelect = false;
						if (!prepared || candidate == null || profile?.MapUid != message.Map) throw new InvalidOperationException("Mod 尚未准备完成。");
						previousRuntime = currentRuntime; previous = Game.ApplyRoomRuntime(candidate); currentRuntime = profile.Runtime;
						Send(new RoomModWire { Kind = "loaded", Epoch = selection.Epoch, Digest = selection.Digest, Runtime = currentRuntime }); Notify(FluentProvider.GetMessage("room-mod-syncing")); break;
					case "rollback":
						CanSelect = false;
						if (previous != null) { Game.RollbackRoomRuntime(previous); currentRuntime = previousRuntime; }
						Send(new RoomModWire { Kind = "restored", Epoch = selection.Epoch, Runtime = currentRuntime }); break;
					case "commit":
					case "cancel":
						manager.ResetMapReadinessPublication();
						SelectedId = message.Id; SelectedDigest = message.Digest; if (message.Kind == "cancel") SelectedName = previousName; else previousName = SelectedName; Busy = false; CanSelect = true; Missing = false; wantsDownload = false; pending = null; download?.Dispose(); download = null;
						if (previous != null && !ReferenceEquals(previous, baseRuntime)) Game.ReleaseRoomRuntime(previous);
						if (candidate != null && !ReferenceEquals(candidate, Game.ModData)) Game.ReleaseRoomRuntime(candidate);
						candidate = null; previous = null; Notify(message.Reason); break;
				}
			}
			catch (Exception error) { Fail(error); }
		}
		void FinishDownload()
		{
			var receiver = download; download = null; var identity = selection; installingEpoch = identity.Epoch;
			installing = ModIoQueue.Run(() =>
			{
				using (receiver) return ModPackageLibrary.Open(Platform.SupportDir).InstallExpected(receiver.Finish(), identity.Id, identity.Version, identity.Digest, true);
			}); Notify(FluentProvider.GetMessage("room-mod-installing"));
		}

		static void DisposePreparation(Task<(RoomModPreparation Profile, ModData Data)> task)
		{
			if (task.Status == TaskStatus.RanToCompletion)
			{
				var data = task.Result.Data; data.ModFiles.UnmountAll(); data.Dispose();
			}
			else _ = task.Exception;
		}

		public void Dispose()
		{
			disposed = true; cancellation?.Cancel(); download?.Dispose(); pending = null;
			if (candidate != null && !ReferenceEquals(candidate, Game.ModData)) Game.ReleaseRoomRuntime(candidate);
			if (previous != null && !ReferenceEquals(previous, baseRuntime) && !ReferenceEquals(previous, Game.ModData)) Game.ReleaseRoomRuntime(previous);
			if (preparing != null) _ = preparing.ContinueWith(DisposePreparation);
			if (installing != null) _ = installing.ContinueWith(t => { _ = t.Exception; });
			if (exporting != null) _ = exporting.ContinueWith(t => { _ = t.Exception; });
		}
	}
}
