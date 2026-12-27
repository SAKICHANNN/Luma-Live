#!/usr/bin/env bash
# Small, file-only Windows tools for playback and independent post-encode checks.
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
root="${LUMA_BUILD:-$HOME/luma03}"
mingw="$root/llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64"
export PATH="$mingw/bin:$root/tools/usr/bin:/usr/local/bin:/usr/bin:/bin"
sdl="$root/SDL2-2.32.10/x86_64-w64-mingw32"
test -f "$sdl/bin/SDL2.dll"
export PKG_CONFIG_LIBDIR="$sdl/lib/pkgconfig"
export PKG_CONFIG_PATH=""
prefix="$root/win64/media"
mkdir -p "$prefix"
cd "$prefix"
if [[ ! -f ffbuild/config.mak ]];then
    "$root/ffmpeg-8.1.4/configure" --enable-cross-compile --target-os=mingw32 --arch=x86_64 \
      --cross-prefix=x86_64-w64-mingw32- --cc=x86_64-w64-mingw32-clang --cxx=x86_64-w64-mingw32-clang++ \
      --pkg-config=pkg-config "--pkg-config-flags=--define-variable=prefix=$sdl" \
      --disable-everything --disable-autodetect --disable-network --disable-doc --disable-debug --disable-avdevice \
      --disable-hwaccels --disable-vulkan --disable-symver --disable-static --enable-shared \
      --enable-ffmpeg --enable-ffprobe --enable-ffplay --enable-sdl2 \
      --enable-protocol=file,pipe --enable-demuxer=mov --enable-decoder=hevc,aac,h264 \
      --enable-parser=hevc,aac,h264 --enable-muxer=null,adts --enable-encoder=wrapped_avframe,pcm_s16le \
      --enable-filter=scale,format,aformat,aresample,transpose,hflip,vflip,volume,setparams,colorspace \
      --prefix="$prefix/stage"
fi
grep -q '^#define CONFIG_FFPLAY 1' config.h
make -j "${JOBS:-12}" install-progs install-libs
out="$repo/.build/native/media"
mkdir -p "$out"
cp stage/bin/{*.dll,ffmpeg.exe,ffprobe.exe,ffplay.exe} "$sdl/bin/SDL2.dll" "$out/"
if llvm-objdump -p "$out"/* | grep -i 'DLL Name: libwinpthread-1.dll' >/dev/null; then
    cp "$mingw/x86_64-w64-mingw32/bin/libwinpthread-1.dll" "$out/"
fi
du -sh "$out"
ls -lh "$out"
