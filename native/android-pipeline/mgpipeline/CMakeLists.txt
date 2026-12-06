# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Builds libmgpipeline.so (native/pipeline) for Android with the NDK.
# The desktop builds use premake (native/pipeline/premake5.lua); this file
# only exists because premake has no Android NDK generator.

cmake_minimum_required(VERSION 3.16)
project(mgpipeline CXX)

set(MG_ROOT ${CMAKE_CURRENT_LIST_DIR}/../../..)

add_library(mgpipeline SHARED ${MG_ROOT}/native/pipeline/mgcp_texture.cpp)

target_include_directories(mgpipeline PRIVATE
    ${MG_ROOT}/native/pipeline/include
    ${MG_ROOT}/native/monogame/include
    ${MG_ROOT}/external/stb)

target_compile_definitions(mgpipeline PRIVATE
    DLL_EXPORT
    STB_IMAGE_IMPLEMENTATION
    STB_IMAGE_WRITE_IMPLEMENTATION
    STB_IMAGE_RESIZE_IMPLEMENTATION)

set_target_properties(mgpipeline PROPERTIES
    CXX_STANDARD 17
    CXX_STANDARD_REQUIRED ON)
