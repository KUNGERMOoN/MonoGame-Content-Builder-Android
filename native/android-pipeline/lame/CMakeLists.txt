# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Static libmp3lame (encoder only, like MonoGame.Tool.FFmpeg's
# "./configure --disable-frontend --disable-decoder") for linking into ffmpeg.
# LAME only ships autotools/MSVC makefiles; this avoids running autotools
# when cross compiling from Windows.
#
# Required: -DLAME_SOURCE_DIR=<lame checkout>

cmake_minimum_required(VERSION 3.16)
project(mp3lame C)

set(LAME_SOURCE_DIR "" CACHE PATH "Path to the LAME source tree")
set(L ${LAME_SOURCE_DIR}/libmp3lame)

add_library(mp3lame STATIC
    ${L}/VbrTag.c ${L}/bitstream.c ${L}/encoder.c ${L}/fft.c ${L}/gain_analysis.c
    ${L}/id3tag.c ${L}/lame.c ${L}/newmdct.c ${L}/presets.c ${L}/psymodel.c
    ${L}/quantize.c ${L}/quantize_pvt.c ${L}/reservoir.c ${L}/set_get.c ${L}/tables.c
    ${L}/takehiro.c ${L}/util.c ${L}/vbrquantize.c ${L}/version.c ${L}/mpglib_interface.c)

if(CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64|AMD64|i.86")
    target_sources(mp3lame PRIVATE ${L}/vector/xmm_quantize_sub.c)
    target_compile_definitions(mp3lame PRIVATE HAVE_XMMINTRIN_H MIN_ARCH_SSE)
endif()

target_include_directories(mp3lame PRIVATE
    ${CMAKE_CURRENT_LIST_DIR}
    ${LAME_SOURCE_DIR}
    ${LAME_SOURCE_DIR}/include
    ${L})
target_compile_definitions(mp3lame PRIVATE HAVE_CONFIG_H)
if(NOT MSVC)
    target_compile_options(mp3lame PRIVATE -w)
endif()

install(TARGETS mp3lame ARCHIVE DESTINATION lib)
install(FILES ${LAME_SOURCE_DIR}/include/lame.h DESTINATION include/lame)
