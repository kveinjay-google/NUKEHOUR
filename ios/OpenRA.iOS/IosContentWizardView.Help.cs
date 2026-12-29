using UIKit;

namespace OpenRA.iOS;

sealed partial class IosContentWizardView
{
	int helpSection;

	void OpenImportGuide() { helpSection = 0; ShowPage(2); }

	void Help()
	{
		Text(T("使用指南", "User Guide"), true);
		var import = Action(T("导入游戏 · 4 步", "Import Game · 4 Steps"), () => { helpSection = 0; ShowPage(2); }, "folder", helpSection == 0);
		var touch = Action(T("双指触控操作", "Touch Controls"), () => { helpSection = 1; ShowPage(2); }, "hand.draw", helpSection == 1);
		import.AccessibilityIdentifier = "guide-import-tab";
		touch.AccessibilityIdentifier = "guide-touch-tab";
		Row(import, touch);
		Separator();
		if (helpSection == 0) ImportGuide(); else TouchGuide();
	}

	void GuideItem(string zhTitle, string enTitle, string zhBody, string enBody)
	{
		Text(T(zhTitle, enTitle), true);
		Text(T(zhBody, enBody));
		Separator();
	}

	void ImportGuide()
	{
		Text(T("需要的是：在电脑上完成安装的《尤里的复仇》完整游戏目录。", "You need the complete Yuri’s Revenge game directory, already installed on a computer."), true, UIColor.FromRGB(237, 196, 126));
		Text(T("可以导入完整文件夹或 ZIP。不能导入 RAR，也不能直接导入安装程序。", "Import the complete folder or a ZIP archive. RAR archives and installers cannot be imported."));
		Text(T("分享存档会生成包含原地图的 .orasav.zip。在资源管理中选择该文件即可一起导入存档和地图；旧的 .orasav 仍可单独导入，但需要已有对应地图。", "Sharing a save creates an .orasav.zip containing its exact map. Select it in Resources to import both. Older .orasav files can also be imported and require the matching map."));
		GuideItem("01  在电脑上安装游戏", "01  Install the game on a computer",
			"先在电脑上完成《红色警戒 2》和《尤里的复仇》的安装，确认游戏可以正常运行。找到安装后的游戏根目录，保留其中的全部文件和子文件夹。不要选下载目录中的安装包、快捷方式或单个启动程序。",
			"Finish installing Red Alert 2 and Yuri’s Revenge on your computer and check that the game runs. Locate the installed game’s root folder and keep all its files and subfolders. Do not select a downloaded setup package, shortcut or single executable.");
		GuideItem("02  准备完整文件夹或 ZIP", "02  Prepare the complete folder or ZIP",
			"文件夹方式：直接保留完整安装目录。ZIP 方式：将这个完整目录压缩为普通 ZIP，保留内部目录结构，不加密、不分卷。若拿到的是 RAR，请先在电脑上解压；如果解压后仍是安装程序，必须先安装，再选择安装后的目录。把 .rar 改名为 .zip 没有用。",
			"Folder: keep the entire installed directory. ZIP: compress that directory as a standard ZIP with its subfolders intact, without a password or split volumes. Extract RAR on your computer first. If it contains an installer, run the installation there and use the resulting game folder. Renaming .rar to .zip does not convert it.");
		GuideItem("03  在启动器中导入", "03  Import in the launcher",
			"将完整文件夹或 ZIP 传到 iPhone / iPad 的“文件”App；云盘文件请先下载到本机。打开启动器 → 资源管理 → 选择游戏文件，再选择文件夹或 ZIP。也可点“从电脑导入”，让电脑和设备连接同一局域网，按页面地址和提示上传。传输期间保持 App 在前台。",
			"Transfer the complete folder or ZIP to Files on your iPhone / iPad. Download cloud files locally first. Open Launcher → Resources → Choose Game Files, then select the folder or ZIP. Alternatively choose Import from Computer, connect both devices to the same local network and follow the displayed address and upload instructions. Keep the app in the foreground during transfer.");
		GuideItem("04  等待检查，再进入游戏", "04  Wait for validation, then play",
			"等待复制、解压和资源检查完成。到“资源管理”确认基础游戏与尤里的复仇资源已导入，然后回首页点“进入游戏”。若提示缺失，请重新核对电脑上的完整安装目录；不要只补一个 EXE。地图可在“地图管理”单独导入，Mod 请使用资源管理中的“Mod 管理”。",
			"Wait for copying, extraction and validation to finish. In Resources, check that both the base game and Yuri’s Revenge resources are imported, then return Home and choose Enter Game. If files are missing, recheck the complete installed directory on your computer; copying an EXE will not fix it. Extra maps belong in Maps, and mods in Resources → Manage Mods.");
		GuideItem("容易选错的内容", "Common mistakes",
			"✓ 已安装好的完整目录，或由它制作的 ZIP。\n✕ RAR、分卷压缩包、加密压缩包。\n✕ setup.exe、安装向导、MSI、光盘镜像、单个游戏 EXE。\n✕ 只有地图、Mod 或少数 MIX 文件的目录。\nra2.mix、language.mix、ra2md.mix、langmd.mix 可帮助辨认目录，但这不是完整清单，不要只复制这四个文件。",
			"✓ The complete installed folder, or a ZIP made from it.\n✕ RAR, split or encrypted archives.\n✕ setup.exe, installation wizards, MSI, disc images or a single game EXE.\n✕ A folder containing only maps, a mod or a few MIX files.\nra2.mix, language.mix, ra2md.mix and langmd.mix help identify the folder, but are not a complete checklist. Do not copy only these four files.");
		Text(T("导入失败时，在“诊断”中导出一份完整诊断包，连同导入文件名一起反馈。", "If import fails, export one full diagnostic package from Diagnostics and include the input file’s name when reporting the problem."));
		Row(Action(T("前往资源管理", "Open Resources"), () => ShowPage(0), "folder.fill", true),
			Action(T("查看诊断", "Diagnostics"), () => ShowPage(5), "doc.text.magnifyingglass"));
	}

	void TouchGuide()
	{
		Text(T("左手移动视野，右手选择和下令", "Move the view with one hand; select and command with the other"), true);
		Text(T("以下按默认经典操作说明。最多使用两根手指即可完成这些操作，不需要一直同时按住。摇杆移动的是镜头，不是部队；下令前先选中自己的单位。", "These instructions use the default Classic controls. Use at most two fingers; they do not need to stay down together. The joystick moves the camera, not your units. Select your units before giving orders."));
		GuideItem("1  战场上的基本手势", "1  Battlefield gestures",
			"轻点：选择单位或建筑；选中部队后，点地面移动，点敌人攻击，点可交互目标执行相应动作。\n单指拖动：拉出选框，框选部队。\n双击己方单位：选择屏幕内的同类单位。\n单指按住约半秒再松开：向该位置强制攻击，须先选中能攻击的单位。\n双指快速轻点：取消当前操作或取消选择；不要长按。\n双指同向拖动：平移镜头。\n双指张开／捏合：放大／缩小战场。手势开始后，先全部抬起，再切换另一种手势。",
			"Tap: select a unit or building. With units selected, tap ground to move, an enemy to attack or an interactive target to perform its available action.\nOne-finger drag: draw a selection box around units.\nDouble-tap a friendly unit: select its type on screen.\nHold one finger for about half a second, then release: force-attack that location with selected attacking units.\nQuick two-finger tap: cancel the current action or selection; do not hold.\nDrag two fingers together: pan the camera.\nSpread / pinch two fingers: zoom in / out. Lift both fingers before changing gesture type.");
		GuideItem("2  摇杆、地图与常用动作", "2  Joystick, radar and quick actions",
			"左手拖动摇杆移动镜头，同时可用另一根手指在战场选择、下令或点按钮。松开摇杆即停止移动视野。\n部署：选中支持部署的单位，再点“部署”，如展开基地车；是否可用取决于单位及地形。\n选同类：先选择单位，再点“选同类”；反复使用可扩大选择范围。\n强制攻击：先点对应动作按钮，再点目标。\n小地图：雷达可用时，点按／拖动可定位视野；默认经典模式下，有部队选中时也可能向该位置下令，仅查看地图请先取消选择。",
			"Drag the joystick to pan while your other finger selects, commands or taps controls. Release it to stop panning.\nDeploy: select a deployable unit, then tap Deploy, for example to unpack an MCV. Availability depends on the unit and terrain.\nSelect type: select a unit first, then tap Select Type; repeat to expand the selection.\nForce attack: tap the action, then its target.\nRadar: when available, tap / drag to locate the view. Classic controls can also issue orders there when units are selected; deselect first if you only want to look.");
		GuideItem("3  生产与放置建筑", "3  Production and building placement",
			"点建造栏分类，再点图标开始生产。建筑完成后，再点它的图标进入放置模式，点合法位置放下；红色位置不可放置。双指轻点可退出放置，已完成的建筑会保留。\n在建造栏内上下滑动：翻看项目。栏内双指捏合／张开：切换建造栏列数；不会缩放战场。\n长按正在生产的图标：取消该项目的一次排队。建造栏的取消按钮用于取消当前生产项目；快捷动作“取消建造”会退出放置，或清空当前分类的生产队列，请注意区别。\n×5：切换单次／五个批量生产；开启后再次点图标才按批量下单。",
			"Tap a production category, then an icon to start production. When a building is ready, tap its icon again and tap a valid location to place it; red locations are invalid. A two-finger tap exits placement and keeps the completed building.\nSwipe within the production panel to browse items. Pinch / spread inside it to change its column count, rather than zooming the battlefield.\nHold a queued icon to cancel one item. The production panel’s cancel control cancels the current item; the separate Cancel Build action exits placement or clears the selected category’s queue.\n×5 toggles single / five-item batches; subsequent production taps use the selected batch size.");
		GuideItem("4  用按钮建立与调用编队", "4  Create and recall control groups",
			"先选中部队 → 点亮 Ctrl → 点编队数字 1–5，建立或覆盖该编队 → 再点 Ctrl 关闭。之后轻点数字选择该编队，双击数字选择并将视野移到该编队。\n没有开启 Ctrl 时，空编队按钮不会自动编组。Ctrl 是保持开关，不需要一直按住；用完请关闭，避免后续点击仍带强制操作。\n“移出编队”将所选单位从原编队移除；“全选”先选择屏幕内部队，再次使用可扩大到全图。",
			"Select units → enable Ctrl → tap group 1–5 to create or replace that group → turn Ctrl off. Tap a saved group to select it; double-tap it to select and center the view.\nAn empty group does not create itself without Ctrl. Ctrl stays on until toggled off; you do not need to hold it. Turn it off afterward to avoid modifying later actions.\nRemove from Group removes selected units from their groups. Select All first selects units on screen; repeat to extend the selection across the map.");
		GuideItem("5  作战命令与连续下令", "5  Combat and queued orders",
			"攻击移动：点按钮，再点目的地，部队沿路迎击敌人。\n强制移动：点按钮，再点位置，按单位能力执行移动／碾压等动作。\n守卫：点按钮，再点要保护的目标。\n停止：立即停止所选部队当前命令。\n散开：让所选单位分散。\n连续命令：开启后依次点多个目的地或目标，按顺序排队；再次点按钮退出连续命令模式。\n交战姿态：主动攻击、守卫、还击、停火，分别控制自动追击和开火行为；并非所有单位都支持全部姿态。",
			"Attack Move: tap the action, then a destination to engage enemies along the way.\nForce Move: tap the action, then a location for movement / crushing as supported by the unit.\nGuard: tap the action, then the target to protect.\nStop: halt the selected units’ current orders.\nScatter: spread selected units out.\nQueue Orders: enable it, then tap destinations or targets in sequence; tap the action again to leave queue mode.\nStances: Attack Anything, Defend, Return Fire and Hold Fire control automatic engagement and pursuit. Not every unit supports every stance.");
		GuideItem("6  基地管理与其他功能", "6  Base management and utilities",
			"出售／维修：点对应按钮，再点自己的建筑；用双指轻点退出模式。自动维修为独立开关，按规则持续修理可维修建筑并消耗资金。\n信标：点按钮，再点地图位置，向队友标记地点。\n购买箱子：规则允许且资金足够时购买；×5 开启时也会批量购买。\n回基地／定位所选／上次事件／切换矿车：跳转到相应目标或位置。\n取消选择：清除当前选中部队。返回（Esc）：退出当前模式或关闭相应窗口。\n菜单、暂停、存档、设置和聊天：轻点相应界面按钮；是否可用由单人／联机模式决定。",
			"Sell / Repair: tap the action, then one of your buildings; use a two-finger tap to leave the mode. Auto Repair is a separate toggle that repairs eligible buildings over time and spends credits.\nBeacon: tap the action, then a map location to mark it for teammates.\nBuy Crate: purchase when rules and credits allow; ×5 also applies to crate purchases.\nCycle Base / Center Selection / Last Event / Cycle Harvesters: locate the corresponding units or position.\nDeselect clears the selection. Escape leaves the current mode or closes the applicable window.\nTap the relevant buttons for the menu, pause, saves, settings and chat; availability depends on single-player or multiplayer mode.");
		GuideItem("7  找不到按钮或想调整位置", "7  Find and customize controls",
			"展开快捷栏可查看更多动作。使用控件编辑入口或长按快捷动作按钮进入编辑模式，可调整显示项目，并拖动按钮、摇杆的位置；完成后退出编辑模式再操作游戏。也可到设置中的触控操作页面调整。灰色按钮表示当前未选中合适单位、条件不满足或该模式不可用。\n本页按默认经典左键下令说明。如果改为其他鼠标操作模式，双指轻点对应右键，单指轻点对应左键，下令／取消会按所选模式变化。外接鼠标、键盘仍可与触控交替使用。",
			"Expand the shortcut bar for more actions. Use the control editor or hold a shortcut action to enter edit mode, choose visible actions and drag controls or the joystick to new positions. Exit edit mode before playing. Touch settings also provide customization. Grey buttons indicate an unsuitable selection, unmet conditions or an unavailable mode.\nThis guide assumes default Classic left-click orders. If you change mouse style, one-finger taps represent left-click and two-finger taps right-click; order / cancel behavior follows that setting. You can also alternate touch with an external mouse and keyboard.");
		Text(T("练习一遍：框选部队 → 点地面移动 → 左手摇杆移动视野、右手点敌人攻击 → 双指捏合缩放 → 取消选择。", "Try it: box-select units → tap ground to move → pan with the joystick while tapping an enemy with your other hand → pinch to zoom → deselect."));
	}
}
