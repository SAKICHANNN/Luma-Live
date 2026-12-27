# 在本机构建 Windows x64 版

所有命令从仓库根目录运行。构建无需照片、手机或旧安装目录。启动后默认进入简洁模式，使用“选择照片”或拖放导入已另行备份的 OPPO 实况 JPG。请保留原片，先用少量副本确认设备兼容性。

## 检查源码

在 Windows x64 上使用 PowerShell 7.2 或更新版本和 64 位 Python 3.12。

~~~powershell
.\build-windows.ps1 -SourceOnly
~~~

这一步检查 WPF 工程、测试链接、预设表结构及 Python 语法。没有 Python 启动器时，可传入 `-Python` 和解释器完整路径。只编译 WPF 界面可在安装 .NET 10 SDK 后执行 `dotnet build desktop/Luma.csproj -c Debug`。界面仍需配套引擎才能处理照片。

## 准备编译环境

- Windows 端需要含 WPF 的 .NET 10 x64 SDK、MSVC x64 工具集 14.44.35207 和 Windows SDK 10.0.26100.0。预览程序校验编译器和链接器的 SHA-256。工具集路径可显式指定，详见[预览说明](../tools/preview/README.md)。
- 使用能访问同一检出目录的 Linux x86-64 或 WSL2 环境，准备 Python 3、Bash、Make、Ninja、tar、xz、dpkg-deb、pkg-config 和常用编译工具。将中间文件放在支持可执行权限和符号链接的 Linux 文件系统，选一个新的空目录。
- 根据 [native/prepare.py 的 SOURCES](../native/prepare.py) 从上游取得除 Android NDK 以外的七个文件，保留原文件名，放在仓库的 `.build/v03/`。包括 LLVM-MinGW、CMake wheel、NASM deb、SDL2 开发包、x265、libjpeg-turbo 和 FFmpeg。CMake 链接指向文件列表，选择名称完全相同的 wheel。

以下 PowerShell 命令创建用于打包引擎的 Python 环境。pip 需要可用的包源，也可使用已验证的本地 wheel 目录。

~~~powershell
py -3.12 -m venv .build/win
.\.build\win\Scripts\python.exe -m pip install Pillow==12.1.1 PyInstaller==6.22.3
~~~

## 编译编码库和媒体工具

在 Linux 或 WSL2 终端执行以下命令。压缩包缺失或摘要不匹配时，请先核对上游文件。

~~~bash
set -e
export LUMA_BUILD="$HOME/luma-windows-063"
export JOBS=4
python3 -I -B native/prepare.py --target windows --verify
python3 -I -B native/prepare.py --target windows
bash native/build.sh win64
bash native/media.sh
~~~

[build.sh](../native/build.sh) 默认生成 `.build/native045a/win64/luma.dll`。[media.sh](../native/media.sh) 将 FFmpeg 工具、共享库和 SDL2 放在 `.build/native/media/`。自定义归档位置时要同时指定准备脚本的 `--cache`、下方预览命令中的归档路径和打包命令的 `-Archives`。

回到 Windows PowerShell 编译预览程序。输出目录须尚不存在。

~~~powershell
$preview = @('-3.12','-I','-B','-X','utf8','tools/preview/build.py',
    '--archive','.build/v03/ffmpeg-8.1.4.tar.xz','--output','.build/preview')
py @preview --check
if ($LASTEXITCODE) { throw '预览输入不完整' }
py @preview --smoke
if ($LASTEXITCODE) { throw '预览构建或无效输入检查失败' }
~~~

## 使用系统的 .NET 运行时

这条路径无需自包含版本的 NuGet 运行时包。运行机器需要 .NET 10 Desktop Runtime x64。以下步骤使用本地输入，关闭远程 NuGet 源。目标目录须尚不存在，父目录须已存在。

~~~powershell
$build = @{
    Preview = '.build/preview/bin/luma-preview.exe'
    Target = '.build/folder'
    SelfContained = $false
}
.\build-windows.ps1 @build -CheckOnly
.\build-windows.ps1 @build
.\build-windows.ps1 @build -Verify
~~~

启动 `.build/folder/Luma.exe`。请保持整个输出目录完整，包括 WPF 依赖、引擎、预览和许可说明。构建日志中的新工作目录包含三个核查文件。

- `source.json` 记录本次复制进工作区的源码与资源摘要。
- `output.sha256` 记录全部成品文件的 SHA-256。
- `components.json` 记录引擎、媒体工具和许可文件，供独立复核。

`-Verify` 复查文件布局、所需许可及媒体依赖摘要。对已转移的包，请另外逐文件比对可信渠道取得的完整清单。脚本不会使用签名证书。SHA-256 只能核对内容是否一致，不能证明发布者身份。

## 自包含版本和单 EXE

自包含文件夹是脚本默认模式。需要四个 10.0.12 的 NuGet 包及其完整解包内容，分别为 Microsoft.NETCore.App.Runtime.win-x64、Microsoft.WindowsDesktop.App.Runtime.win-x64、Microsoft.AspNetCore.App.Runtime.win-x64 和 Microsoft.NET.ILLink.Tasks。可在联网的准备步骤使用 .NET SDK 10.0.401 从可信源还原到独立目录。请保留包内的空标记文件和元数据。

~~~powershell
dotnet restore desktop/Luma.csproj -r win-x64 --packages .build/packages -p:SelfContained=true -p:PublishSingleFile=true -p:RuntimeFrameworkVersion=10.0.12
if ($LASTEXITCODE) { throw '运行时包还原失败' }
$standalone = @{
    Preview = '.build/preview/bin/luma-preview.exe'
    Target = '.build/standalone'
    Packages = '.build/packages'
}
.\build-windows.ps1 @standalone -CheckOnly
.\build-windows.ps1 @standalone
.\build-windows.ps1 @standalone -Verify
~~~

构建工具将包内容与 [packages.json](../tools/single/packages.json) 逐项核对。若包或源元数据有差异，请先核对来源，也可选择前面的系统运行时方案。自包含文件夹仍有独立引擎和许可目录。需要六文件或单 EXE 版时，请按[集成打包说明](../tools/single/README.md)复核并使用自包含文件夹。

## 重建后摘要不同

媒体库的编译路径、工具链或源码变化可能改变字节。默认值见 [InlineBinaries.cs](../desktop/InlineBinaries.cs)。遇到差异时先检查源码、构建配置和输出，再通过独立复核获得以下输入。不要直接把报错中的摘要填回命令。

- 仅原生库发生变化时，使用 `-NativeSha256` 提供经复核的 luma.dll 摘要。
- 多个媒体组件改变时，向预检、构建和复查传入同一对 `-MediaManifest` 和 `-MediaManifestSha256`，不再传单个原生库摘要。清单为 UTF-8 JSON 对象，键为上述源码内全部 12 个文件名，值为各自 64 位小写十六进制 SHA-256。参数中的摘要是该清单文件本身的 SHA-256。
- 如果重建了预览代码，先按[预览说明](../tools/preview/README.md)核对输出，再将对应值纳入媒体清单。

构建脚本逐件验证输入和拷贝，只在临时工程中写入已复核的媒体摘要。运行时，内嵌预览会重新核对相关组件并在解码期间保持文件句柄。无效输入检查、构建通过和文件哈希一致，均无法替代在目标设备上验证正常照片的导入、预览、另存及播放。
