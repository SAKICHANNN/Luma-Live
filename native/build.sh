#!/usr/bin/env bash
# Run on Linux x86_64 (also WSL2). Inputs and dependencies never live in the photo folders.
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
root="${LUMA_BUILD:-$HOME/luma03}"
abi="${1:?arm64-v8a | x86_64 | win64 | linux}"
action="${2:-all}"
jobs="${JOBS:-10}"
export PATH="$root/tools/cmake/data/bin:$root/tools/usr/bin:/usr/local/bin:/usr/bin:/bin"
ndk="$root/android-ndk-r29"
llvm="$ndk/toolchains/llvm/prebuilt/linux-x86_64"
mingw="$root/llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64"
prefix="$root/$abi"
src="$repo/native"
mkdir -p "$prefix"
cd "$prefix"
opts=(-G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POSITION_INDEPENDENT_CODE=ON)
ff=()
xopts=()
case "$abi" in
  arm64-v8a|x86_64)
    triple=aarch64; [[ "$abi" == x86_64 ]] && triple=x86_64
    cc="$llvm/bin/$triple-linux-android29-clang"
    cxx="$cc++"
    opts+=("-DCMAKE_TOOLCHAIN_FILE=$ndk/build/cmake/android.toolchain.cmake" "-DANDROID_ABI=$abi" -DANDROID_PLATFORM=android-29 -DANDROID_STL=c++_static)
    ff+=(--enable-cross-compile --target-os=android "--arch=$triple" "--cc=$cc" "--cxx=$cxx" "--ar=$llvm/bin/llvm-ar" "--ranlib=$llvm/bin/llvm-ranlib" "--nm=$llvm/bin/llvm-nm" "--strip=$llvm/bin/llvm-strip" "--sysroot=$llvm/sysroot")
    if [[ "$abi" == arm64-v8a ]]; then
       # x265 invokes clang++ directly for .S, outside the NDK toolchain's compiler flags.
       xopts+=(-DASM_FLAGS=--target=aarch64-linux-android29 -DCROSS_COMPILE_ARM64=ON -DENABLE_SVE=OFF -DENABLE_SVE2=OFF -DENABLE_SVE2_BITPERM=OFF -DENABLE_NEON_DOTPROD=OFF -DENABLE_NEON_I8MM=OFF)
    fi
    ;;
  win64)
    export PATH="$mingw/bin:$PATH"
    cc="$mingw/bin/x86_64-w64-mingw32-clang"
    cxx="$cc++"
    opts+=(-DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=AMD64 "-DCMAKE_C_COMPILER=$cc" "-DCMAKE_CXX_COMPILER=$cxx" "-DCMAKE_RC_COMPILER=$mingw/bin/x86_64-w64-mingw32-windres")
    ff+=(--enable-cross-compile --target-os=mingw32 --arch=x86_64 --cross-prefix=x86_64-w64-mingw32- "--cc=$cc" "--cxx=$cxx")
    ;;
  linux) cc=gcc; cxx=g++ ;;
  *) echo "Unsupported target" >&2; exit 1 ;;
esac
if [[ "$action" == all || "$action" == deps ]]; then
    cmake -S "$root/x265_4.2/source" -B x265 "${opts[@]}" "${xopts[@]}" \
      -DHIGH_BIT_DEPTH=ON -DMAIN12=OFF -DENABLE_CLI=OFF -DENABLE_SHARED=OFF -DENABLE_LIBNUMA=OFF -DENABLE_PIC=ON -DENABLE_HDR10_PLUS=OFF -DENABLE_ASSEMBLY=ON -DENABLE_SVT_HEVC=OFF
    cmake --build x265 -j "$jobs" --target x265-static
    cmake -S "$root/libjpeg-turbo-3.2.2" -B jpeg "${opts[@]}" "-DCMAKE_INSTALL_PREFIX=$prefix/stage" \
      -DENABLE_SHARED=OFF -DENABLE_STATIC=ON -DWITH_TURBOJPEG=OFF -DWITH_TOOLS=OFF -DWITH_TESTS=OFF
    cmake --build jpeg -j "$jobs" --target jpeg-static
    mkdir -p ff
    (
      cd ff
      if [[ ! -f ffbuild/config.mak ]]; then
        "$root/ffmpeg-8.1.4/configure" "${ff[@]}" --disable-everything --disable-autodetect --disable-programs --disable-doc --disable-network --disable-avfilter --disable-avformat --disable-swresample --disable-swscale --disable-avdevice --disable-debug --disable-symver --disable-shared --enable-static --enable-pic --enable-decoder=hevc --enable-avcodec --disable-hwaccels --disable-vulkan
      fi
      make -j "$jobs" libavcodec/libavcodec.a libavutil/libavutil.a
    )
fi
if [[ "$action" == deps ]]; then exit 0; fi
flags=(-std=c++17 -O3 -fvisibility=hidden -fno-strict-aliasing -ffunction-sections -fdata-sections -Wall -Wextra -Werror=return-type -I"$root/x265_4.2/source" -Ix265 -Ijpeg -I"$root/libjpeg-turbo-3.2.2/src" -Iff -I"$root/ffmpeg-8.1.4")
libs=(x265/libx265.a jpeg/libjpeg.a ff/libavcodec/libavcodec.a ff/libavutil/libavutil.a -Wl,--gc-sections -lm)
install="${LUMA_NATIVE_OUT:-$repo/.build/native045a}/$abi"
mkdir -p "$install"
if [[ "$action" == probe && "$abi" == arm64-v8a ]]; then
    "$cxx" "${flags[@]}" -static -I"$src" "$src"/{codec,jpeg,scale,movie}.cpp "$repo/tests/arm_probe.cpp" "${libs[@]}" -ldl -o arm-check04
    "$llvm/bin/llvm-readelf" -h arm-check04 | grep Machine
    exit 0
fi
case "$abi" in
  arm64-v8a|x86_64)
    "$cxx" "${flags[@]}" -fPIC -static-libstdc++ -shared -Wl,-z,max-page-size=16384 -Wl,-z,defs -Wl,--exclude-libs,ALL -Wl,-soname,libluma.so "$src"/{codec,jpeg,scale,movie,jni}.cpp "${libs[@]}" -ldl -o "$install/pre.so"
    "$llvm/bin/llvm-strip" --strip-unneeded "$install/pre.so" -o "$install/libluma.so"
    "$llvm/bin/llvm-readelf" -lW "$install/libluma.so" | grep LOAD
    ;;
  win64)
    "$cxx" "${flags[@]}" -static -shared "$src"/{codec,jpeg,scale,movie,bridge}.cpp "${libs[@]}" -lws2_32 -lbcrypt -lwinmm -o "$install/pre.dll"
    "$mingw/bin/llvm-strip" --strip-unneeded "$install/pre.dll" -o "$install/luma.dll"
    "$mingw/bin/llvm-objdump" -p "$install/luma.dll" | grep 'DLL Name'
    ;;
  linux)
    "$cxx" "${flags[@]}" -shared -fPIC -Wl,--exclude-libs,ALL,-Bsymbolic "$src"/{codec,jpeg,scale,movie,bridge}.cpp "${libs[@]}" -pthread -ldl -o "$install/libluma.so"
    ;;
esac
