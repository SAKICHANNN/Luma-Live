<p align="center">
  <img src="desktop/hero.png" width="228" alt="Luma 的两张实况照片图标">
</p>

<h1 align="center">Luma Live</h1>

<p align="center"><b>把 OPPO 实况照片另存为更小的 JPG，留下声音和动作。</b></p>
<p align="center">Windows x64 · Android 10+ · 0.6.3 · GPL-2.0-only</p>
<p align="center"><a href="docs/windows.md">Windows 构建</a>　·　<a href="docs/android.md">Android 构建</a>　·　<a href="docs/format.md">格式与验证</a>　·　<a href="README.en.md">English</a></p>

## 先试一张

**选择照片 → 保存副本**。默认每张约 **3 MB**。点「播放实况」听声音，点「对比原片」拖动分隔线，放大查看细节。

- 想更小，选 2 MB。想给细节多留空间，选 4 MB。目标值按十进制 MB 计算，实际大小会随画面变化。
- 需要明确的文件上限时，打开「⋯」里的专业模式，选「严格上限」。如果约束无法满足，应用会跳过该张。也可按体积比例、长边或画质调整。
- Windows 默认把副本放在「图片」下的 Luma 文件夹，Android 保存在 `Pictures/Luma`。安卓处理时请保持应用在前台。

**请保留原片和独立备份。** 压缩有损，保存副本也会占用空间。应用针对带增益图的特定 OPPO OLive v2 JPG 开发，尚未确认不同手机相册的实况识别、HDR 亮度和编辑效果。遇到不支持的结构会跳过，请勿根据预览删除原片。

## 在本机处理

应用读取你选中的文件。Android 通过系统选择器接收内容，应用清单没有申请网络或全库读取权限。用户选用的云文件提供程序或外部相册有各自的联网和同步行为。

输出可能保留拍摄位置、时间、声音及厂商附加内容。分享前请先检查。提交问题时请用合成数据，避免附上相机原片、私有路径或整份日志。

## 从源码开始

这里提供源代码、构建脚本和合成测试。没有预编译安装包、签名密钥或实拍样本。两端共用 C++ 编解码核心，构建应用需要额外的工具链和上游依赖。

| 想做的事 | 入口 |
| --- | --- |
| 在 Windows 编译桌面应用 | [WPF、Python 引擎及媒体工具](docs/windows.md) |
| 构建 Android APK | [Java、JNI 与离线打包](docs/android.md) |
| 了解如何保留第二段视频 | [文件结构与校验顺序](docs/format.md) |
| 核对编解码库来源和许可 | [第三方组件](THIRD_PARTY.md) |

以下检查可以独立运行，均不需要手机或原片。使用 Windows、PowerShell 7.2+ 和 Python 3.12。第二项需要 JDK 17，第三项需在已安装 Pillow 的 Python 环境执行。

~~~powershell
./build-windows.ps1 -SourceOnly
py -3.12 -I -B -X utf8 tests/check_android.py
python -I -B -X utf8 tests/test_container.py
~~~

## 这个版本验证了什么

本地测试中，一张含两段视频的合成样片由 **10.56 MB** 变为 **2.95 MB**，Windows 引擎回读的结果与内存试算逐字节一致。这只是一张合成样片的结果。Android 的离线检查覆盖批量选择、缓存、专业选项和简洁模式。详见[验证范围](docs/format.md#验证范围)。

## 许可

本项目原创代码与图形按 [GNU GPL 第 2 版](LICENSE)（`GPL-2.0-only`）发布。外部库和工具保留各自许可。Luma Live 是独立项目，与 OPPO 无隶属关系。
