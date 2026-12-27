# 在本机构建 Android 版

Luma 0.6.3 的包名是 `studio.luma.live`，版本号为 21，最低 API 29，目标 API 35。一个 APK 包含 `arm64-v8a` 和 `x86_64` 两种架构。下列命令从仓库根目录执行。构建脚本只使用本地输入，不下载依赖，不连接设备。

## 只运行离线测试

在 Windows 上安装 Python 3.12 和 JDK 17，确保 `py -3.12`、`java` 和 `javac` 可用。

~~~powershell
py -3.12 -I -B -X utf8 tests/check_android.py
~~~

入口会运行批量与缓存、专业模式和简洁模式共 539 个合成检查，包含重复执行在内共 568 次。汇总写入 `.build/android-check-*/passed.json`。测试使用模拟文件提供程序与编码器，不需要 SDK 或照片。它们不验证设备安装、实际编码、图库兼容性或成像质量。

## 编译原生库

1. 在 Windows 和 WSL2 均能访问的位置检出仓库。使用 Linux x86-64 环境，准备 Python 3、Bash、Make、Ninja、tar、xz、dpkg-deb 和常用编译工具。
2. 按 [prepare.py 的 SOURCES 清单](../native/prepare.py)取得 Android NDK r29 的 Linux 压缩包、CMake wheel、NASM deb、x265、libjpeg-turbo 和 FFmpeg 源码包。保留原文件名，放到仓库的 `.build/v03/`。清单中的 CMake 链接指向文件列表，选择名称完全相同的 wheel。Android 构建不需要 LLVM-MinGW 或 SDL2。
3. 在 WSL2 进入同一仓库的根目录。将工具链和编译中间文件放在 Linux 文件系统内一个新的空目录，确保支持可执行权限和符号链接。以下示例使用 4 个编译任务。

~~~bash
export LUMA_BUILD="$HOME/luma-android-063"
export JOBS=4
python3 -I -B native/prepare.py --target android --verify
python3 -I -B native/prepare.py --target android
bash native/build.sh arm64-v8a
bash native/build.sh x86_64
~~~

[构建脚本](../native/build.sh)默认生成 `.build/native045a/arm64-v8a/libluma.so` 和 `.build/native045a/x86_64/libluma.so`。若设置了 `LUMA_NATIVE_OUT`，向下一步的 `-Native` 传入对应的 Windows 目录。使用其他归档目录时，分别指定 `--cache` 和 `-Archives`。

## 在 Windows 打包

使用 PowerShell 7.2 或更高版本、Python 3.12 和 JDK 17。将 JDK 的 `java`、`javac`、`jar` 加入 PATH。准备包含 `platforms/android-35/android.jar` 和 `build-tools/35.0.0/` 的 Windows Android SDK，将下方的 SDK 路径换成本机实际位置。

~~~powershell
$sdk = Join-Path $env:LOCALAPPDATA 'Android/Sdk'
./build-android.ps1 -Sdk $sdk -Plan
./build-android.ps1 -Sdk $sdk
~~~

`-Plan` 会校验现有输入并显示步骤，不生成文件。打包还需要仓库中的 `desktop/air.png`、`desktop/hero.png`、`catalog/measured.tsv` 和 `LICENSE`。保留三份编解码器源码包，脚本会校验它们的 SHA-256 并提取许可文本。

脚本在 `.build/android-*/` 下创建独立工作目录。成功后查看 `completed.json` 获取 APK 文件名和摘要，`inputs.json` 记录本次输入的摘要。也可用 `-Output` 指定已有父目录下尚不存在的目录。失败时保留的各步骤日志可用于定位问题。

原生库应由你从可信源构建。打包时会检查 ELF 类型、架构和 JNI 方法名，核对写入 APK 的字节，并检查清单与对齐。这些检查不能证明库的来源，也不保证不同构建机的二进制完全相同。

默认产物 `Luma-Android-0.6.3-unsigned.apk` 尚未签名，无法直接安装。仅用于本机调试时，可在交互终端同时指定 `-SignDebug` 和 `-DebugStore`，后者应指向自己已有的调试密钥库，别名为 `androiddebugkey`。脚本提示输入密码，不创建密钥。密钥库和密码应留在仓库之外。

## 数据会去哪里

- 清单没有申请网络或全盘存储权限。应用通过系统文件选择器请求本地 JPEG，文件提供程序的行为取决于设备。
- 应用通过 MediaStore 在 `Pictures/Luma/` 新建副本并回读校验。请保留原片。副本可能保留原有位置、时间、音频和其他元数据，分享前请自行检查。图库的自动同步设置也可能影响这些副本。
- 在专业模式中打开已保存的副本时，系统选定的查看器会获得该副本的临时读取授权。复制方案码会把参数写入系统剪贴板，复制整份方案清单还包含自定义名称。
- 内置方案表只含预设和汇总测量值。其表现取决于输入，不能保证任意照片都能达到同样体积或质量。
