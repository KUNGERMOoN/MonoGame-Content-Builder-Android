# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Builds mgvkd3d: a small command line HLSL compiler around vkd3d-shader
# (Wine's LGPL HLSL compiler), used by the MonoGame effect compiler where
# Microsoft's d3dcompiler is not available (Android). It runs as a separate
# process so that a crash on HLSL vkd3d-shader doesn't support can't take
# down the app hosting the content pipeline.
#
# vkd3d upstream builds with autotools; this file replaces that for the
# library subset we need so it can be cross compiled with the Android NDK
# (and also built natively for testing on desktop).
#
# Required: -DVKD3D_SOURCE_DIR=<vkd3d checkout>, bison/flex (or win_bison/win_flex) and perl.

cmake_minimum_required(VERSION 3.16)
project(mgvkd3d C)

set(VKD3D_SOURCE_DIR "" CACHE PATH "Path to the vkd3d source tree")
set(VKD3D_VERSION_STRING "2.2" CACHE STRING "vkd3d version reported by the library")
set(SPIRV_HEADERS_DIR "" CACHE PATH "Path to a KhronosGroup/SPIRV-Headers checkout")
if(NOT EXISTS "${VKD3D_SOURCE_DIR}/libs/vkd3d-shader/hlsl.y")
    message(FATAL_ERROR "VKD3D_SOURCE_DIR does not point to a vkd3d source tree")
endif()
if(NOT EXISTS "${SPIRV_HEADERS_DIR}/include/spirv/unified1/spirv.h")
    message(FATAL_ERROR "SPIRV_HEADERS_DIR does not point to a SPIRV-Headers checkout")
endif()

find_program(BISON_EXECUTABLE NAMES bison win_bison REQUIRED)
find_program(FLEX_EXECUTABLE NAMES flex win_flex REQUIRED)
find_program(PERL_EXECUTABLE NAMES perl REQUIRED)

set(SHADER_DIR ${VKD3D_SOURCE_DIR}/libs/vkd3d-shader)
set(GEN_DIR ${CMAKE_CURRENT_BINARY_DIR}/gen)
file(MAKE_DIRECTORY ${GEN_DIR})

# --- Generated sources -----------------------------------------------------

set(FLEX_FLAGS)
if(MSVC)
    # win_flex: use <io.h> instead of <unistd.h>.
    list(APPEND FLEX_FLAGS --wincompat)
endif()

set(GENERATED_SOURCES)
foreach(parser hlsl preproc)
    add_custom_command(
        OUTPUT ${GEN_DIR}/${parser}.tab.c ${GEN_DIR}/${parser}.tab.h
        COMMAND ${BISON_EXECUTABLE} -d -o ${GEN_DIR}/${parser}.tab.c ${SHADER_DIR}/${parser}.y
        DEPENDS ${SHADER_DIR}/${parser}.y
        COMMENT "BISON ${parser}.y")
    add_custom_command(
        OUTPUT ${GEN_DIR}/${parser}.yy.c
        COMMAND ${FLEX_EXECUTABLE} ${FLEX_FLAGS} -o ${GEN_DIR}/${parser}.yy.c ${SHADER_DIR}/${parser}.l
        DEPENDS ${SHADER_DIR}/${parser}.l ${GEN_DIR}/${parser}.tab.h
        COMMENT "FLEX ${parser}.l")
    list(APPEND GENERATED_SOURCES ${GEN_DIR}/${parser}.tab.c ${GEN_DIR}/${parser}.yy.c)
endforeach()

add_custom_command(
    OUTPUT ${GEN_DIR}/spirv_grammar.h
    COMMAND ${PERL_EXECUTABLE} -w ${SHADER_DIR}/make_spirv
            ${VKD3D_SOURCE_DIR}/include/private/spirv.core.grammar.json > ${GEN_DIR}/spirv_grammar.h
    DEPENDS ${SHADER_DIR}/make_spirv ${VKD3D_SOURCE_DIR}/include/private/spirv.core.grammar.json
    COMMENT "PERL make_spirv")
list(APPEND GENERATED_SOURCES ${GEN_DIR}/spirv_grammar.h)

# Upstream generates these with widl; idl2h.pl covers the subset vkd3d-shader needs.
foreach(idl vkd3d_d3dx9shader vkd3d_d3dcommon)
    add_custom_command(
        OUTPUT ${GEN_DIR}/${idl}.h
        COMMAND ${PERL_EXECUTABLE} -w ${CMAKE_CURRENT_LIST_DIR}/idl2h.pl
                ${VKD3D_SOURCE_DIR}/include/${idl}.idl > ${GEN_DIR}/${idl}.h
        DEPENDS ${CMAKE_CURRENT_LIST_DIR}/idl2h.pl ${VKD3D_SOURCE_DIR}/include/${idl}.idl
        COMMENT "IDL2H ${idl}.idl")
    list(APPEND GENERATED_SOURCES ${GEN_DIR}/${idl}.h)
endforeach()

file(WRITE ${GEN_DIR}/vkd3d_version.h "#define VKD3D_VCS_ID \" (MonoGame build)\"\n")

# --- config.h ----------------------------------------------------------------

include(CheckCSourceCompiles)
include(CheckIncludeFile)
include(CheckSymbolExists)

check_c_source_compiles("int main(void){return __builtin_popcount(3);}" HAVE_BUILTIN_POPCOUNT)
check_c_source_compiles("int main(void){return __builtin_clz(3);}" HAVE_BUILTIN_CLZ)
check_c_source_compiles("int main(void){return __builtin_ctz(3);}" HAVE_BUILTIN_CTZ)
check_c_source_compiles("int main(void){unsigned a=1,b=2,c;return __builtin_add_overflow(a,b,&c);}" HAVE_BUILTIN_ADD_OVERFLOW)
check_c_source_compiles("int main(void){int i=0;return __sync_add_and_fetch(&i,1);}" HAVE_SYNC_ADD_AND_FETCH)
check_c_source_compiles("int main(void){int i=0;return __sync_bool_compare_and_swap(&i,0,1);}" HAVE_SYNC_BOOL_COMPARE_AND_SWAP)
check_c_source_compiles("int main(void){int i=0;return __atomic_exchange_n(&i,1,__ATOMIC_SEQ_CST);}" HAVE_ATOMIC_EXCHANGE_N)
check_include_file(pthread.h HAVE_PTHREAD_H)
check_include_file(dlfcn.h HAVE_DLFCN_H)
if(NOT WIN32)
    set(CMAKE_REQUIRED_DEFINITIONS -D_GNU_SOURCE)
    check_symbol_exists(gettid "unistd.h" HAVE_GETTID)
    check_c_source_compiles("#include <pthread.h>\nint main(void){return pthread_setname_np(pthread_self(),\"x\");}" HAVE_PTHREAD_SETNAME_NP_2)
    unset(CMAKE_REQUIRED_DEFINITIONS)
endif()
configure_file(${CMAKE_CURRENT_LIST_DIR}/config.h.in ${GEN_DIR}/config.h)

# --- Library -----------------------------------------------------------------

# (libs/vkd3d-common/blob.c is only used by the d3d12 front-ends and needs widl generated headers.)
set(VKD3D_SOURCES
    ${VKD3D_SOURCE_DIR}/libs/vkd3d-common/debug.c
    ${VKD3D_SOURCE_DIR}/libs/vkd3d-common/error.c
    ${VKD3D_SOURCE_DIR}/libs/vkd3d-common/memory.c
    ${VKD3D_SOURCE_DIR}/libs/vkd3d-common/string.c
    ${SHADER_DIR}/checksum.c
    ${SHADER_DIR}/d3d_asm.c
    ${SHADER_DIR}/d3dbc.c
    ${SHADER_DIR}/dxbc.c
    ${SHADER_DIR}/dxil.c
    ${SHADER_DIR}/fx.c
    ${SHADER_DIR}/glsl.c
    ${SHADER_DIR}/hlsl.c
    ${SHADER_DIR}/hlsl_codegen.c
    ${SHADER_DIR}/hlsl_constant_ops.c
    ${SHADER_DIR}/ir.c
    ${SHADER_DIR}/msl.c
    ${SHADER_DIR}/spirv.c
    ${SHADER_DIR}/tpf.c
    ${SHADER_DIR}/vkd3d_shader_main.c)

add_executable(mgvkd3d ${CMAKE_CURRENT_LIST_DIR}/mgvkd3d.c ${VKD3D_SOURCES} ${GENERATED_SOURCES})

target_include_directories(mgvkd3d PRIVATE
    ${GEN_DIR}
    ${VKD3D_SOURCE_DIR}/include
    ${VKD3D_SOURCE_DIR}/include/private
    ${SHADER_DIR}
    ${SPIRV_HEADERS_DIR}/include)

target_compile_definitions(mgvkd3d PRIVATE
    HAVE_SPIRV_UNIFIED1_SPIRV_H
    HAVE_SPIRV_UNIFIED1_GLSL_STD_450_H
    LIBVKD3D_SHADER_SOURCE
    VKD3D_DEBUG_ENV=VKD3D_SHADER_DEBUG
    HAVE_CONFIG_H)

if(MSVC)
    target_compile_definitions(mgvkd3d PRIVATE _CRT_SECURE_NO_WARNINGS _CRT_NONSTDC_NO_DEPRECATE)
    target_compile_options(mgvkd3d PRIVATE /W2)
else()
    target_compile_definitions(mgvkd3d PRIVATE _GNU_SOURCE)
    target_compile_options(mgvkd3d PRIVATE -Wno-unused-parameter -Wno-sign-compare -Wno-switch)
    find_library(MATH_LIBRARY m)
    if(MATH_LIBRARY)
        target_link_libraries(mgvkd3d PRIVATE ${MATH_LIBRARY})
    endif()
endif()

set_target_properties(mgvkd3d PROPERTIES C_STANDARD 11)
