# NUKE HOUR iOS 1.0 (235) 构建与依赖

这份源码供复核和适配。当前未做独立完整重建。按下列顺序区分已收录实现、可自行恢复的通用依赖和另需授权的发布材料。先在未改动目录运行 `python3 -I -B check_source.py`，再在单独工作副本中恢复依赖。不要移除现有的资源、存档、授权、签名或联机检查。

## 工具和工程

1. 准备 macOS、相应 Xcode、iOS SDK 与 Metal 工具、.NET 10 iOS 工作负载、.NET 8 SDK、CMake、Python 3.11 或更新版本及 Pillow。iOS 宿主和平台层使用 `net10.0-ios27.2`，默认部署目标 iOS 15.0，设备构建使用 `ios-arm64`。引擎通过 `engine/Directory.Build.props` 选择目标框架，普通 .NET 构建为 `net6.0`，Mono 路径为 `netstandard2.1`。SDL 绑定为 `netstandard2.0`，AOT 注册表生成器和存档结构检查项目均为 `net8.0`。准备各自的目标框架引用包。
2. `BUILD-INPUTS.json` 列出 10 个工程的引用、托管依赖的声明位置和条件、原生库、编译器版本与登记摘要。23 项为去重后的直接声明，包含条件依赖、分析器和辅助工程。应按对应工程及环境恢复 NuGet 依赖。这里没有完整传递依赖锁定表。
3. 存档兼容需要留意共享引擎的编译器。共享构建记录使用 .NET SDK 8.0.423 的 `Roslyn/bincore/csc.dll`，其 SHA-256 在清单中。隔离的共享编译器目录中需要名为 `csc` 的启动程序，使用该 SDK 的编译器并原样转发参数。将 `NukeHourSharedCompilerPath` 指向此目录。iOS 宿主仍由其匹配的工作负载编译。不要把同一源码能编译等同于存档读写已兼容。
4. 工程入口为 `ios/OpenRA.iOS/OpenRA.iOS.csproj`。已有 `PublicClean` 默认开启，项目使用示例应用标识和标准版限制。保留 `Release`、`Rebuild`、`ios-arm64` 及隔离的引擎和中间输出目录。原流程使用单个 MSBuild 作业，禁用节点复用和共享编译。先恢复依赖，再执行构建。不要在证据或共享工作目录内直接重建。签名配置只在个人开发环境提供。

## 原生输入

- 以合法取得的 SDL 2.30.10 原始源码配合 `packaging/build_ios_sdl_metal.py` 及 `ios/OpenRA.iOS/native/patches` 下 7 份 UIKit 补丁准备 SDL。另需 FreeType 原生库。旧兼容脚本列出 FreeType 2.13.3，这个版本线索本身不能证明发行静态库的上游修订。
- `NukeHourIosNativeRoot` 下的 `ios-arm64` 需具备 `libSDL2.a`、`libfreetype.a` 与 `libOpenRAMetricKit.a`。MetricKit 源码位于 `ios/OpenRA.iOS/native/metric-kit/OpenRAMetricKit.m`。`ios/scripts/build-ios14-native.sh` 是单独的旧兼容目标，不能直接用作默认 iOS 15 原生库方案。核对架构、SDK、最低部署目标与源码版本。
- 平台桩和菜单视频由 `ios/scripts/build-platform-stubs.sh`、`ios/OpenRA.iOS/native/build-menu-video.sh` 及相应 C 和 Objective-C 文件构建。Metal 使用 `packaging/ios-native-metal.targets` 与 `packaging/build_native_metal.py`。AOT 对象注册表由 `build/OpenRA.AotRegistry.Generator` 从新编译的引擎和模组程序集生成。生成物及第三方静态库均未附带。

## 资源、验证和版别

- 仍需合法取得匹配的资源，包括 Demo 包、资源索引、应用图标、字体、图像、音视频及资源清单中的非文本输入。资源引用和摘要不构成再分发授权。原版游戏由用户从合法持有的副本导入。不要以任意同名文件替代已审核资源。
- 生产流程先核对源输入变化和运行时回归，再用同一共享候选导出两版。两版已知的导出元数据差异为应用标识、包名称、显示名称与受限模式。每版还使用自己的分发资料。这里保留共有实现和标准版默认行为，不提供生产身份或高级版启用配置。两份最终 IPA 未在本次复核中逐文件比较。
- 可复核引擎和模组的联机兼容校验、资源依赖、Metal、AOT 身份、发布回归与存档兼容工具。四份历史存档结构基线列在清单中。仅 Android 包检查分支另依赖 Android 程序集辅助工具，该分支不属于 iOS 验收。
- 本目录提供独立的输入准备工具与本地构建命令。原始内部构建调度、生产签名与导出包装程序、完整回归测试工程、上游原生依赖包及部分构建数据未附，见 `BUILD-INPUTS.json` 的 `omittedInputs`。此文档列出这些缺口，尚不能证明可以独立复现两个发行包。分发时须另行核对适用 GPL 对应源码、修改和安装所需的脚本、第三方许可及可获得性。
- 两个存档文件通过工程的 C# 默认包含规则进入 OpenRA.Game。它们在本轮存档修复中新建，载入预检与路径处理分别位于 `LocalSavePreflight.cs` 和 `SaveDirectory.cs`。工程级许可与署名见 `LICENSE`、`engine/COPYING`、`engine/AUTHORS` 及 `ios/OpenRA.iOS/licenses`。各文件和第三方组件自身的许可仍适用。

## 从 Git 检出后验证

保持行尾和文件名原样。先从可信渠道核对提交、检查脚本和清单摘要。下文使用 Bash，`INDEX_SHA256` 指可信记录中的 `SOURCE-SHA256.txt` 摘要。检查只忽略根目录下普通的 `.git` 目录或工作树指针文件，拒绝软链接、未登记的文件和空目录。如当前检出目录有其他文件，可以在已核对的仓库根目录将指定提交导入一个新目录。这里假设提交根即源码根，若存放在子目录应指定对应的 Git 树。

```bash
set -euo pipefail
: "${COMMIT:?}" "${INDEX_SHA256:?}" "${WORK_PARENT:?}"
dst=$(mktemp -d "$WORK_PARENT/ios235.XXXXXXXX")
git archive --format=tar "$COMMIT" | tar -xf - -C "$dst"
cd "$dst"
```

纯净检出目录和上述导出目录均可执行下列命令。前两项只需 Python 标准库，不构建、签名或联网。其余三项为工程自带的联机和启动检查。

```bash
set -euo pipefail
python3 -I -B check_source.py "${INDEX_SHA256:?}"
python3 -I -B prepare_source.py "$INDEX_SHA256"
python3 -I -B packaging/nukehour_version.py check-compatibility
python3 -I -B -m unittest discover -s packaging/tests -p test_ios_multiplayer_return_contract.py
python3 -I -B -m unittest discover -s packaging/tests -p test_ios_native_low_memory_startup.py
```

## 准备隔离工作副本

选择独立、容量足够的本机卷，在其上指定已存在的绝对父路径 `WORK_PARENT`。建议使用无空格、无 MSBuild 特殊字符的物理路径。将 `DOTNET8_ROOT` 指向可信的 .NET 8 安装目录，其中应包含 `dotnet` 和 `sdk/8.0.423/Roslyn/bincore/csc.dll`。配置 PATH 让 `dotnet` 选择 iOS 所需的 .NET 10 SDK。每次都用新目录，已有文件不会被覆盖。

```bash
set -euo pipefail
run="${WORK_PARENT:?}/ios235-local"
python3 -I -B prepare_source.py "${INDEX_SHA256:?}" "$run" --dotnet8-root "${DOTNET8_ROOT:?}"
cd "$run/src"
mkdir "$run/tmp" "$run/native" "$run/native/ios-arm64"
export TMPDIR="$run/tmp/" TMP="$run/tmp/" TEMP="$run/tmp/"
export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
export NUKEHOUR_SOURCE_ROOT="$PWD" NUKEHOUR_RANKED_TEST_ROOT="$PWD"
```

工具逐项回读 2,560 个原始交付输入并生成隔离工作区。带 `--dotnet8-root` 时先校验共享编译器摘要，再在源码目录外准备 `shared-compiler/csc`。省略该选项只能得到未配置共享编译器的副本。返回 JSON 的 `commands` 数组列出完整参数，工具不会执行它们。准备完成不代表所有依赖已齐备。不要将返回的本机路径或包装脚本提交到仓库。

## 构建原生依赖

下列命令在同一 Bash 会话、隔离副本根目录执行。`SDL_SRC` 指向已核对的可写 SDL 2.30.10 干净副本，脚本会就地打补丁。`FT_SRC` 指向经许可并核实版本的 FreeType 独立源码。FreeType 示例沿用旧兼容目标的功能选项并将部署目标调整为 15.0，实际版本和选项仍需与目标库复核。

```bash
sdk=$(xcrun --sdk iphoneos --show-sdk-path)
lib="$run/native/ios-arm64"
python3 -B packaging/build_ios_sdl_metal.py --source "${SDL_SRC:?}" --output "$run/sdl" --sdk iphoneos --minimum-os 15.0
python3 -B packaging/audit_ios_sdl_metal.py "$run/sdl/build/libSDL2.a"
cp "$run/sdl/build/libSDL2.a" "$lib/"
cmake -S "${FT_SRC:?}" -B "$run/ft" -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$sdk" \
  -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=15.0 -DCMAKE_BUILD_TYPE=Release \
  -DBUILD_SHARED_LIBS=OFF -DFT_DISABLE_HARFBUZZ=TRUE -DFT_DISABLE_BZIP2=TRUE \
  -DFT_DISABLE_PNG=TRUE -DFT_DISABLE_ZLIB=TRUE -DFT_DISABLE_BROTLI=TRUE
cmake --build "$run/ft" --parallel 2
cp "$run/ft/libfreetype.a" "$lib/"
xcrun clang -target arm64-apple-ios15.0 -isysroot "$sdk" -O2 -fobjc-arc -Werror=unguarded-availability-new \
  -c ios/OpenRA.iOS/native/metric-kit/OpenRAMetricKit.m -o "$run/native/metrickit.o"
xcrun libtool -static -o "$lib/libOpenRAMetricKit.a" "$run/native/metrickit.o"
```

## 本地构建

按工程的 `BundleResource`、`ImageAsset` 引用和 `packaging/ios/public_clean_manifest.json` 补齐已授权资源，在工作副本内配置自有开发身份并保持标准版限制。示例身份不能直接用于正式分发。工程先引用再移除停用的 Large 序列，无需恢复该文件。缺少 Demo、资源索引、图标、非文本资产、测试环境或签名时，应先解决缺口。下列命令要求已获得合法依赖、通过运行时回归和具备本机开发签名。恢复步骤可能访问配置的包源，构建步骤会调用 Apple 本地签名工具。请限制并行度，设置独立超时和日志。

```bash
test -x "$run/shared-compiler/csc"
test -s demo/NukeHourDemo.zip
test -s 'engine/global mix database.dat'
for archive in libSDL2.a libfreetype.a libOpenRAMetricKit.a
do
  test -s "$lib/$archive"
done
common=(-m:1 -nodeReuse:false -p:PublicClean=true -p:RuntimeIdentifier=ios-arm64
        -p:Configuration=Release -p:NukeHourIsolatedBuild=true
        -p:IntermediateOutputPath=obj/isolated/local235/build/
        "-p:BaseOutputPath=$run/app/" "-p:NukeHourEngineOutputPath=$run/engine/"
        "-p:NukeHourSharedCompilerPath=$run/shared-compiler" "-p:NukeHourIosNativeRoot=$run/native"
        -p:UseSharedCompilation=false -p:RunAnalyzers=false)
app=ios/OpenRA.iOS/OpenRA.iOS.csproj
dotnet restore build/OpenRA.AotRegistry.Generator/OpenRA.AotRegistry.Generator.csproj --disable-parallel -m:1 -nodeReuse:false
dotnet restore packaging/tools/save_schema/SaveSchemaAudit.csproj --disable-parallel -m:1 -nodeReuse:false
dotnet restore "$app" --disable-parallel "${common[@]}"
dotnet build "$app" -t:Rebuild -p:BuildIpa=true --no-restore "${common[@]}"
```

保持构建中的存档兼容、资源依赖、许可、触控、联机和 Metal 检查。继续核验存档位置、旧档载入、读写失败提示、独立导入及真机对局。以上公开步骤不包含私有身份或分发自动化。检查器通过仅证明当前文本集合、版本、输入引用及联机标识一致，不能证明已完成编译、可生成两个相同的发行包或已通过客户端验收。
