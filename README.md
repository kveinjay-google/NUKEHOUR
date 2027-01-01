# NUKE HOUR · iOS 1.0 (235) 发行源码

标准版和 Deluxe CE 来自同一 PublicClean 构建记录。此处包括共同引擎、iOS 宿主、规则、运行时文本、构建与检查工具。两版在导出时另行确定应用身份、显示名称及模式限制。这里沿用标准版的示例身份和限制，保留原有版本策略。未收录发行证书、私有发布配置、豪华版专有身份、商用素材和任何二进制资源。

## 先核对完整性

在未改动的检出目录下用 Python 3.11 或更新版本运行 `python3 -I -B check_source.py`。可在命令末尾追加从独立审计记录取得的校验清单 SHA-256。程序只核对本目录的内容和版本，不访问网络或执行游戏。独立回读前请先从可信渠道核对检查程序及清单摘要。文件路径、输入来源、适配前摘要和运行时文本映射记录在 `SOURCE-ORIGIN.json`。清单 `SOURCE-SHA256.txt` 覆盖其余全部文件。

## 复核入口

- 导入流程在 `OpenRA.Mods.RA2/Content/RetailContentImporter.cs`、`RetailZipImport.cs` 及 `ios/OpenRA.iOS/IosLaunchPreflight.cs`。游戏资源须由玩家从合法持有的原版副本导入。
- 存档定位与载入预检在 `engine/OpenRA.Game/Network/SaveDirectory.cs` 和 `LocalSavePreflight.cs`。一并核对 `GameSavePackage.cs`、`engine/OpenRA.Game/Saves` 中的快照编解码、`engine/OpenRA.Mods.Common/Saves` 及 `Widgets/Logic/GameSaveBrowserLogic.cs`。保留兼容性检查和历史基线。
- 界面入口为 `OpenRA.Mods.RA2/Widgets/SovietHomeWidget.cs` 和 `SovietHomeButtonWidget.cs`，公共绘制在 `engine/OpenRA.Mods.Common/Widgets/SovietFrontEnd.cs`。字标按原图坐标 1008 分开，增加 112 个原图单位的词间距，再等比缩放。新增图像仅保留必要的资源引用和摘要。
- `ios/OpenRA.iOS/OpenRA.iOS.csproj` 是入口。复核 `packaging/ios-version.props`、`packaging/ios-native-metal.targets`、`build/OpenRA.AotRegistry.Generator`、`ios/scripts` 及 `packaging/build_ios_sdl_metal.py`、`packaging/build_native_metal.py`。保留 PublicClean 资源检查与发布回归检查。

## 依赖与限制

需要 macOS、对应 Xcode 和 Metal 工具链、net10.0-ios27.2 工作负载、.NET 8 SDK、CMake、Python、Pillow、各项目声明的 NuGet 依赖，以及 SDL 2.30.10、FreeType 等上游原生依赖。静态库、图标、字体、纹理、音视频及个人签名均需另行合法准备。资源清单中 389 项运行时文本已逐路径核对，另有 2,353 项其他资源和一个 65 文件目录仅提供校验信息。请保留原始校验机制。这份源码未独立完成全量构建及真机验收。原生依赖的准确来源、未收录材料的可获得性和两版完整差异仍需核对。

以 GPL 第 3 版及各文件注明的适用许可为准。查阅 `LICENSE`、`engine/COPYING`、`engine/AUTHORS`、`mods/ra2/AUTHORS`、`ios/OpenRA.iOS/licenses` 和各组件署名。资源元数据本身不授予再分发权。本项目独立开发，与 Electronic Arts 无隶属关系，未获其背书。

## 构建与验证

使用 `prepare_source.py` 核验输入并在单独目录准备构建副本。命令及缺失材料详见 [构建与依赖](BUILDING.md) 和 [直接依赖清单](BUILD-INPUTS.json)。
