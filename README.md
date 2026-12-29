# NUKE HOUR · iOS 1.0（232）标准版源码

这份快照提供 iPhone 和 iPad 标准版的引擎、游戏规则、iOS 宿主、Metal 渲染、原生接口与构建工具。可用它检查存档兼容性、阅读实现或继续开发。部分非代码资源与原生依赖需另行准备。仅靠本目录不能生成完整的 TestFlight 安装包。

## 核对源码

在未改动的检出目录中，用 Python 3.11 或更新版本运行以下命令。校验是离线的，请在恢复依赖前完成。

~~~sh
python3 -B check_source.py
~~~

校验器核对文件集合、SHA-256、iOS 版本、标准版配置、许可文本和 389 项运行时文本。SOURCE-SHA256.txt 包含除自身外的全部发布文件。清单可检测文件差异，发行身份应另行核对所使用的仓库提交。

SOURCE-ORIGIN.json 记录每个源文件的出处、变更前摘要和发行证据摘要。ios-build 表示按 232 构建输入核验。ios-runtime-manifest 表示按 232 应用资源清单及共享代码归档核验。mac-public-supplement 表示复用 macOS 1.0.25 已公开的许可、来源记录及可移植校验工具。两个平台共享的文件按相同路径和相同字节计数。iOS 版本由 packaging/ios-version.props 指定，桌面版的版本记录供共享工具读取。

## 实现与构建入口

* ios/OpenRA.iOS/OpenRA.iOS.csproj 是应用入口，目标框架为 net10.0-ios27.2，默认部署目标为 iOS 15。需要 macOS、相应的 Xcode、Metal 工具链、.NET iOS 工作负载、.NET 8 SDK、Python、Pillow、CMake 和各项目声明的 NuGet 依赖。
* ios/OpenRA.Platforms.iOS 与 ios/SDL2-CS 提供平台适配。engine 和 OpenRA.Mods.RA2 下有引擎与模组实现。build/OpenRA.AotRegistry.Generator 用于生成 AOT 注册表。存档结构和历史基线位于 engine/OpenRA.Mods.Common/Saves 与 packaging/save-snapshot-baselines。
* 原生部分包含 UIKit 补丁、Metal 源码、MetricKit 和菜单视频实现。SDL 2.30.10 与 FreeType 2.13.3 的上游源码、静态库和设备工具链需自行准备。可参考 packaging/build_ios_sdl_metal.py、packaging/ios-native-metal.targets、ios/scripts/build-platform-stubs.sh 和 ios/scripts/build-ios14-native.sh。最后一个脚本用于旧部署目标，使用前应核对实际目标系统。
* 项目保留 PublicClean 和标准版功能限制，应用标识与限制判断同步使用示例值，个人测试入口保持关闭。开发者需自行配置应用标识、签名和设备权限，保持版本策略一致。两个原生构建工具改为接受绝对输出目录。发布清单仅保留已批准的条目和必要的来源字段。

## 未包含的材料

应用图标、字体、界面图片、模型、音视频、演示包等二进制数据未附带。资源清单中 2,342 项非文本文件和另一个 65 文件资源目录只提供核对信息。还需准备图标目录对应的图片、原生依赖及生成产物。未验证从这份纯文本快照完整重建或签名应用。项目中的资源校验会拒绝缺失或不匹配的输入，请保留这些检查。

## 许可与署名

请查阅 LICENSE、engine/COPYING、engine/AUTHORS、mods/ra2/AUTHORS、ios/OpenRA.iOS/licenses 和各源文件的版权声明。适用 GNU GPL 第 3 版的修改按相应许可提供。字体、SDL、表情、生成素材和其他第三方内容各有许可。清单中的路径与摘要不授予素材再分发权。项目独立开发，与 Electronic Arts 无隶属关系，未获其背书。所需原版游戏内容由用户从合法持有的副本导入。
