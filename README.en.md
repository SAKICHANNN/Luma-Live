<p align="center"><img src="desktop/luma.png" alt="Luma Live" width="108"></p>

# Luma Live

An offline Windows and Android tool for saving smaller copies of selected OPPO OLive v2 motion photos. The default target is **3 MB per JPG**. The interface and build guides are currently in Chinese. [中文说明](README.md)

1. Choose a backed-up photo with **选择照片**.
2. Click **保存副本** to write a separate copy. You can change the approximate target to 2 or 4 MB. Advanced options include a strict cap, a relative size budget, pixel dimensions and quality controls.
3. Use **播放实况** to play the clip or **对比原片** to compare details. Check the result in your own gallery before relying on it.

Keep your original files and independent backups. Compression is lossy. Output can retain location, timestamps, audio and vendor metadata. HDR rendering, motion recognition and gallery editing are device-dependent and have not been confirmed on an OPPO handset. Unsupported layouts are skipped.

## Source build

[Windows x64](docs/windows.md) uses WPF, a Python engine and native media tools. [Android 10+](docs/android.md) uses Java and JNI. Both use the same [C++ codec](native/codec.cpp). The Android manifest requests no permissions. A cloud document provider or external viewer may still use its own network access.

No installers or private media are included. See [native/prepare.py](native/prepare.py) for the exact upstream archive names, checksums and locations. Build the native components under x86-64 Linux or WSL2, then use PowerShell 7.2+ on Windows for packaging.

For quick checks, run `./build-windows.ps1 -SourceOnly` with Python 3.12, `py -3.12 -I -B tests/check_android.py` with JDK 17, or `python -I -B tests/test_container.py` with Pillow. These tests need no camera files or connected device.

Original code and artwork are licensed under [GPL-2.0-only](LICENSE). Review [third-party terms](THIRD_PARTY.md) before distributing any builds. This project is independent of OPPO.
