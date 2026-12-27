# Windows x64 内嵌预览解码器

`inline.cpp` 从标准输入接收一段已检查的 MP4，向标准输出返回 LMP1。无参数时只接收带音轨的主片。副片仅接受参数 `--secondary`，限无音轨的 OPPO 副片模板。两种模式不自动切换。解码器只使用相邻的 FFmpeg 共享库，不打开播放窗口。

两种模式的帧时间均来自各自的 stts，旋转角来自视频 tkhd。主片含 16 kHz 单声道 S16LE PCM。副片的采样率和 PCM 字节数均为 0，32 字节头之后直接是首帧的毫秒字段。接收端按请求模式核对两个字段，副片不打开音频设备。画面按未旋转的 BGRA32 输出，显示时仅应用一次旋转。

## 从源码独立编译

需要 Python 3.12、MSVC 14.44.35207 x64、Windows SDK 10.0.26100.0 和 [prepare.py](../../native/prepare.py) 列出的 FFmpeg 8.1.4 源码归档。从仓库根目录执行以下命令。工作目录的父目录须已存在，目标须尚不存在。

~~~powershell
$preview = @('-3.12','-I','-B','-X','utf8','tools/preview/build.py',
    '--archive','.build/v03/ffmpeg-8.1.4.tar.xz',
    '--output','.build/preview')
py @preview --check
if ($LASTEXITCODE) { throw '输入核验失败' }
py @preview --smoke
if ($LASTEXITCODE) { throw '构建失败，保留工作目录供复查' }
~~~

`--check` 校验归档、头文件和工具链，记录当前参与编译的源码摘要，不生成文件。自动发现失败时，用 `--msvc` 指向含 bin、include、lib 的具体工具集版本目录，用 `--sdk` 指向 Windows Kits 下含 Include、Lib 的 10 目录。工具版本和 cl、link 的文件摘要必须匹配。

默认构建只编译并核对预览 EXE，不运行它。`--smoke` 在摘要匹配后，验证空输入和非媒体数据均触发退出码 2 且没有输出。无需引擎、媒体库、照片或设备。此检查不验证正常音视频解码。

成功标记为 `completed.json`，输出为 `bin/luma-preview.exe`。默认 SHA-256 是 `9646d71052a572d5c01cbaf247daee42d74030aef44b5f30d26eabc040fea4e7`。如果修改了源码，首次编译遇到未核准的摘要会在尝试启动前停止。请对变更与成品独立复核，再向新目录的构建命令传入 `--sha256` 和复核值。

按 [Windows 打包说明](../../docs/windows.md) 使用 `-Preview` 接入程序。摘要有变时还需提供已复核的媒体清单。桌面程序在启动解码器前核对媒体组件并保持文件锁。部署时不可只复制预览 EXE。
