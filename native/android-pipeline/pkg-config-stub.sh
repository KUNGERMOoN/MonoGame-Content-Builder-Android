#!/bin/sh
# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# A fixed-answer pkg-config for ffmpeg's configure (see build-ffmpeg.sh).
# It only knows the static libraries built into $MG_DEPS_PREFIX, which keeps
# host .pc files out of an Android build and works on hosts without
# pkg-config (Windows).

prefix=${MG_DEPS_PREFIX:?MG_DEPS_PREFIX not set}
mode=
libs=
known=yes

for arg in "$@"; do
    case "$arg" in
        --version)    echo 0.29.2; exit 0 ;;
        --exists|--cflags|--libs|--modversion) mode=$arg ;;
        --*) ;;
        '>='|'<='|'='|'>'|'<'|[0-9]*) ;;
        ogg)        libs="$libs -logg" ;;
        vorbis)     libs="$libs -lvorbis -logg" ;;
        vorbisenc)  libs="$libs -lvorbisenc -lvorbis -logg" ;;
        vorbisfile) libs="$libs -lvorbisfile -lvorbis -logg" ;;
        *) known=no ;;
    esac
done

[ "$known" = yes ] || exit 1

case "$mode" in
    --exists)     exit 0 ;;
    --cflags)     echo "-I$prefix/include" ;;
    --libs)       echo "-L$prefix/lib$libs -lm" ;;
    --modversion) echo 1.3.7 ;;
esac
exit 0
