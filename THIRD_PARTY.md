# Source and third-party components

Original Luma Live sources and artwork are available under [GNU GPL version 2 only](LICENSE). The public tree contains the application and its build recipes. It does not ship the compiled codecs, installers, signing material, SDKs, or third-party dependency archives.

The table identifies the inputs used by these recipes. Consult the exact upstream release for the complete terms and notices.

| Component | Role and location |
| --- | --- |
| [x265](https://www.videolan.org/developers/x265.html) 4.2 | HEVC encoder linked into the native library. This recipe uses the GPL version 2 option. |
| [FFmpeg](https://ffmpeg.org/legal.html) 8.1.4 | Decoder libraries in the native core and separate Windows media tools. The recipes use the LGPL v2.1 configuration and do not enable GPL or nonfree components in FFmpeg. |
| [libjpeg-turbo](https://github.com/libjpeg-turbo/libjpeg-turbo/blob/main/LICENSE.md) 3.2.2 | JPEG processing. See the IJG, modified BSD and zlib terms in the release. This software is based in part on the work of the Independent JPEG Group. |
| [SDL2](https://github.com/libsdl-org/SDL/tree/SDL2) 2.32.10 | Windows playback support. See the upstream zlib license. |
| [Python](https://docs.python.org/3/license.html), [Pillow](https://github.com/python-pillow/Pillow), [PyInstaller](https://pyinstaller.org/en/stable/license.html) | Windows engine, image handling and packaging. Check the PSF terms, Pillow license and PyInstaller bootloader exception in the versions used. |
| [.NET](https://github.com/dotnet/runtime) and [WPF](https://github.com/dotnet/wpf) | Windows UI and optional runtime files. Preserve the runtime licenses and notices included in the selected packages. |
| [Android NDK](https://developer.android.com/ndk), [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw), MSVC, CMake and NASM | External compilation tools. Check notices for any runtime components linked or redistributed by a particular toolchain. |
| [resvg-js](https://github.com/thx/resvg-js) | Optional build-time SVG renderer used by the [icon exporter](design/export.mjs). The original vectors are in [design/luma.svg](design/luma.svg). |

[Archive names and SHA-256 values](native/prepare.py) are kept alongside the [native](native/build.sh) and [media](native/media.sh) build options. The [Windows](native/notices.py) and [Android](native/build_android.py) packaging scripts collect notices from local inputs. They do not download packages.

Before distributing a binary, review its exact configuration, include the applicable notices and provide the corresponding source and build materials required by the relevant licenses. A list of links or a successful build alone does not demonstrate compliance. Review codec patent and platform terms separately for your intended use.
