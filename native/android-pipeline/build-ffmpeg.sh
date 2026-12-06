# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Sourced by build.sh. Builds the 'ffmpeg' and 'ffprobe' executables the
# audio/video importers run, with the same codec selection as the official
# MonoGame.Tool.FFmpeg package (ffmpeg-tool/ffmpeg.config), statically linked
# against libogg, libvorbis and libmp3lame.
#
# Note: Android 10+ doesn't allow apps to exec() files they wrote themselves;
# the content pipeline starts these through the system dynamic linker
# (/system/bin/linker64 <tool> ...), which works for PIE executables like these.

ffmpeg_make() {
    if [ "$HOST_TAG" = windows-x86_64 ]; then
        echo "$ANDROID_NDK_ROOT/prebuilt/windows-x86_64/bin/make.exe"
    else
        command -v make
    fi
}

build_ffmpeg() {
    local abi=$1
    fetch ffmpeg-tool
    local src=$SRC_DIR/ffmpeg-tool
    local prefix=$WORK_DIR/build/$abi/ffmpeg-deps
    local triple; triple=$(abi_triple "$abi")
    local target=$triple$ANDROID_API

    # --- dependencies (static) ---
    cmake_build ogg "$abi" "$src/ogg" \
        -DBUILD_SHARED_LIBS=OFF -DINSTALL_DOCS=OFF -DBUILD_TESTING=OFF \
        -DCMAKE_INSTALL_PREFIX="$(npath "$prefix")"
    "$CMAKE" --install "$(npath "$WORK_DIR/build/$abi/ogg")"

    cmake_build vorbis "$abi" "$src/vorbis" \
        -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTING=OFF \
        -DCMAKE_PREFIX_PATH="$(npath "$prefix")" \
        -DCMAKE_FIND_ROOT_PATH="$(npath "$prefix")" \
        -DCMAKE_INSTALL_PREFIX="$(npath "$prefix")"
    "$CMAKE" --install "$(npath "$WORK_DIR/build/$abi/vorbis")"

    cmake_build lame "$abi" "$SCRIPT_DIR/lame" \
        -DLAME_SOURCE_DIR="$(npath "$src/lame")" \
        -DCMAKE_INSTALL_PREFIX="$(npath "$prefix")"
    "$CMAKE" --install "$(npath "$WORK_DIR/build/$abi/lame")"

    # --- ffmpeg ---
    local ffarch asmflags
    case "$abi" in
        arm64-v8a)   ffarch=aarch64; asmflags="--enable-neon" ;;
        armeabi-v7a) ffarch=arm;     asmflags="--enable-neon --enable-thumb" ;;
        x86_64)      ffarch=x86_64;  asmflags="--disable-x86asm" ;;
        x86)         ffarch=x86_32;  asmflags="--disable-x86asm" ;;
    esac

    local bdir=$WORK_DIR/build/$abi/ffmpeg
    rm -rf "$bdir"
    mkdir -p "$bdir"
    # Configure out of tree with a *relative* source path: on Windows the
    # native make.exe can't resolve MSYS style absolute paths.
    local rel; rel=$(realpath --relative-to="$bdir" "$src/ffmpeg")
    local bin=$TOOLCHAIN/bin
    local make; make=$(ffmpeg_make)

    log "Configuring ffmpeg ($abi)"
    (
        cd "$bdir"
        # configure's scratch files; must be a POSIX path (Git Bash inherits a C:\... TMPDIR).
        mkdir -p "$bdir/tmp"
        export TMPDIR="$bdir/tmp"
        MG_DEPS_PREFIX="$(npath "$prefix")" "$rel/configure" \
            --target-os=android \
            --arch="$ffarch" \
            --enable-cross-compile \
            --cc="$(npath "$bin/clang$EXE")" \
            --cxx="$(npath "$bin/clang++$EXE")" \
            --host-cc="$(npath "$bin/clang$EXE")" \
            --host-cflags="--target=$target" \
            --host-ldflags="--target=$target" \
            --ar="$(npath "$bin/llvm-ar$EXE")" \
            --nm="$(npath "$bin/llvm-nm$EXE")" \
            --ranlib="$(npath "$bin/llvm-ranlib$EXE")" \
            --strip="$(npath "$bin/llvm-strip$EXE")" \
            --pkg-config="$SCRIPT_DIR/pkg-config-stub.sh" \
            --extra-cflags="--target=$target -I$(npath "$prefix")/include" \
            --extra-ldflags="--target=$target -L$(npath "$prefix")/lib -Wl,-z,max-page-size=16384" \
            --extra-libs="-lm" \
            --enable-pic \
            --enable-static --disable-shared \
            --enable-small \
            --enable-runtime-cpudetect \
            --disable-autodetect \
            --disable-inline-asm \
            --enable-optimizations \
            $asmflags \
            --enable-ffmpeg --enable-ffprobe --disable-ffplay \
            --disable-doc --disable-network \
            --disable-encoders \
            --enable-encoder=aac,adpcm_ima_wav,adpcm_ms,pcm_f32le,pcm_s16le,pcm_u8,wmav2,libvorbis,libmp3lame \
            --enable-decoders \
            --disable-muxers \
            --enable-muxer=asf,ipod,mp3,mp4,ogg,wav \
            --disable-indevs --disable-outdevs \
            --enable-libmp3lame --enable-libvorbis
    )

    if [ "$HOST_TAG" = windows-x86_64 ]; then
        # configure records the source folder as an absolute MSYS path (/c/...),
        # which the native Windows make.exe can't open; use C:/... instead.
        local posix_src win_src
        posix_src=$(cd "$src/ffmpeg" && pwd)
        win_src=$(npath "$src/ffmpeg")
        sed -i "s|$posix_src|$win_src|g" "$bdir/Makefile" "$bdir/ffbuild/config.mak"

        # The archive command for libavcodec lists ~750 objects, past the
        # Windows command line limit. Pass them to llvm-ar in a response file.
        local libmak=$src/ffmpeg/ffbuild/library.mak
        if ! grep -q '\.rsp' "$libmak"; then
            sed -i 's|^\t\$(AR) \$(ARFLAGS) \$(AR_O) \$^$|\t$(file >$@.rsp,$^)\n\t$(AR) $(ARFLAGS) $(AR_O) @$@.rsp|' "$libmak"
            grep -q '\.rsp' "$libmak" || die "could not patch $libmak for response files"
        fi
    fi

    log "Building ffmpeg ($abi)"
    "$make" -C "$bdir" -j"$JOBS" ffmpeg ffprobe
    install_bin "$abi" "$bdir/ffmpeg" ffmpeg
    install_bin "$abi" "$bdir/ffprobe" ffprobe
}
