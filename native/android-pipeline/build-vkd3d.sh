# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Sourced by build.sh. Builds the mgvkd3d tool (vkd3d-shader + mgvkd3d.c), the
# HLSL compiler the effect processor runs on Android instead of d3dcompiler.
#
# Needs bison >= 3.0 and flex (BISON/FLEX env vars, or bison/flex resp.
# win_bison/win_flex on PATH) and perl.

find_tool() { # var-name candidates...
    local var=$1; shift
    if [ -n "${!var:-}" ]; then return; fi
    local c
    for c in "$@"; do
        if command -v "$c" >/dev/null 2>&1; then
            printf -v "$var" '%s' "$(command -v "$c")"
            return
        fi
    done
    die "Couldn't find $* (set $var)"
}

build_vkd3d() {
    local abi=$1
    fetch vkd3d
    fetch spirv-headers
    find_tool BISON bison win_bison
    find_tool FLEX flex win_flex
    find_tool PERL perl
    cmake_build vkd3d "$abi" "$SCRIPT_DIR/vkd3d" \
        -DVKD3D_SOURCE_DIR="$(npath "$SRC_DIR/vkd3d")" \
        -DSPIRV_HEADERS_DIR="$(npath "$SRC_DIR/spirv-headers")" \
        -DBISON_EXECUTABLE="$(npath "$BISON")" \
        -DFLEX_EXECUTABLE="$(npath "$FLEX")" \
        -DPERL_EXECUTABLE="$(npath "$PERL")"
    install_bin "$abi" "$WORK_DIR/build/$abi/vkd3d/mgvkd3d"
}
