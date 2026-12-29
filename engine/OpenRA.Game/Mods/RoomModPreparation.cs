using System;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRA.FileSystem;

namespace OpenRA.Mods
{
	public sealed class MissingRoomModPackageException : FileNotFoundException
	{
		public MissingRoomModPackageException() : base("缺少房间使用的 Mod，请下载后继续。") { }
	}

	public sealed class RoomModPreparation
	{
		public Manifest Manifest { get; }
		public string MapUid { get; }
		public string Runtime { get; }
		public ModPackage Package { get; }
		RoomModPreparation(Manifest manifest, string map, string runtime, ModPackage package)
		{ Manifest = manifest; MapUid = map; Runtime = runtime; Package = package; }
		public static RoomModPreparation Prepare(ModData host, string id, string version, string digest, string baseMap, CancellationToken cancellation, bool skirmish = false)
		{
			if (digest == "") return new RoomModPreparation(host.Manifest, baseMap, host.RuntimeContract.Digest, null);
			if (host.Manifest.IsClassicYuri)
				throw new InvalidDataException("请从启动器选择核爆时刻MOD，再使用房间 Mod。");
			var package = ModPackageLibrary.Open(Platform.SupportDir).ReadCatalog(cancellation)
				.SingleOrDefault(p => p.Id == id && p.Version == version && p.PackageDigest == digest)
				?? throw new MissingRoomModPackageException();
			if (!package.Modes.Contains(skirmish ? "skirmish" : "multiplayer")) throw new InvalidDataException(skirmish ? "此 Mod 不支持遭遇战。" : "此 Mod 不支持联机。");
			var provider = host.ObjectCreator.CreateObject<IModProfileProvider>("Ra2ModProfileProvider");
			var profile = provider.Resolve(host, package, Platform.SupportDir, cancellation);
			using var map = new Folder(Path.Combine(profile.CacheDirectory, package.DefaultMapDirectory));
			return new RoomModPreparation(profile.Manifest, Map.ComputeUID(map), profile.RuntimeFingerprint, package);
		}
	}
}
