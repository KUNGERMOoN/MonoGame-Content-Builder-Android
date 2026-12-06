#!/usr/bin/env bash
# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Builds the native side of the MonoGame content pipeline for Android
# (shared libraries loaded in-process plus the command line tools the
# pipeline spawns), using the Android NDK.
#
# Works from Linux, macOS and Windows (Git Bash / MSYS2).
#
# Usage:
#   ANDROID_NDK_ROOT=/path/to/ndk ./build.sh [component...]
#
# Components (default: all):
#   mgpipeline freetype mojoshader assimp crunch basisu ffmpeg vkd3d
#
# Environment:
#   ANDROID_NDK_ROOT  NDK to use (required, r27 or newer recommended)
#   ABIS              Android ABIs to build (default: "arm64-v8a x86_64")
#   ANDROID_API       Minimum API level (default: 24)
#   WORK_DIR          Scratch folder for sources and build trees
#                     (default: <repo>/Artifacts/android-pipeline/work)
#   SRC_DIR           Where third party sources are cloned (default: $WORK_DIR/src)
#   OUT_DIR           Where the final binaries go, one folder per ABI
#                     (default: <repo>/Artifacts/android-pipeline/native)
#   CMAKE, NINJA      Tools to use (default: from PATH)
#   JOBS              Parallel jobs (default: number of CPUs)

set -euo pipefail

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
REPO_ROOT=$(cd "$SCRIPT_DIR/../.." && pwd)

: "${ANDROID_NDK_ROOT:?Set ANDROID_NDK_ROOT to the Android NDK folder}"
WORK_DIR=${WORK_DIR:-$REPO_ROOT/Artifacts/android-pipeline/work}
SRC_DIR=${SRC_DIR:-$WORK_DIR/src}
OUT_DIR=${OUT_DIR:-$REPO_ROOT/Artifacts/android-pipeline/native}
ABIS=${ABIS:-"arm64-v8a x86_64"}
ANDROID_API=${ANDROID_API:-24}
CMAKE=${CMAKE:-cmake}
NINJA=${NINJA:-ninja}
JOBS=${JOBS:-$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 4)}

# ---------------------------------------------------------------------------
# Pinned sources. These are the exact commits the official MonoGame NuGet
# packages (MonoGame.Library.* / MonoGame.Tool.*) referenced by
# MonoGame.Framework.Content.Pipeline.csproj were built from, so Android gets
# the same versions as desktop.
# ---------------------------------------------------------------------------
declare -A REPO_URL=(
    [freetype-lib]=https://github.com/MonoGame/MonoGame.Library.FreeType
    [mojoshader-lib]=https://github.com/MonoGame/MonoGame.Library.MojoShader
    [assimp-lib]=https://github.com/MonoGame/MonoGame.Library.Assimp
    [crunch-tool]=https://github.com/MonoGame/MonoGame.Tool.Crunch
    [basisu-tool]=https://github.com/MonoGame/MonoGame.Tool.BasisUniversal
    [ffmpeg-tool]=https://github.com/MonoGame/MonoGame.Tool.FFmpeg
    [vkd3d]=https://gitlab.winehq.org/wine/vkd3d.git
    [spirv-headers]=https://github.com/KhronosGroup/SPIRV-Headers
)
declare -A REPO_COMMIT=(
    [freetype-lib]=dcb1a58dc93c6b926fdce157ff66e4afd0e2914c    # MonoGame.Library.FreeType 2.13.2.5
    [mojoshader-lib]=ccee6db59dc703b9b93838f4554f025e3e0c35b3  # MonoGame.Library.MojoShader 1.0.0.7
    [assimp-lib]=1db1d8ce23c0fce033dbdeff4bdebadb680a18c9      # MonoGame.Library.Assimp 6.0.5.1
    [crunch-tool]=82e2826b7b6cfe1c7b2c3f6006b5dabc374b673a     # MonoGame.Tool.Crunch 1.0.4.8
    [basisu-tool]=46bd1cafa217e2069d4f569d949d6e2d330f662f     # MonoGame.Tool.Basisu 2.0.2.3
    [ffmpeg-tool]=cbae1b0cc1e16759a74ee54fd10fea0c8d1708d6     # MonoGame.Tool.FFmpeg 7.0.0.11
    [vkd3d]=vkd3d-2.2
    [spirv-headers]=vulkan-sdk-1.4.363.0
)

log() { printf '\n\033[1;36m==> %s\033[0m\n' "$*"; }
die() { printf '\033[1;31merror: %s\033[0m\n' "$*" >&2; exit 1; }

# Native (non-MSYS) programs such as cmake and clang need C:/style paths on Windows.
npath() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi
}

case "$(uname -s)" in
    Linux*)               HOST_TAG=linux-x86_64;   EXE= ;;
    Darwin*)              HOST_TAG=darwin-x86_64;  EXE= ;;
    MINGW*|MSYS*|CYGWIN*) HOST_TAG=windows-x86_64; EXE=.exe ;;
    *) die "Unsupported host $(uname -s)" ;;
esac

TOOLCHAIN=$ANDROID_NDK_ROOT/toolchains/llvm/prebuilt/$HOST_TAG
[ -d "$TOOLCHAIN" ] || die "NDK toolchain not found at $TOOLCHAIN"
STRIP=$TOOLCHAIN/bin/llvm-strip$EXE

abi_triple() {
    case "$1" in
        arm64-v8a)   echo aarch64-linux-android ;;
        x86_64)      echo x86_64-linux-android ;;
        armeabi-v7a) echo armv7a-linux-androideabi ;;
        x86)         echo i686-linux-android ;;
        *) die "Unknown ABI $1" ;;
    esac
}

fetch() {
    local name=$1 dir=$SRC_DIR/$1
    if [ ! -d "$dir/.git" ]; then
        log "Cloning $name"
        mkdir -p "$SRC_DIR"
        git clone --filter=blob:none "${REPO_URL[$name]}" "$dir"
    fi
    if [ "$(git -C "$dir" rev-parse HEAD)" != "$(git -C "$dir" rev-parse "${REPO_COMMIT[$name]}^{commit}" 2>/dev/null || echo x)" ]; then
        git -C "$dir" fetch --tags origin
        git -C "$dir" -c advice.detachedHead=false checkout -f "${REPO_COMMIT[$name]}"
    fi
    git -C "$dir" submodule update --init --recursive --filter=blob:none
}

install_bin() { # abi file [dest-name]
    local abi=$1 file=$2 name=${3:-$(basename "$2")}
    mkdir -p "$OUT_DIR/$abi"
    cp -f "$file" "$OUT_DIR/$abi/$name"
    "$STRIP" --strip-unneeded "$OUT_DIR/$abi/$name"
    echo "    -> $OUT_DIR/$abi/$name ($(wc -c < "$OUT_DIR/$abi/$name") bytes)"
}

# cmake_build <name> <abi> <source dir> [extra cmake args...]
# Everything is linked against the static libc++ so each binary only depends
# on Android system libraries (libc, libm, libdl, liblog, libz); the pipeline
# loads them from an arbitrary app-private folder where no libc++_shared.so exists.
cmake_build() {
    local name=$1 abi=$2 src=$3; shift 3
    local bdir=$WORK_DIR/build/$abi/$name
    log "Building $name ($abi)"
    "$CMAKE" -G Ninja -S "$(npath "$src")" -B "$(npath "$bdir")" \
        -DCMAKE_MAKE_PROGRAM="$(npath "$(command -v "$NINJA")")" \
        -DCMAKE_TOOLCHAIN_FILE="$(npath "$ANDROID_NDK_ROOT/build/cmake/android.toolchain.cmake")" \
        -DANDROID_ABI="$abi" \
        -DANDROID_PLATFORM="android-$ANDROID_API" \
        -DANDROID_STL=c++_static \
        -DCMAKE_BUILD_TYPE=Release \
        -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
        -DCMAKE_SHARED_LINKER_FLAGS="-Wl,--exclude-libs,ALL -Wl,-z,max-page-size=16384" \
        -DCMAKE_EXE_LINKER_FLAGS="-Wl,-z,max-page-size=16384" \
        "$@"
    "$CMAKE" --build "$(npath "$bdir")" --parallel "$JOBS"
}

# ---------------------------------------------------------------------------
# Components
# ---------------------------------------------------------------------------

build_mgpipeline() {
    local abi=$1
    cmake_build mgpipeline "$abi" "$SCRIPT_DIR/mgpipeline"
    install_bin "$abi" "$WORK_DIR/build/$abi/mgpipeline/libmgpipeline.so"
}

build_freetype() {
    local abi=$1
    fetch freetype-lib
    cmake_build freetype "$abi" "$SRC_DIR/freetype-lib/freetype" \
        -DBUILD_SHARED_LIBS=ON \
        -DFT_DISABLE_BZIP2=ON -DFT_DISABLE_PNG=ON -DFT_DISABLE_HARFBUZZ=ON -DFT_DISABLE_BROTLI=ON \
        -DFT_REQUIRE_ZLIB=ON
    install_bin "$abi" "$(ls "$WORK_DIR/build/$abi/freetype"/libfreetype.so* | sort | tail -1)" libfreetype.so
}

build_mojoshader() {
    local abi=$1
    fetch mojoshader-lib
    # Accept the (valid for GLSL) bytecode vkd3d-shader produces, see the patches.
    git -C "$SRC_DIR/mojoshader-lib" checkout -- mojoshader/mojoshader.c
    local patch
    for patch in "$SCRIPT_DIR"/patches/mojoshader-*.patch; do
        git -C "$SRC_DIR/mojoshader-lib" apply --ignore-whitespace "$patch"
    done
    cmake_build mojoshader "$abi" "$SRC_DIR/mojoshader-lib/mojoshader"
    install_bin "$abi" "$WORK_DIR/build/$abi/mojoshader/libmojoshader.so"
}

build_assimp() {
    local abi=$1
    fetch assimp-lib
    cmake_build assimp "$abi" "$SRC_DIR/assimp-lib/assimp" \
        -DBUILD_SHARED_LIBS=ON \
        -DASSIMP_BUILD_ZLIB=ON \
        -DASSIMP_BUILD_TESTS=OFF \
        -DASSIMP_BUILD_ASSIMP_TOOLS=OFF \
        -DASSIMP_BUILD_SAMPLES=OFF \
        -DASSIMP_INSTALL=OFF \
        -DASSIMP_WARNINGS_AS_ERRORS=OFF \
        -DASSIMP_BUILD_USE_CCACHE=OFF \
        -DASSIMP_INJECT_DEBUG_POSTFIX=OFF
    install_bin "$abi" "$(find "$WORK_DIR/build/$abi/assimp" -name 'libassimp.so*' -type f | sort | tail -1)" libassimp.so
}

build_crunch() {
    local abi=$1
    fetch crunch-tool
    cmake_build crunch "$abi" "$SRC_DIR/crunch-tool/crunch" \
        -DBUILD_CRUNCH=ON -DBUILD_SHARED_LIBCRN=OFF -DBUILD_SHARED_LIBS=OFF -DBUILD_EXAMPLES=OFF
    install_bin "$abi" "$(find "$WORK_DIR/build/$abi/crunch" -name crunch -type f | head -1)" crunch
}

build_basisu() {
    local abi=$1
    fetch basisu-tool
    # SSE is only available on x86 and the OpenCL path needs a system OpenCL loader.
    local sse=FALSE
    [ "$abi" = x86_64 ] && sse=TRUE
    local src=$SRC_DIR/basisu-tool/basis_universal
    # Android has pthread inside libc (no libpthread) and the post build step
    # calls the host 'strip', which can't handle Android binaries (or doesn't exist).
    sed -i -e 's/PRIVATE m pthread /PRIVATE m /' \
           -e 's/^\(\s*\)add_custom_command(TARGET basisu POST_BUILD COMMAND strip/\1# (android build) add_custom_command(TARGET basisu POST_BUILD COMMAND strip/' \
           "$src/CMakeLists.txt"
    rm -f "$src/bin/basisu"
    cmake_build basisu "$abi" "$src" \
        -DBASISU_SSE="$sse" -DBASISU_OPENCL=FALSE -DBASISU_ZSTD=TRUE -DBASISU_SAN=FALSE \
        -DBASISU_EXAMPLES=FALSE -DBASISU_STATIC=FALSE
    # basisu forces its output into <source>/bin.
    install_bin "$abi" "$src/bin/basisu" basisu
}

# ffmpeg and vkd3d are defined in separate files to keep this one readable.
source "$SCRIPT_DIR/build-ffmpeg.sh"
source "$SCRIPT_DIR/build-vkd3d.sh"

ALL_COMPONENTS="mgpipeline freetype mojoshader assimp crunch basisu ffmpeg vkd3d"
COMPONENTS=${*:-$ALL_COMPONENTS}

for abi in $ABIS; do
    for c in $COMPONENTS; do
        "build_$c" "$abi"
    done
done

log "Done. Binaries are in $OUT_DIR"
