#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Primitives;

namespace OpenRA
{
	public enum MouseScrollType { Disabled, Standard, Inverted, Joystick }
	public enum StatusBarsType { Standard, DamageShow, AlwaysShow }
	public enum TargetLinesType { Disabled, Manual, Automatic }
	public enum IosProductionPaletteMode { Automatic, LargeSingleColumn, DoubleColumn, CompactThreeColumns }

	[Flags]
	public enum MPGameFilters
	{
		None = 0,
		Waiting = 1,
		Empty = 2,
		Protected = 4,
		Started = 8,
		Incompatible = 16
	}

	[Flags]
	public enum TextNotificationPoolFilters
	{
		None = 0,
		Feedback = 1,
		Transients = 2
	}

	public enum WorldViewport { Native, Close, Medium, Far, Extended }

	public class ServerSettings
	{
		public bool EnableReconnection = false;
		public int ReconnectionGraceSeconds = 30;
		public bool ReconnectionAITakeover = true;
		[Desc("Sets the server name.")]
		public string Name = "";

		[Desc("Sets the internal port.")]
		public int ListenPort = 1234;

		[Desc("Sets the numeric IPv4 or IPv6 listen address for dedicated servers.")]
		public string ListenAddress = "0.0.0.0";

		[Desc("Maximum number of validated human clients admitted to a dedicated server.")]
		public int MaxPlayers = 8;

		[Desc("Exit an empty dedicated lobby after this many seconds. Zero disables the timeout.")]
		public int IdleTimeoutSeconds = 900;

		[Desc("Machine-readable dedicated-server status file, relative to the support directory.")]
		public string StatusFile = "status/server-status.json";

		[Desc("HTTPS NUKE HOUR Lobby base URL. Empty disables Online registration.")]
		public string OnlineLobbyUrl = "";
		public string RoomDescription = "";

		[Desc("Stable deployment identity used to update one Online room.")]
		public string OnlineLobbyServerId = "";

		[Desc("Public numeric IPv4 or IPv6 endpoint advertised through the Lobby.")]
		public string OnlineLobbyPublicEndpoint = "";

		[Desc("Public game port advertised through the Lobby. Zero uses ListenPort.")]
		public int OnlineLobbyPublicPort = 0;

		[Desc("Coarse deployment region such as asia-east or us-west.")]
		public string OnlineLobbyRegion = "";

		[Desc("Seconds between NUKE HOUR Lobby heartbeats.")]
		public int OnlineLobbyHeartbeatSeconds = 15;

		[Desc("Build identities allowed to open this official waiting room to guests. Empty retains legacy admission.")]
		public string[] OnlineLobbyDeluxeBuilds = Array.Empty<string>();

		[Desc("Run this dedicated server as an official ranked assignment worker.")]
		public bool RankedServerEnabled = false;

		[Desc("HTTPS NUKE HOUR ranked coordinator base URL.")]
		public string RankedLobbyUrl = "";

		[Desc("Stable deployment identity used by the ranked coordinator.")]
		public string RankedServerId = "";

		[Desc("Public numeric IPv4 or IPv6 endpoint assigned to ranked clients.")]
		public string RankedPublicEndpoint = "";

		[Desc("Public ranked game port. Zero uses ListenPort.")]
		public int RankedPublicPort = 0;

		[Desc("Ranked deployment region such as asia-east or us-west.")]
		public string RankedRegion = "";

		[Desc("Seconds between idle assignment polls.")]
		public int RankedPollSeconds = 2;

		[Desc("Encrypted pending ranked settlement file, relative to the support directory.")]
		public string RankedResultSpoolFile = "ranked/pending-result.bin";

		[Desc("Reports the game to the master server list.")]
		public bool AdvertiseOnline = true;

		[Desc("Locks the game with a password.")]
		public string Password = "";

		[Desc("Allow users to search UPnP/NAT-PMP enabled devices for automatic port forwarding.")]
		public bool DiscoverNatDevices = false;

		[Desc("Time in seconds for UPnP/NAT-PMP mappings to last.")]
		public int NatPortMappingLifetime = 36000;

		[Desc("Starts the game with a default map. Input as hash that can be obtained by the utility.")]
		public string Map = null;

		[Desc("Takes a comma separated list of IP addresses that are not allowed to join.")]
		public string[] Ban = Array.Empty<string>();

		[Desc("For dedicated servers only, allow anonymous clients to join.")]
		public bool RequireAuthentication = false;

		[Desc("For dedicated servers only, if non-empty, only allow authenticated players with these profile IDs to join.")]
		public int[] ProfileIDWhitelist = Array.Empty<int>();

		[Desc("For dedicated servers only, if non-empty, always reject players with these user IDs from joining.")]
		public int[] ProfileIDBlacklist = Array.Empty<int>();

		[Desc("For dedicated servers only, if non-empty, only allow locally verified client-key fingerprints.")]
		public string[] ClientKeyWhitelist = Array.Empty<string>();

		[Desc("For dedicated servers only, locally verified client-key fingerprints that are always rejected.")]
		public string[] ClientKeyBlacklist = Array.Empty<string>();

		[Desc("For dedicated servers only, require a locally verified client-key proof.")]
		public bool RequireVerifiedClientKey = false;

		[Desc("Filesystem path for the dedicated server local control socket. Empty disables local control.")]
		public string ControlSocket = "";

		[Desc("For dedicated servers only, controls whether a game can be started with just one human player in the lobby.")]
		public bool EnableSingleplayer = false;

		[Desc("Query map information from the Resource Center if they are not available locally.")]
		public bool QueryMapRepository = true;

		[Desc("Enable client-side report generation to help debug desync errors.")]
		public bool EnableSyncReports = false;

		[Desc("Sets the timestamp format. Defaults to the ISO 8601 standard.")]
		public string TimestampFormat = "yyyy-MM-ddTHH:mm:ss";

		[Desc("Allow clients to see anonymised IPs for other clients.")]
		public bool ShareAnonymizedIPs = true;

		[Desc("Allow clients to see the country of other clients.")]
		public bool EnableGeoIP = true;

		[Desc("For dedicated servers only, save replays for all games played.")]
		public bool RecordReplays = false;

		[Desc("For dedicated servers only, treat maps that fail the lint checks as invalid.")]
		public bool EnableLintChecks = true;

		[Desc("For dedicated servers only, a comma separated list of map uids that are allowed to be used.")]
		public string[] MapPool = Array.Empty<string>();

		[Desc("Delay in milliseconds before newly joined players can send chat messages.")]
		public int FloodLimitJoinCooldown = 5000;

		[Desc("Amount of milliseconds player chat messages are tracked for.")]
		public int FloodLimitInterval = 5000;

		[Desc("Amount of chat messages per FloodLimitInterval a players can send before flood is detected.")]
		public int FloodLimitMessageCount = 5;

		[Desc("Delay in milliseconds before players can send chat messages after flood was detected.")]
		public int FloodLimitCooldown = 15000;

		[Desc("Can players vote to kick other players?")]
		public bool EnableVoteKick = true;

		[Desc("After how much time in miliseconds should the vote kick fail after idling?")]
		public int VoteKickTimer = 30000;

		[Desc("If a vote kick was unsuccessful for how long should the player who started the vote not be able to start new votes?")]
		public int VoteKickerCooldown = 120000;

		public ServerSettings Clone()
		{
			return (ServerSettings)MemberwiseClone();
		}
	}

	public class DebugSettings
	{
		[Desc("Display average FPS and tick/render times")]
		public bool PerfText = false;

		[Desc("Display a graph with various profiling traces")]
		public bool PerfGraph = false;

		[Desc("Number of samples to average over when calculating tick and render times.")]
		public int Samples = 25;

		[Desc("Check whether a newer version is available online.")]
		public bool CheckVersion = false;

		[Desc("Allow the collection of anonymous data such as Operating System, .NET runtime, OpenGL version and language settings.")]
		public bool SendSystemInformation = false;

		[Desc("Version of sysinfo that the player last opted in or out of.")]
		public int SystemInformationVersionPrompt = 0;

		[Desc("Sysinfo anonymous user identifier.")]
		public string UUID = Guid.NewGuid().ToString();

		[Desc("Enable hidden developer settings in the Advanced settings tab.")]
		public bool DisplayDeveloperSettings = false;

		[Desc("When true, single-player games auto-enable DevAll (full map, instant build, all tech, cash).")]
		public bool AutoDevCheats = false;

		[Desc("Display bot debug messages in the game chat.")]
		public bool BotDebug = false;

		[Desc("Display Lua debug messages in the game chat.")]
		public bool LuaDebug = false;

		[Desc("Enable the chat field during replays to allow use of console commands.")]
		public bool EnableDebugCommandsInReplays = false;

		[Desc("Enable perf.log output for traits, activities and effects.")]
		public bool EnableSimulationPerfLogging = false;

		[Desc("Amount of time required for triggering perf.log output.")]
		public float LongTickThresholdMs = 1;

		[Desc("Throw an exception if the world sync hash changes while evaluating user input.")]
		public bool SyncCheckUnsyncedCode = false;

		[Desc("Throw an exception if the world sync hash changes while evaluating BotModules.")]
		public bool SyncCheckBotModuleCode = false;
	}

	public class GraphicSettings
	{
		[Desc("This can be set to Windowed, Fullscreen or PseudoFullscreen.")]
		public WindowMode Mode = WindowMode.PseudoFullscreen;

		[Desc("Enable VSync.")]
		public bool VSync = true;

		[Desc("Screen resolution in fullscreen mode.")]
		public int2 FullscreenSize = new(0, 0);

		[Desc("Screen resolution in windowed mode.")]
		public int2 WindowedSize = new(1024, 768);

		public bool CursorDouble = false;

		[Desc("Draw the translucent fog overlay over explored cells that are outside the current field of view.")]
		public bool ShowFogOverlay = true;

		public WorldViewport ViewportDistance = WorldViewport.Extended;
		public float UIScale = 1;

		[Desc("Add a frame rate limiter.")]
		public bool CapFramerate = false;

		[Desc("At which frames per second to cap the framerate.")]
		public int MaxFramerate = 60;

		[Desc("Minimum divisor for the world render buffer. UI remains at native resolution.")]
		public int WorldDownscaleFactor = 1;

		[Desc("Set a frame rate limit of 1 render frame per game simulation frame (overrides CapFramerate/MaxFramerate).")]
		public bool CapFramerateToGameFps = false;

		[Desc("Disable the OpenGL debug message callback feature.")]
		public bool DisableGLDebugMessageCallback = false;

		[Desc("Disable operating-system provided cursor rendering.")]
		public bool DisableHardwareCursors = false;

		[Desc("Display index to use in a multi-monitor fullscreen setup.")]
		public int VideoDisplay = 0;

		[Desc("Preferred OpenGL profile to use.",
			"Modern: OpenGL Core Profile 3.2 or greater.",
			"Embedded: OpenGL ES 3.0 or greater.",
			"Legacy: OpenGL 2.1 with framebuffer_object extension (requires DisableLegacyGL: False)",
			"Automatic: Use the first supported profile.")]
		public GLProfile GLProfile = GLProfile.Automatic;

		[Desc("Preferred graphics backend. Automatic follows the accepted device policy.")]
		public GraphicsBackend GraphicsBackend = GraphicsBackend.Automatic;

		public int BatchSize = 8192;
		public int SheetSize = 2048;

		[Desc("Mobile memory profile. Applies on next game startup. Automatic selects low mode for " +
			"iOS devices with at most 4 GiB RAM and Android devices with at most 2 GiB RAM or a system low-RAM hint.")]
		public IosMemoryMode IosMemoryMode = IosMemoryMode.Automatic;
	}

	public class SoundSettings
	{
		public float SoundVolume = 0.5f;
		public float MusicVolume = 0.5f;
		public float VideoVolume = 0.5f;

		public bool Shuffle = false;
		public bool Repeat = false;

		public string Device = null;

		public bool CashTicks = true;
		public bool Mute = false;
		public bool MuteBackgroundMusic = false;
	}

	public class PlayerSettings
	{
		internal const string DefaultName = "NUKE HOUR";

		[Desc("Sets the player nickname.")]
		public string Name = DefaultName;
		public Color Color = Color.FromArgb(200, 32, 32);
		public string LastServer = "localhost:1234";
		public Color[] CustomColors = Array.Empty<Color>();
	}

	public enum MenuThemeMode { SovietMetal, TacticalRounded, ClassicSoviet }

	public enum InterfaceStyleMode { Legacy, Classic, ClassicHD, ModernHD }

	public class GameSettings
	{
		[Desc("Save local command replays for new games. Disabled by default; not screen video recording.")]
		public bool RecordReplays = false;
		[Desc("Unlock the three Hollywood heroes for newly created local skirmishes.")]
		public bool UnlockSkirmishHeroes = false;
		public bool ShouldRecordReplay(bool connectionAllowsRecording) => RecordReplays && connectionAllowsRecording;

		public string[] FavoriteMaps = Array.Empty<string>();
		public string[] LobbyPreferences = Array.Empty<string>();

		public string[] AiCustomProfiles = Array.Empty<string>();
		public string AiDefaultProfile = "normal";

		public string Platform = "Default";

		[Desc("Menu appearance, independent of production cameo quality.")]
		public MenuThemeMode MenuTheme = MenuThemeMode.SovietMetal;
		public int MenuThemeDefaultRevision;

		[Desc("Language preference for in-game text: System, zh-CN, or en.")]
		public string Language = LanguageSelectionPolicy.SystemPreference;

		[Desc("Use the high-definition production and support-power interface artwork.")]
		public bool UseHighDefinitionUI = true;

		[Desc("Interface artwork: Classic, ClassicHD, or ModernHD. Legacy migrates the old HD preference.")]
		public InterfaceStyleMode InterfaceStyle = InterfaceStyleMode.ClassicHD;

		public InterfaceStyleMode EffectiveInterfaceStyle => InterfaceStyle switch
		{
			InterfaceStyleMode.Legacy => UseHighDefinitionUI ? InterfaceStyleMode.ClassicHD : InterfaceStyleMode.Classic,
			InterfaceStyleMode.ModernHD => InterfaceStyleMode.ClassicHD,
			_ => InterfaceStyle,
		};

		[Desc("Stable mission identifiers completed by this local player.")]
		public string[] CompletedCampaignMissions = Array.Empty<string>();

		[Desc("Open a specific panel instead of the main menu on startup (skirmish, multiplayer, load, settings, replays, missions, editor, assetbrowser, credits, music, content). Cleared after use.")]
		public string LaunchInto = "";

		public bool ViewportEdgeScroll = true;
		public int ViewportEdgeScrollMargin = 5;

		public bool LockMouseWindow = false;
		public MouseScrollType MouseScroll = MouseScrollType.Standard;
		public MouseButtonPreference MouseButtonPreference = new();
		public float ViewportEdgeScrollStep = 30f;
		public float UIScrollSpeed = 50f;
		public float TouchPanSpeed = 1f;
		public float TouchJoystickSpeed = 1f;
		public string IosTouchPositions = "";
		public bool TouchJoystickInvertX = false;
		public bool TouchJoystickInvertY = false;
		public bool TouchPanInvertX = false;
		public bool TouchPanInvertY = false;
		public bool ShowTouchTrails = false;
		public bool QuickbarIconsOnly = false;
		public float ZoomSpeed = 0.04f;
		public int SelectionDeadzone = 24;
		public int MouseScrollDeadzone = 8;
		public int IosVirtualJoystickSize = 128;
		public bool LeftHandedMode = false;

		[Desc("Mobile production palette layout: Automatic, LargeSingleColumn, DoubleColumn, or CompactThreeColumns.")]
		public IosProductionPaletteMode IosProductionPaletteMode = IosProductionPaletteMode.Automatic;

		[Desc("Replace the iOS production scroll arrows with Cancel buttons; swipe vertically to scroll.")]
		public bool IosProductionCancelButtons = true;

		public bool UseClassicMouseStyle = false;
		public int ExternalMouseMode = 0; // 0 automatic, 1 touch, 2 mouse
		public int ExternalMouseLeft = 1;
		public int ExternalMouseRight = 3;
		public int ExternalMouseMiddle = 2;
		public bool ExternalMouseInvertWheel = false;
		public bool UseAlternateScrollButton = false;

		public bool HideReplayChat = false;

		public StatusBarsType StatusBars = StatusBarsType.Standard;
		public TargetLinesType TargetLines = TargetLinesType.Manual;
		public bool UsePlayerStanceColors = false;

		public bool AllowDownloading = true;

		[Desc("Filename of the authentication profile to use.")]
		public string AuthProfile = "player.oraid";

		[Desc("Enable the opt-in NUKE HOUR ranked account and matchmaking interface.")]
		public bool EnableRanked = false;

		[Desc("HTTPS NUKE HOUR Ranked Lobby base URL. Empty keeps ranked unavailable.")]
		public string RankedLobbyUrl = "";

		[Desc("Preferred official ranked matchmaking region.")]
		public string RankedRegion = "us-west";

		public Modifiers ZoomModifier = Modifiers.None;

		public bool FetchNews = false;

		[Desc("Version of introduction prompt that the player last viewed.")]
		public int IntroductionPromptVersion = 0;

		public MPGameFilters MPGameFilters = MPGameFilters.Waiting | MPGameFilters.Empty | MPGameFilters.Protected | MPGameFilters.Started;

		public bool PauseShellmap = false;

		[Desc("Allow mods to enable the Discord service that can interact with a local Discord client.")]
		public bool EnableDiscordService = true;

		public TextNotificationPoolFilters TextNotificationPoolFilters = TextNotificationPoolFilters.Feedback | TextNotificationPoolFilters.Transients;
	}

	public class Settings
	{
		readonly string settingsFile;

		public readonly PlayerSettings Player = new();
		public readonly GameSettings Game = new();
		public readonly SoundSettings Sound = new();
		public readonly GraphicSettings Graphics = new();
		public readonly ServerSettings Server = new();
		public readonly DebugSettings Debug = new();
		internal Dictionary<string, Hotkey> Keys = new();

		public readonly Dictionary<string, object> Sections;

		public string SystemLanguageTag { get; }

		// A direct clone of the file loaded from disk.
		// Any changed settings will be merged over this on save,
		// allowing us to persist any unknown configuration keys
		readonly List<MiniYamlNode> yamlCache = new();

		public Settings(string file, Arguments args)
		{
			settingsFile = file;
			SystemLanguageTag = ReadSystemLanguageTag(args);
			Sections = new Dictionary<string, object>()
			{
				{ "Player", Player },
				{ "Game", Game },
				{ "Sound", Sound },
				{ "Graphics", Graphics },
				{ "Server", Server },
				{ "Debug", Debug },
			};

			// Override fieldloader to ignore invalid entries
			var err1 = FieldLoader.UnknownFieldAction;
			var err2 = FieldLoader.InvalidValueAction;
			try
			{
				FieldLoader.UnknownFieldAction = (s, f) => Console.WriteLine($"Ignoring unknown field `{s}` on `{f.Name}`");

				if (File.Exists(settingsFile))
				{
					yamlCache = MiniYaml.FromFile(settingsFile, false);
					foreach (var yamlSection in yamlCache)
					{
						if (yamlSection.Key != null && Sections.TryGetValue(yamlSection.Key, out var settingsSection))
							LoadSectionYaml(yamlSection.Value, settingsSection);
					}

					var keysNode = yamlCache.FirstOrDefault(n => n.Key == "Keys");
					if (keysNode != null)
						foreach (var node in keysNode.Value.Nodes)
							if (node.Key != null)
								Keys[node.Key] = FieldLoader.GetValue<Hotkey>(node.Key, node.Value.Value);
				}

				// The field initializer supplies the default. An explicit selection
				// from before the revision marker is still a user preference.
				Game.MenuThemeDefaultRevision = Math.Max(1, Game.MenuThemeDefaultRevision);

				// Override with commandline args
				foreach (var kv in Sections)
					foreach (var f in kv.Value.GetType().GetFields())
						if (args.Contains(kv.Key + "." + f.Name))
							FieldLoader.LoadField(kv.Value, f.Name, args.GetValue(kv.Key + "." + f.Name, ""));
			}
			finally
			{
				FieldLoader.UnknownFieldAction = err1;
				FieldLoader.InvalidValueAction = err2;
			}

			if (!Enum.IsDefined(typeof(MenuThemeMode), Game.MenuTheme))
				Game.MenuTheme = MenuThemeMode.SovietMetal;

			Player.Name = MigrateLegacyPlayerName(Player.Name);
			Game.Language = LanguageSelectionPolicy.NormalizePreference(Game.Language);
		}

		public static string MigrateLegacyPlayerName(string name)
		{
			return name == "Commander" || name == "指挥官" ? PlayerSettings.DefaultName : name;
		}

		static string ReadSystemLanguageTag(Arguments args)
		{
			var systemLanguageTag = args.GetValue("Engine.SystemLanguage", null);
			if (!string.IsNullOrWhiteSpace(systemLanguageTag))
				return systemLanguageTag;

			try
			{
				return CultureInfo.CurrentUICulture.Name;
			}
			catch (Exception)
			{
				return LanguageSelectionPolicy.English;
			}
		}

		public void Save()
		{
			var yamlCacheBuilder = yamlCache.ConvertAll(n => new MiniYamlNodeBuilder(n));
			foreach (var kv in Sections)
			{
				var sectionYaml = yamlCacheBuilder.FirstOrDefault(x => x.Key == kv.Key);
				if (sectionYaml == null)
				{
					sectionYaml = new MiniYamlNodeBuilder(kv.Key, new MiniYamlBuilder(""));
					yamlCacheBuilder.Add(sectionYaml);
				}

				var defaultValues = Activator.CreateInstance(kv.Value.GetType());
				var fields = FieldLoader.GetTypeLoadInfo(kv.Value.GetType());
				foreach (var fli in fields)
				{
					var serialized = FieldSaver.FormatValue(kv.Value, fli.Field);
					var defaultSerialized = FieldSaver.FormatValue(defaultValues, fli.Field);

					// Fields with their default value are not saved in the settings yaml
					// Make sure that we erase any previously defined custom values
					if (serialized == defaultSerialized)
						sectionYaml.Value.Nodes.RemoveAll(n => n.Key == fli.YamlName);
					else
					{
						// Update or add the custom value
						var fieldYaml = sectionYaml.Value.NodeWithKeyOrDefault(fli.YamlName);
						if (fieldYaml != null)
							fieldYaml.Value.Value = serialized;
						else
							sectionYaml.Value.Nodes.Add(new MiniYamlNodeBuilder(fli.YamlName, new MiniYamlBuilder(serialized)));
					}
				}
			}

			var keysYaml = yamlCacheBuilder.FirstOrDefault(x => x.Key == "Keys");
			if (keysYaml == null)
			{
				keysYaml = new MiniYamlNodeBuilder("Keys", new MiniYamlBuilder(""));
				yamlCacheBuilder.Add(keysYaml);
			}

			keysYaml.Value.Nodes.Clear();
			foreach (var kv in Keys)
				keysYaml.Value.Nodes.Add(new MiniYamlNodeBuilder(kv.Key, FieldSaver.FormatValue(kv.Value)));

			yamlCacheBuilder.WriteToFile(settingsFile);
			yamlCache.Clear();
			yamlCache.AddRange(yamlCacheBuilder.Select(n => n.Build()));
		}

		static string SanitizedName(string dirty)
		{
			if (string.IsNullOrEmpty(dirty))
				return null;

			var clean = dirty;

			// reserved characters for MiniYAML and JSON
			var disallowedChars = new char[] { '#', '@', ':', '\n', '\t', '[', ']', '{', '}', '<', '>', '"', '`' };
			foreach (var disallowedChar in disallowedChars)
				clean = clean.Replace(disallowedChar.ToString(), string.Empty);

			return clean;
		}

		public string SanitizedServerName(string dirty)
		{
			var clean = SanitizedName(dirty);
			if (string.IsNullOrWhiteSpace(clean))
				return $"{SanitizedPlayerName(Player.Name)}'s Game";
			else
				return clean;
		}

		public static string SanitizedPlayerName(string dirty)
		{
			var forbiddenNames = new string[] { "Open", "Closed" };

			var clean = SanitizedName(dirty);

			if (string.IsNullOrWhiteSpace(clean) || forbiddenNames.Contains(clean))
				clean = new PlayerSettings().Name;

			// avoid UI glitches
			if (clean.Length > 16)
				clean = clean[..16];

			return clean;
		}

		static void LoadSectionYaml(MiniYaml yaml, object section)
		{
			var defaults = Activator.CreateInstance(section.GetType());
			FieldLoader.InvalidValueAction = (s, t, f) =>
			{
				var ret = defaults.GetType().GetField(f).GetValue(defaults);
				Console.WriteLine($"FieldLoader: Cannot parse `{s}` into `{f}:{t.Name}`; substituting default `{ret}`");
				return ret;
			};

			FieldLoader.Load(section, yaml);
		}
	}
}
