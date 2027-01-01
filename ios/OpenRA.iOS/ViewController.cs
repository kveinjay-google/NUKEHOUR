using CoreAnimation;
using CoreGraphics;
using Foundation;
using OpenRA;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.LoadScreens;
using UIKit;

namespace OpenRA.iOS;

static class IosCommandCenterArt
{
	const string BundleDirectory = "mods/ra2/uibits";
	const double SheetSize = 2048;
	static readonly CGRect LandscapeSheetRegion = new(0, 0, 1920 / SheetSize, 1080 / SheetSize);

	public static UIImage? GameMenuBackground(bool tactical, IosMainMenuShellProfile profile)
	{
		if (tactical)
			return IosImporterArtwork.Cropped("lobby-posters/tactical-harbor.png", new CGRect(0, 0, 1672, 941), 2048);

		return profile switch
		{
			IosMainMenuShellProfile.Tablet => IosImporterArtwork.Cropped("cc-soviet-shell-tablet.png", new CGRect(0, 0, 1536, 1152), 2048),
			IosMainMenuShellProfile.Ultrawide => IosImporterArtwork.Cropped("cc-soviet-shell-ultrawide.png", new CGRect(0, 0, 2048, 947), 2048),
			_ => IosImporterArtwork.Cropped("cc-soviet-shell-standard.png", new CGRect(0, 0, 1920, 1080), 2048),
		};
	}

	public static UIImageView Background(string filename)
		=> Create(filename, UIViewContentMode.ScaleAspectFill);

	public static UIImageView Overlay(string filename)
		=> Create(filename, UIViewContentMode.ScaleAspectFit);

	static UIImageView Create(string filename, UIViewContentMode contentMode)
	{
		var resourceRoot = NSBundle.MainBundle.ResourcePath ?? string.Empty;
		var path = Path.Combine(resourceRoot, BundleDirectory, filename);
		var view = new UIImageView
		{
			Image = IosNativeArtwork.Load(path),
			ContentMode = contentMode,
			ClipsToBounds = true,
			UserInteractionEnabled = false,
		};

		// OpenRA stores generated page art in a GPU-safe 2048x2048 sheet, with
		// the normalized 1920x1080 artwork anchored at the top-left. UIKit does
		// not know the chrome region, so crop the layer to the same live area.
		view.Layer.ContentsRect = LandscapeSheetRegion;
		return view;
	}
}

public sealed class IosNativeStrings
{
	static readonly IosNativeStrings English = new()
	{
		Running = "NUKE HOUR is running",
		LoadingGame = "Loading game…",
		StartupFailureTitle = "NUKE HOUR could not start",
		StartupFailureMessage = "An unexpected error prevented the game from starting. Restart the app. If the problem continues, share the diagnostic log.",
		StartupFailureCodeLabel = "Error code",
		StartupFailureCauseLabel = "Likely cause",
		StartupFailureActionLabel = "What to do",
		StartupFailureReportHint = "When reporting this problem, include the error code, device model, and NUKE HOUR build number.",
		StartupFailureGraphicsCause = "The graphics renderer could not initialize or complete a graphics operation. The diagnostic report includes the failing backend and operation when available.",
		StartupFailureGraphicsAction = "Restart the app. If this repeats, report the code before importing files again.",
		StartupFailureNetworkCause = "The local game session ended before the client finished entering the match.",
		StartupFailureNetworkAction = "Return to the menu and start the match again.",
		StartupFailureContentCause = "A required imported game file could not be read or validated.",
		StartupFailureContentAction = "Open Resource Status, verify the named files, and re-import the affected content.",
		StartupFailureMapCause = "The selected map is missing, was not imported, or is not compatible with this build.",
		StartupFailureMapAction = "Return to Resource Status and re-import the map archives or choose another available map.",
		StartupFailureMemoryCause = "iOS could not provide enough memory to finish loading the game.",
		StartupFailureMemoryAction = "Close other apps, restart NUKE HOUR, and try again.",
		StartupFailureRuntimeCause = "The iOS AOT runtime could not execute a required native callback.",
		StartupFailureRuntimeAction = "Restart the app. If this repeats, report the error code and build number.",
		StartupFailureGeneralCause = "The game encountered an unclassified startup error.",
		StartupFailureGeneralAction = "Restart the app. If it repeats, report the code and diagnostic log.",
		ChooseFiles = "Choose Game Files",
		ImportBase = "Import Base Game",
		ImportYuri = "Import Yuri's Revenge",
		ViewLicense = "View Licenses",
		Acknowledgements = "Special Thanks",
		ViewResourceDetails = "Resource Status · View All",
		ContinueGame = "Enter Game",
		Close = "Close",
		SupportProject = "Support NUKE HOUR",
		ViewAllSupporters = "More on Official Website",
		ReturnHome = "Return Home",
		AcknowledgementsKicker = "NUKE HOUR  //  COMMUNITY HONOR ROLL",
		AcknowledgementsTitle = "Special Thanks",
		AcknowledgementsMessage = "NUKE HOUR exists because players, testers, translators, artists, and open-source contributors chose to help. This permanent honor wall recognizes the people who keep the project moving forward.",
		SupportersTitle = "SUPPORTERS",
		SupportersPending = "The first public supporter names will appear here after publication permission is confirmed.",
		CommunityCreditsTitle = "COMMUNITY SIGNAL",
		SupporterPrivacyNote = "Display names are published only with the supporter's permission.",
		NoticeTitle = "Important Notice",
		OfficialWebsite = "Official Website · nukehour.com",
		WebsiteAccessibilityHint = "Opens the official NUKE HOUR website in your browser.",
		SupportAccessibilityHint = "Opens the official NUKE HOUR support page in your browser.",
		CheckingTitle = "Content Check",
		NeedsBaseTitle = "Import Game Content",
		NeedsMapsTitle = "Import Skirmish Maps",
		ImportingTitle = "Importing",
		NeedsYuriTitle = "Base Game Ready",
		ReadyTitle = "Ready",
		ErrorTitle = "Import Incomplete",
		CheckingMessage = "Checking legally owned game content…",
		NeedsBaseMessage = "Choose the game folder or any parent folder containing your legally owned Red Alert 2 copy. NUKE HOUR searches subfolders and keeps supported game data only; EXE, DLL and unrelated files are skipped. The app does not download or include official game content.",
		NeedsMapsMessage = "Skirmish maps are still missing. Import the game folder or a parent folder; NUKE HOUR searches subfolders for multi.mix (RA2), multimd.mix (Yuri's Revenge), and other supported game data. Loose .map, .mpr, .yrm, and .oramap files are also supported.",
		NeedsYuriMessage = "The base game is ready. You can enter the game now or import Yuri's Revenge files.",
		ReadyMessage = "The legally owned game content check is complete.",
		ImportingMessage = "Validating and copying legally owned game content. Keep the app open…",
		CancelledMessage = "File selection was cancelled.",
		CheckingState = "Checking",
		ImportedState = "Imported",
		MissingState = "Not imported",
		Ra2MixPurpose = "Red Alert 2 core game assets",
		LanguageMixPurpose = "Red Alert 2 text, interface, and audio",
		Ra2MdMixPurpose = "Yuri's Revenge game assets",
		LangMdMixPurpose = "Yuri's Revenge text and audio",
		MultiMixPurpose = "Red Alert 2 skirmish map archive",
		MultiMdMixPurpose = "Yuri's Revenge skirmish map archive",
		Maps01MixPurpose = "Red Alert 2 Allied campaign missions",
		Maps02MixPurpose = "Red Alert 2 Soviet campaign missions",
		MapsMd03MixPurpose = "Yuri's Revenge campaign missions",
		Movies01MixPurpose = "Allied campaign cinematics (optional)",
		Movies02MixPurpose = "Soviet campaign cinematics (optional)",
		MovMd03MixPurpose = "Yuri's Revenge cinematics (optional)",
		ThemeMixPurpose = "Red Alert 2 music",
		ThemeMdMixPurpose = "Yuri's Revenge music",
		WdtMixPurpose = "Steam supplemental data (optional)",
		CompatibilityProfileLabel = "Detected content",
		IncompleteProfile = "Incomplete retail content",
		RedAlert2Profile = "Red Alert 2 compatible",
		CombinedProfile = "Red Alert 2 + Yuri's Revenge compatible",
		SteamProfile = "Complete RA2 + Yuri resource collection",
		GenericImportError = "The selected files could not be imported.",
		CancelledError = "File selection was cancelled.",
		UnsupportedFileError = "The selected files include unsupported game content.",
		ExecutableContentError = "Executable files cannot be imported.",
		InsufficientSpaceError = "There is not enough free space to import these files.",
		IncompleteBaseContentError = "The selected files do not contain a complete Red Alert 2 base installation.",
		DuplicateFileError = "Multiple selected files have the same name.",
		InvalidArchiveError = "A selected MIX archive or map package is damaged or does not contain the expected game data.",
		IoFailureError = "The files could not be read or copied. Check access and try again.",
		LicenseTitle = "License and content notice",
		NoticeBody = "NUKE HOUR is an independent, free and open-source community project. " +
			"EA has not endorsed and does not support this product. NUKE HOUR is not affiliated with, sponsored by, authorized by, or officially partnered with Electronic Arts Inc., Apple Inc., or Google LLC.\n\n" +
			"NUKE HOUR contains no third-party retail game files. The original built-in demo requires no commercial game files. To run compatible commercial games, you must manually import the required files from a legally purchased and owned copy. Command & Conquer: Red Alert 2 and Yuri's Revenge are named only to describe compatibility and identify the files to import.\n\n" +
			"NUKE HOUR is completely free and open-source. Any claim that a separately sold copy is an officially authorized NUKE HOUR edition is false. If you paid for one, report the seller and request a refund.\n\n" +
			"Download only from the official NUKE HOUR website to reduce the risk of tampering or malicious code.\n\n" +
			"Command & Conquer, Red Alert 2, and Yuri's Revenge and related marks belong to Electronic Arts Inc. or their respective owners. Apple, macOS, iOS, and iPadOS are trademarks of Apple Inc. Android and Google are trademarks of Google LLC.\n\n" +
			"The game engine is released under GNU GPL v3 or later. Source code and build instructions are provided with the project.",
	};

	static readonly IosNativeStrings Chinese = new()
	{
		Running = "NUKE HOUR 正在运行",
		LoadingGame = "正在载入游戏…",
		StartupFailureTitle = "NUKE HOUR 无法启动",
		StartupFailureMessage = "发生意外错误，游戏无法启动。请重新启动应用；如果问题仍然存在，请提供诊断日志。",
		StartupFailureCodeLabel = "错误代码",
		StartupFailureCauseLabel = "可能原因",
		StartupFailureActionLabel = "处理建议",
		StartupFailureReportHint = "反馈问题时，请同时提供错误代码、设备型号和 NUKE HOUR 构建版本。",
		StartupFailureGraphicsCause = "图形渲染器未能初始化或完成绘制操作；诊断报告会保留已获取的渲染后端及失败环节。",
		StartupFailureGraphicsAction = "请重新启动应用；如重复出现，请先记录错误代码，无需反复导入资源。",
		StartupFailureNetworkCause = "本地游戏会话在客户端完成进入对局前意外结束。",
		StartupFailureNetworkAction = "请返回菜单并重新创建或进入对局。",
		StartupFailureContentCause = "某个必需的已导入游戏文件无法读取或校验。",
		StartupFailureContentAction = "请打开资源文件状态，核对列出的文件并重新导入受影响的内容。",
		StartupFailureMapCause = "所选地图缺失、尚未成功导入，或与当前构建版本不兼容。",
		StartupFailureMapAction = "请返回资源文件状态重新导入地图归档，或改选列表中可用的地图。",
		StartupFailureMemoryCause = "iOS 没有提供足够内存来完成游戏加载。",
		StartupFailureMemoryAction = "请关闭其他应用，重新启动 NUKE HOUR 后再次尝试。",
		StartupFailureRuntimeCause = "iOS AOT 运行时无法执行游戏所需的原生回调。",
		StartupFailureRuntimeAction = "请重新启动应用；如重复出现，请反馈错误代码和构建版本。",
		StartupFailureGeneralCause = "游戏遇到了尚未分类的启动异常。",
		StartupFailureGeneralAction = "请重新启动应用；如重复出现，请反馈错误代码和诊断日志。",
		ChooseFiles = "选择正版游戏文件",
		ImportBase = "导入基础游戏",
		ImportYuri = "导入尤里的复仇",
		ViewLicense = "查看许可证",
		Acknowledgements = "特别鸣谢",
		ViewResourceDetails = "资源文件状态 · 查看全部",
		ContinueGame = "进入游戏",
		Close = "关闭",
		SupportProject = "支持一下",
		ViewAllSupporters = "官网查看更多",
		ReturnHome = "返回首页",
		AcknowledgementsKicker = "NUKE HOUR  //  社区荣誉名录",
		AcknowledgementsTitle = "特别鸣谢",
		AcknowledgementsMessage = "NUKE HOUR 的每一步，都离不开玩家、测试者、翻译者、美术创作者与开源贡献者的支持。这面永久荣誉墙，记录所有推动项目继续前进的人。",
		SupportersTitle = "支持者名单",
		SupportersPending = "首批支持者将在确认公开展示许可后登记于此。",
		CommunityCreditsTitle = "社区贡献",
		SupporterPrivacyNote = "仅在支持者本人许可后公开展示名称。",
		NoticeTitle = "重要声明",
		OfficialWebsite = "官方网站 · nukehour.com",
		WebsiteAccessibilityHint = "在浏览器中打开 NUKE HOUR 官方网站。",
		SupportAccessibilityHint = "在浏览器中打开 NUKE HOUR 官方支持页面。",
		CheckingTitle = "资源检查",
		NeedsBaseTitle = "导入正版游戏资源",
		NeedsMapsTitle = "导入遭遇战地图",
		ImportingTitle = "正在导入",
		NeedsYuriTitle = "基础游戏已就绪",
		ReadyTitle = "准备完成",
		ErrorTitle = "导入未完成",
		CheckingMessage = "正在检查正版游戏资源…",
		NeedsBaseMessage = "请选择正版《红色警戒 2》游戏文件夹或其上级目录。NUKE HOUR 会递归查找，只保留支持的游戏资源，并跳过 EXE、DLL 等无关文件。应用不会下载或附带官方资源。",
		NeedsMapsMessage = "尚未导入遭遇战地图。请选择游戏目录或其上级目录，NUKE HOUR 会递归查找 multi.mix（红警 2）、multimd.mix（尤里的复仇）等资源；也支持单独导入 .map、.mpr、.yrm 和 .oramap 地图。",
		NeedsYuriMessage = "基础游戏已就绪。您可以继续进入游戏，或导入《尤里的复仇》文件。",
		ReadyMessage = "正版游戏资源检查完成。",
		ImportingMessage = "正在校验并复制正版游戏资源，请勿关闭应用…",
		CancelledMessage = "已取消选择。",
		CheckingState = "检查中",
		ImportedState = "已导入",
		MissingState = "未导入",
		Ra2MixPurpose = "基础游戏核心资源",
		LanguageMixPurpose = "基础游戏文字、界面与音频",
		Ra2MdMixPurpose = "尤里的复仇游戏资源",
		LangMdMixPurpose = "尤里的复仇文字与音频",
		MultiMixPurpose = "红警 2 遭遇战地图包",
		MultiMdMixPurpose = "尤里的复仇遭遇战地图包",
		Maps01MixPurpose = "红警 2 盟军战役任务包",
		Maps02MixPurpose = "红警 2 苏军战役任务包",
		MapsMd03MixPurpose = "尤里的复仇战役任务包",
		Movies01MixPurpose = "盟军战役剧情影片（可选）",
		Movies02MixPurpose = "苏军战役剧情影片（可选）",
		MovMd03MixPurpose = "尤里的复仇剧情影片（可选）",
		ThemeMixPurpose = "红警 2 背景音乐",
		ThemeMdMixPurpose = "尤里的复仇背景音乐",
		WdtMixPurpose = "Steam 版补充资料（可选）",
		CompatibilityProfileLabel = "识别到的内容",
		IncompleteProfile = "零售资源不完整",
		RedAlert2Profile = "兼容《红色警戒 2》",
		CombinedProfile = "兼容《红色警戒 2》与《尤里的复仇》",
		SteamProfile = "完整资源合集（红警 2＋尤里复仇）",
		GenericImportError = "无法导入所选文件。",
		CancelledError = "已取消文件选择。",
		UnsupportedFileError = "所选文件包含不支持的游戏资源。",
		ExecutableContentError = "不能导入可执行文件。",
		InsufficientSpaceError = "可用空间不足，无法导入这些文件。",
		IncompleteBaseContentError = "所选文件不包含完整的《红色警戒 2》基础游戏内容。",
		DuplicateFileError = "多个所选文件使用了相同的文件名。",
		InvalidArchiveError = "所选 MIX 文件或地图包已损坏，或其中不包含预期的游戏数据。",
		IoFailureError = "无法读取或复制文件，请检查访问权限后重试。",
		LicenseTitle = "许可证与资源说明",
		NoticeBody = "NUKE HOUR 是由社区独立开发的完全免费开源项目。EA 未认可且不支持本产品。NUKE HOUR 与 Electronic Arts Inc.、Apple Inc. 或 Google LLC 不存在隶属、赞助、授权或官方合作关系。\n\n" +
			"NUKE HOUR 不包含任何第三方零售游戏文件。内置原创 Demo 无需商业游戏文件；运行兼容商业游戏时，用户必须从自己合法购买并拥有的正版游戏副本中手动导入所需文件。《Command & Conquer: Red Alert 2》和《Yuri's Revenge》的名称仅用于说明兼容性，以及帮助用户识别需要导入的文件。\n\n" +
			"NUKE HOUR 完全免费开源。任何声称所售副本是 NUKE HOUR 官方授权版本的行为均属虚假宣传；如已付款，请向销售平台举报并申请退款。\n\n" +
			"请仅从 NUKE HOUR 官方网站下载安装，以降低软件被篡改或植入恶意代码的风险。\n\n" +
			"《Command & Conquer》《Red Alert 2》和《Yuri's Revenge》及相关商标归 Electronic Arts Inc. 或相应权利人所有。Apple、macOS、iOS 和 iPadOS 是 Apple Inc. 的商标。Android 和 Google 是 Google LLC 的商标。\n\n" +
			"游戏引擎依据 GNU GPL v3 或更高版本发布。源代码与构建说明随项目提供。",
	};

	public string LoadingGame { get; private init; } = string.Empty;
	public string Running { get; private init; } = string.Empty;
	public string StartupFailureTitle { get; private init; } = string.Empty;
	public string StartupFailureMessage { get; private init; } = string.Empty;
	public string StartupFailureCodeLabel { get; private init; } = string.Empty;
	public string StartupFailureCauseLabel { get; private init; } = string.Empty;
	public string StartupFailureActionLabel { get; private init; } = string.Empty;
	public string StartupFailureReportHint { get; private init; } = string.Empty;
	public string StartupFailureGraphicsCause { get; private init; } = string.Empty;
	public string StartupFailureGraphicsAction { get; private init; } = string.Empty;
	public string StartupFailureNetworkCause { get; private init; } = string.Empty;
	public string StartupFailureNetworkAction { get; private init; } = string.Empty;
	public string StartupFailureContentCause { get; private init; } = string.Empty;
	public string StartupFailureContentAction { get; private init; } = string.Empty;
	public string StartupFailureMapCause { get; private init; } = string.Empty;
	public string StartupFailureMapAction { get; private init; } = string.Empty;
	public string StartupFailureMemoryCause { get; private init; } = string.Empty;
	public string StartupFailureMemoryAction { get; private init; } = string.Empty;
	public string StartupFailureRuntimeCause { get; private init; } = string.Empty;
	public string StartupFailureRuntimeAction { get; private init; } = string.Empty;
	public string StartupFailureGeneralCause { get; private init; } = string.Empty;
	public string StartupFailureGeneralAction { get; private init; } = string.Empty;
	public string ChooseFiles { get; private init; } = string.Empty;
	public string ImportBase { get; private init; } = string.Empty;
	public string ImportYuri { get; private init; } = string.Empty;
	public string ViewLicense { get; private init; } = string.Empty;
	public string Acknowledgements { get; private init; } = string.Empty;
	public string ViewResourceDetails { get; private init; } = string.Empty;
	public string ContinueGame { get; private init; } = string.Empty;
	public string Close { get; private init; } = string.Empty;
	public string SupportProject { get; private init; } = string.Empty;
	public string ViewAllSupporters { get; private init; } = string.Empty;
	public string ReturnHome { get; private init; } = string.Empty;
	public string AcknowledgementsKicker { get; private init; } = string.Empty;
	public string AcknowledgementsTitle { get; private init; } = string.Empty;
	public string AcknowledgementsMessage { get; private init; } = string.Empty;
	public string SupportersTitle { get; private init; } = string.Empty;
	public string SupportersPending { get; private init; } = string.Empty;
	public string CommunityCreditsTitle { get; private init; } = string.Empty;
	public string SupporterPrivacyNote { get; private init; } = string.Empty;
	public string NoticeTitle { get; private init; } = string.Empty;
	public string NoticeBody { get; private init; } = string.Empty;
	public string OfficialWebsite { get; private init; } = string.Empty;
	public string WebsiteAccessibilityHint { get; private init; } = string.Empty;
	public string SupportAccessibilityHint { get; private init; } = string.Empty;
	public string CheckingTitle { get; private init; } = string.Empty;
	public string NeedsBaseTitle { get; private init; } = string.Empty;
	public string NeedsMapsTitle { get; private init; } = string.Empty;
	public string ImportingTitle { get; private init; } = string.Empty;
	public string NeedsYuriTitle { get; private init; } = string.Empty;
	public string ReadyTitle { get; private init; } = string.Empty;
	public string ErrorTitle { get; private init; } = string.Empty;
	public string CheckingMessage { get; private init; } = string.Empty;
	public string NeedsBaseMessage { get; private init; } = string.Empty;
	public string NeedsMapsMessage { get; private init; } = string.Empty;
	public string NeedsYuriMessage { get; private init; } = string.Empty;
	public string ReadyMessage { get; private init; } = string.Empty;
	public string ImportingMessage { get; private init; } = string.Empty;
	public string CancelledMessage { get; private init; } = string.Empty;
	public string CheckingState { get; private init; } = string.Empty;
	public string ImportedState { get; private init; } = string.Empty;
	public string MissingState { get; private init; } = string.Empty;
	public string Ra2MixPurpose { get; private init; } = string.Empty;
	public string LanguageMixPurpose { get; private init; } = string.Empty;
	public string Ra2MdMixPurpose { get; private init; } = string.Empty;
	public string LangMdMixPurpose { get; private init; } = string.Empty;
	public string MultiMixPurpose { get; private init; } = string.Empty;
	public string MultiMdMixPurpose { get; private init; } = string.Empty;
	public string Maps01MixPurpose { get; private init; } = string.Empty;
	public string Maps02MixPurpose { get; private init; } = string.Empty;
	public string MapsMd03MixPurpose { get; private init; } = string.Empty;
	public string Movies01MixPurpose { get; private init; } = string.Empty;
	public string Movies02MixPurpose { get; private init; } = string.Empty;
	public string MovMd03MixPurpose { get; private init; } = string.Empty;
	public string ThemeMixPurpose { get; private init; } = string.Empty;
	public string ThemeMdMixPurpose { get; private init; } = string.Empty;
	public string WdtMixPurpose { get; private init; } = string.Empty;
	public string CompatibilityProfileLabel { get; private init; } = string.Empty;
	public string IncompleteProfile { get; private init; } = string.Empty;
	public string RedAlert2Profile { get; private init; } = string.Empty;
	public string CombinedProfile { get; private init; } = string.Empty;
	public string SteamProfile { get; private init; } = string.Empty;
	public string GenericImportError { get; private init; } = string.Empty;
	public string CancelledError { get; private init; } = string.Empty;
	public string UnsupportedFileError { get; private init; } = string.Empty;
	public string ExecutableContentError { get; private init; } = string.Empty;
	public string InsufficientSpaceError { get; private init; } = string.Empty;
	public string IncompleteBaseContentError { get; private init; } = string.Empty;
	public string DuplicateFileError { get; private init; } = string.Empty;
	public string InvalidArchiveError { get; private init; } = string.Empty;
	public string IoFailureError { get; private init; } = string.Empty;
	public string LicenseTitle { get; private init; } = string.Empty;
	public string LicenseBody => NoticeBody;

	IosNativeStrings() { }

	public static IosNativeStrings ForLanguage(string language)
		=> language == LanguageSelectionPolicy.SimplifiedChinese ? Chinese : English;

	internal (string Cause, string Action) StartupFailureDescription(IosStartupFailureCategory category)
		=> category switch
		{
			IosStartupFailureCategory.Graphics => (StartupFailureGraphicsCause, StartupFailureGraphicsAction),
			IosStartupFailureCategory.Network => (StartupFailureNetworkCause, StartupFailureNetworkAction),
			IosStartupFailureCategory.Content => (StartupFailureContentCause, StartupFailureContentAction),
			IosStartupFailureCategory.Map => (StartupFailureMapCause, StartupFailureMapAction),
			IosStartupFailureCategory.Memory => (StartupFailureMemoryCause, StartupFailureMemoryAction),
			IosStartupFailureCategory.Runtime => (StartupFailureRuntimeCause, StartupFailureRuntimeAction),
			_ => (StartupFailureGeneralCause, StartupFailureGeneralAction)
		};

	public string WizardTitle(IosContentImportState state) => state switch
	{
		IosContentImportState.Checking => CheckingTitle,
		IosContentImportState.NeedsBase => NeedsBaseTitle,
		IosContentImportState.NeedsMaps => NeedsMapsTitle,
		IosContentImportState.MapsPending => this == Chinese ? "地图等待兼容性检查" : "Maps Await Compatibility Checks",
		IosContentImportState.Importing => ImportingTitle,
		IosContentImportState.NeedsYuriOptional => NeedsYuriTitle,
		IosContentImportState.Ready => ReadyTitle,
		_ => ErrorTitle,
	};

	public string ImportError(RetailImportError error) => error switch
	{
		RetailImportError.None => GenericImportError,
		RetailImportError.Cancelled => CancelledError,
		RetailImportError.UnsupportedFile => UnsupportedFileError,
		RetailImportError.ExecutableContent => ExecutableContentError,
		RetailImportError.InsufficientSpace => InsufficientSpaceError,
		RetailImportError.IncompleteBaseContent => IncompleteBaseContentError,
		RetailImportError.DuplicateFile => DuplicateFileError,
		RetailImportError.InvalidArchive => InvalidArchiveError,
		RetailImportError.IoFailure => IoFailureError,
		_ => GenericImportError,
	};

	public string CompatibilityProfile(RetailContentProfile profile) => profile switch
	{
		RetailContentProfile.RedAlert2 => RedAlert2Profile,
		RetailContentProfile.CombinedCollection => CombinedProfile,
		RetailContentProfile.SteamComplete or RetailContentProfile.CompleteCollection => SteamProfile,
		RetailContentProfile.YuriExpansion => IncompleteProfile,
		_ => IncompleteProfile,
	};

	public string WithCompatibilityProfile(string message, RetailContentStatus status)
		=> $"{message}\n{CompatibilityProfileLabel}: {CompatibilityProfile(status.Profile)}";

	public string ImportFailureMessage(RetailImportError error, string detail)
	{
		var summary = ImportError(error);
		return string.IsNullOrWhiteSpace(detail) ? summary : $"{summary}\n\n{detail}";
	}

	public string ContentFileStatusLine(RetailContentFileStatus file, bool checking)
	{
		var state = checking ? CheckingState : file.Imported ? ImportedState : MissingState;
		return $"●  {file.FileName} — {ContentFilePurpose(file.FileName)} · {state}";
	}

	public string ContentFilePurpose(string fileName) => fileName.ToLowerInvariant() switch
	{
		"ra2.mix" => Ra2MixPurpose,
		"language.mix" => LanguageMixPurpose,
		"ra2md.mix" => Ra2MdMixPurpose,
		"langmd.mix" => LangMdMixPurpose,
		"multi.mix" => MultiMixPurpose,
		"multimd.mix" => MultiMdMixPurpose,
		"maps01.mix" => Maps01MixPurpose,
		"maps02.mix" => Maps02MixPurpose,
		"mapsmd03.mix" => MapsMd03MixPurpose,
		"movies01.mix" => Movies01MixPurpose,
		"movies02.mix" => Movies02MixPurpose,
		"movmd03.mix" => MovMd03MixPurpose,
		"theme.mix" => ThemeMixPurpose,
		"thememd.mix" => ThemeMdMixPurpose,
		"wdt.mix" => WdtMixPurpose,
		_ => fileName,
	};
}

sealed class IosContentDetailsViewController : IosImporterDocumentViewController
{
 public IosContentDetailsViewController(IosContentWizardModel model, IosNativeStrings strings, Action? exportDiagnostics = null)
  : base(strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese), strings.ViewResourceDetails,
   Body(model, strings), 0)
 {
  if (model.ImportResult != null && exportDiagnostics != null)
  {
   var chinese = strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese);
   AddAction(chinese ? "导出完整失败日志" : "Export Full Failure Log",
    () => DismissViewController(true, exportDiagnostics), true);
  }
 }

 static string Body(IosContentWizardModel model, IosNativeStrings strings)
 {
  var lines = (model.Status?.Files ?? RetailContentCatalog.KnownFiles.Select(f => new RetailContentFileStatus(f, false)).ToArray())
   .Select(f => strings.ContentFileStatusLine(f, model.State == IosContentImportState.Checking)).ToList();
  if (model.ImportResult is not { } result)
   return string.Join("\n\n", lines);

  var chinese = strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese);
  lines.Add(string.Empty);
  lines.Add(chinese ? "本次导入结果" : "Import Results");
  lines.Add($"{result.Error}: {result.Message}");
  foreach (var file in result.Files)
  {
   var state = file.State switch
   {
    RetailImportFileState.Imported => chinese ? "导入成功" : "Imported",
    RetailImportFileState.Skipped => chinese ? "已跳过" : "Skipped",
    RetailImportFileState.Validated => chinese ? "校验通过，未安装" : "Validated, not installed",
    _ => chinese ? "失败" : "Failed",
   };
   lines.Add($"{state} · {file.FileName} · {file.Bytes} bytes");
   if (!string.IsNullOrWhiteSpace(file.SourcePath)) lines.Add($"  {file.SourcePath}");
   if (!string.IsNullOrWhiteSpace(file.Message)) lines.Add($"  {file.Message}");
   if (!string.IsNullOrWhiteSpace(file.Sha256)) lines.Add($"  SHA-256: {file.Sha256}");
  }
  return string.Join("\n", lines);
 }
}

sealed class IosLicenseViewController : IosImporterDocumentViewController
{
 public IosLicenseViewController(IosNativeStrings strings, Action openWebsite)
  : base(strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese), strings.LicenseTitle, strings.LicenseBody, 3)
 { AddAction(strings.OfficialWebsite, openWebsite); }
}

public sealed class ViewController : UIViewController
{
	static readonly NSUrl OfficialWebsiteUrl = new("https://nukehour.com");
	static readonly NSUrl SupportPageUrl = new("https://nukehour.com/supporters#support");
	static readonly NSUrl SupportersPageUrl = new("https://nukehour.com/supporters");
	readonly IosNativeStrings strings;
	Action? startWhenLandscape;
	bool didStart;
	UIView? contentWizard;
	UIWindow? contentManagementWindow;
	UIWindow? gameLaunchCover;
	long launchRequestedAt;
	UIWindow? previousGameWindow;

	public UIViewController ContentManagementPresenter => contentManagementWindow?.RootViewController ?? this;

	sealed class ContentManagementController : UIViewController
	{
		public Action? LayoutContent;
		public override bool PrefersStatusBarHidden() => true;
		public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;
		public override void ViewWillAppear(bool animated)
		{
			base.ViewWillAppear(animated);
			SetNeedsStatusBarAppearanceUpdate();
		}
		public override void ViewDidLayoutSubviews()
		{
			base.ViewDidLayoutSubviews();
			LayoutContent?.Invoke();
		}
	}

	void EnsureContentManagementWindow()
	{
		if (contentManagementWindow != null)
			return;

		// SDL owns the visible game window after startup. The launch view is no
		// longer a valid surface or presenter for in-game import management.
		var windows = UIApplication.SharedApplication.ConnectedScenes
			.OfType<UIWindowScene>().SelectMany(connectedScene => connectedScene.Windows).ToArray();
		previousGameWindow = windows.FirstOrDefault(window => window.IsKeyWindow) ?? View?.Window;
		var controller = new ContentManagementController();
		controller.View!.BackgroundColor = UIColor.Black;
		controller.LayoutContent = () =>
		{
			if (contentWizard != null)
				contentWizard.Frame = WizardFrame();
		};
		contentManagementWindow = previousGameWindow?.WindowScene is { } scene
			? new UIWindow(scene) : new UIWindow(UIScreen.MainScreen.Bounds);
		contentManagementWindow.RootViewController = controller;
		contentManagementWindow.WindowLevel = (previousGameWindow?.WindowLevel ?? UIWindowLevel.Normal) + 1;
		contentManagementWindow.MakeKeyAndVisible();
	}

	public override bool PrefersStatusBarHidden() => true;

	public override UIInterfaceOrientation PreferredInterfaceOrientationForPresentation()
		=> UIInterfaceOrientation.LandscapeRight;

	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations()
		=> UIInterfaceOrientationMask.Landscape;

	readonly UILabel status = new UILabel
    {
        TextColor = UIColor.White,
        TextAlignment = UITextAlignment.Center,
        Lines = 0
    };

	public ViewController(IosNativeStrings strings)
	{
		this.strings = strings ?? throw new ArgumentNullException(nameof(strings));
		status.Text = strings.Running;
	}

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.Black;
        status.Frame = new CGRect(24, 24, View.Bounds.Width - 48, 80);
        status.AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleBottomMargin;
        View.AddSubview(status);
    }

	public override void ViewDidAppear(bool animated)
	{
		base.ViewDidAppear(animated);

		if (OperatingSystem.IsIOSVersionAtLeast(16))
		{
			SetNeedsUpdateOfSupportedInterfaceOrientations();

			if (View?.Window?.WindowScene is not UIWindowScene scene)
				return;

			var preferences = new UIWindowSceneGeometryPreferencesIOS(UIInterfaceOrientationMask.Landscape);
			scene.RequestGeometryUpdate(preferences, error =>
				Console.WriteLine($"OpenRA landscape request failed: {error.LocalizedDescription}"));
		}
	}

	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews();
		if (View != null)
		{
			var bounds = View.Bounds;
			var insets = View.SafeAreaInsets;
			IosScreenMetrics.Publish(
				new OpenRA.Primitives.Size(
					Math.Max(1, (int)Math.Round(bounds.Width)),
					Math.Max(1, (int)Math.Round(bounds.Height))),
				new IosSafeAreaInsets(insets.Left, insets.Top, insets.Right, insets.Bottom),
				respectSafeArea: UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone);
		}

		if (contentWizard != null)
			contentWizard.Frame = WizardFrame();

		TryStartInLandscape();
	}

	CGRect WizardFrame()
	{
		var host = ContentManagementPresenter.View!;
		return host.Bounds;
	}

	public void StartInLandscape(Action start)
	{
		startWhenLandscape = start;
		TryStartInLandscape();
	}

	void TryStartInLandscape()
	{
		if (didStart || startWhenLandscape == null || View == null || View.Bounds.Width <= View.Bounds.Height)
			return;

		didStart = true;
		var start = startWhenLandscape;
		startWhenLandscape = null;
		BeginInvokeOnMainThread(start);
	}

	public void ShowContentImportWizard(
		IosContentWizardModel model,
		Action chooseFiles,
		Action showContentDetails,
		Action showLicense,
		Action showAcknowledgements,
		Action continueGame,
		bool managementMode = false,
		Action? tryDemo = null,
		Action? launchDemo = null,
		Action? chooseMaps = null,
		Action? showMapReport = null,
		Action? computerImport = null,
		Action? exportDiagnostics = null, Func<string?, Task>? switchVersion = null, Action? importRepublicFromComputer = null, Action? chooseSaves = null)
	{
		if (managementMode)
			EnsureContentManagementWindow();
		contentWizard?.RemoveFromSuperview();
		status.Hidden = true;

		contentWizard = new IosContentWizardView(
			model,
			strings,
			BundleDisplayVersion(),
			chooseFiles,
			showContentDetails,
			showLicense,
			showAcknowledgements,
			continueGame,
			managementMode,
			tryDemo,
			launchDemo,
			chooseMaps,
			showMapReport,
			computerImport,
			exportDiagnostics,
			switchVersion,
			importRepublicFromComputer,
			chooseSaves: chooseSaves);
		contentWizard.Frame = WizardFrame();
		contentWizard.AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
		ContentManagementPresenter.View!.AddSubview(contentWizard);
	}

	internal void SelectImporterPage(int page) => (contentWizard as IosContentWizardView)?.NavigateTo(page);

	internal bool IsContentImportVisible => contentWizard?.Window != null && !contentWizard.Hidden;

	public void HideContentImportWizard()
	{
		contentWizard?.RemoveFromSuperview();
		contentWizard = null;
		status.Hidden = true;
		if (contentManagementWindow != null)
		{
			contentManagementWindow.Hidden = true;
			contentManagementWindow.Dispose();
			contentManagementWindow = null;
			previousGameWindow?.MakeKeyAndVisible();
			previousGameWindow = null;
		}
		View?.SetNeedsLayout();
	}

	public void UpdateImportProgress(long copied, long total)
		=> (contentWizard as IosContentWizardView)?.UpdateImportProgress(copied, total);

	public void UpdateImportPhase(string phase)
		=> (contentWizard as IosContentWizardView)?.UpdateImportPhase(phase);

	void ShowGameLaunchCover()
	{
		if (gameLaunchCover != null || View?.Window?.WindowScene is not { } scene)
			return;

		// Do not initialize engine paths here. The app delegate supplies both
		// roots later when it starts SDL, after the native handoff.
		var bundlePath = NSBundle.MainBundle.ResourcePath;
		if (string.IsNullOrEmpty(bundlePath))
			return;
		string posterName;
		try
		{
			var names = IosLaunchPreflight.LaunchPosters(bundlePath);
			var supportPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OpenRA");
			posterName = BrandSplashLoadScreen.SelectStartupPoster(names, supportPath, Random.Shared.Next);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or YamlException or InvalidDataException)
		{
			// StartGame performs the full preflight and presents its diagnostics.
			return;
		}

		using var image = IosNativeArtwork.Load(Path.Combine(bundlePath, IosLaunchPreflight.BundlePosterPath(posterName)));
		if (image == null)
			return;

		// SDL creates a new key window during initialization. Keep the loading
		// surface visible above it without taking key-window ownership.
		var controller = new ContentManagementController();
		var cover = new UIWindow(scene)
		{
			RootViewController = controller,
			WindowLevel = UIWindowLevel.Normal + 1,
		};
		var surface = controller.View!;
		var loading = new IosGameLaunchLoadingView(strings.LoadingGame, IosImporterArtwork.Tactical, image)
		{
			Frame = surface.Bounds,
			AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
		};
		surface.AddSubview(loading);
		controller.LayoutContent = () => loading.Frame = surface.Bounds;
		BrandSplashLoadScreen.ImportProgressChanged += loading.UpdateImportProgress;
		gameLaunchCover = cover;
		cover.Hidden = false;
		controller.LayoutContent();
		surface.LayoutIfNeeded();
		BrandSplashLoadScreen.NativeLaunchPoster = posterName;
		Console.WriteLine($"iOS launch poster: {posterName}");
	}

	internal void DismissGameLaunchCover(bool rendered = false)
	{
		if (rendered && launchRequestedAt != 0)
		{
			var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(launchRequestedAt);
			var message = $"iOS enter-game to first engine frame: {elapsed.TotalMilliseconds:F0} ms.";
			Console.WriteLine(message);
			Log.Write("graphics", message);
		}
		launchRequestedAt = 0;
		if (gameLaunchCover is not { } cover)
			return;

		gameLaunchCover = null;
		cover.Hidden = true;
		BrandSplashLoadScreen.NativeLaunchPoster = null;
		if (cover.RootViewController is ContentManagementController controller)
			controller.LayoutContent = null;
		if (cover.RootViewController?.View?.Subviews.OfType<IosGameLaunchLoadingView>().FirstOrDefault() is { } loading)
		{
			BrandSplashLoadScreen.ImportProgressChanged -= loading.UpdateImportProgress;
			loading.RemoveFromSuperview();
			loading.Dispose();
		}
		cover.RootViewController = null;
		cover.Dispose();
	}

	public void BeginGameLaunch(Action startGame)
	{
		if (startGame == null)
			throw new ArgumentNullException(nameof(startGame));
		launchRequestedAt = System.Diagnostics.Stopwatch.GetTimestamp();

		void CompleteNativeHandoff()
		{
			ShowGameLaunchCover();
			contentWizard?.RemoveFromSuperview();
			contentWizard = null;
			status.Hidden = true;
			View!.SetNeedsLayout();
			View.LayoutIfNeeded();
			CATransaction.Flush();
			BeginInvokeOnMainThread(startGame);
		}

		// A document picker or notice may still be completing its dismissal when the
		// user enters the game. SDL must not replace UIKit's presentation while that
		// transition is in flight, otherwise the renderer can remain behind the
		// launch wallpaper even though audio and hit testing are already active.
		if (PresentedViewController != null)
			DismissViewController(true, CompleteNativeHandoff);
		else
			CompleteNativeHandoff();
	}

	static string BundleDisplayVersion()
	{
		return IosProductVersion.DisplayVersion;
	}

	public void OpenOfficialWebsite()
		=> OpenExternalUrl(
			OfficialWebsiteUrl,
			"The official NUKE HOUR website could not be opened.");

	public void OpenRecommendedProject(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
			uri.Host != "nukehour.com" || uri.AbsolutePath != "/project.html")
			return;
		var target = new NSUrl(url);
		OpenExternalUrl(target, "The NUKE HOUR project page could not be opened.");
	}

	public void OpenSupportPage()
		=> OpenExternalUrl(SupportPageUrl,
			"The official NUKE HOUR support page could not be opened.");

	public void OpenSupportersPage()
		=> OpenExternalUrl(SupportersPageUrl,
			"The official NUKE HOUR supporters page could not be opened.");

	public void ShowAcknowledgements()
	{
		var acknowledgements = new IosAcknowledgementsViewController(
			strings, OpenSupportPage, OpenSupportersPage)
		{
			ModalPresentationStyle = UIModalPresentationStyle.OverFullScreen,
			ModalTransitionStyle = UIModalTransitionStyle.CrossDissolve,
		};
		PresentNativeOverlay(acknowledgements);
	}

	void PresentNativeOverlay(UIViewController overlay)
	{
		// The SDL surface and document pickers can temporarily change which
		// controller is visible. Always present from the live top-most controller
		// instead of assuming this launch controller is still the presenter.
		var presenter = contentManagementWindow?.RootViewController ?? View?.Window?.RootViewController ?? this;
		while (presenter.PresentedViewController is { } presented && !presented.IsBeingDismissed)
		{
			if (presented is IosAcknowledgementsViewController)
				return;

			presenter = presented;
		}

		presenter.PresentViewController(overlay, true, null);
	}

	void OpenExternalUrl(NSUrl url, string failureMessage)
	{
		BeginInvokeOnMainThread(() =>
			UIApplication.SharedApplication.OpenUrl(
				url,
				new UIApplicationOpenUrlOptions(),
				success =>
				{
					if (!success)
						Console.Error.WriteLine(failureMessage);
				}));
	}

	internal void ShowFailure(IosFailureReport report)
	{
		DismissGameLaunchCover();
		contentWizard?.RemoveFromSuperview();
		contentWizard = null;
		status.Hidden = true;
		// Present above SDL's window; its GL surface may already be unusable.
		EnsureContentManagementWindow();
		var presenter = ContentManagementPresenter;
		var surface = new IosFailureView(report, strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese), presenter,
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OpenRA", "Diagnostics", "Failures"));
		surface.Frame = presenter.View!.Bounds;
		surface.AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight;
		presenter.View.AddSubview(surface);
		presenter.View.BringSubviewToFront(surface);
	}
}
