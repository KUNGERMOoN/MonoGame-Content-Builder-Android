/* MonoGame - Copyright (C) MonoGame Foundation, Inc
 * This file is subject to the terms and conditions defined in
 * file 'LICENSE.txt', which is part of this source code package.
 *
 * mgvkd3d: compiles one HLSL entry point with vkd3d-shader.
 *
 * Used by MonoGame.Effect.Vkd3dShaderCompiler (Tools/MonoGame.Effect.Compiler)
 * where Microsoft's d3dcompiler isn't available. It's a separate process
 * rather than a library so that a crash on HLSL that vkd3d-shader doesn't
 * support only fails that effect instead of the app running the pipeline.
 *
 *   mgvkd3d -E <entry> -T <profile> [--name <source name>] [--backcompat]
 *           [--row-major] <input.hlsl> <output>
 *   mgvkd3d --version
 *
 * Shader model 1-3 profiles ("vs_3_0") produce Direct3D 9 bytecode, 4 and up
 * ("ps_4_0_level_9_1") produce DXBC. Errors and warnings are written to
 * stdout as "<name>:<line>:<column>: E<code>: <message>".
 *
 * Exit code: 0 compiled, 1 compile error, 2 bad arguments or I/O error.
 */

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "vkd3d_shader.h"

static int usage(void)
{
    fputs("usage: mgvkd3d -E <entry> -T <profile> [--name <source name>] [--backcompat] [--row-major] <input.hlsl> <output>\n"
          "       mgvkd3d --version\n", stderr);
    return 2;
}

static char *read_file(const char *path, size_t *size)
{
    FILE *f = fopen(path, "rb");
    char *data = NULL;
    long length;

    if (!f)
        return NULL;
    if (fseek(f, 0, SEEK_END) == 0 && (length = ftell(f)) >= 0 && fseek(f, 0, SEEK_SET) == 0
            && (data = malloc((size_t)length + 1)))
    {
        if (fread(data, 1, (size_t)length, f) == (size_t)length)
        {
            data[length] = 0;
            *size = (size_t)length;
        }
        else
        {
            free(data);
            data = NULL;
        }
    }
    fclose(f);
    return data;
}

static int write_file(const char *path, const void *data, size_t size)
{
    FILE *f = fopen(path, "wb");
    int ok;

    if (!f)
        return 0;
    ok = fwrite(data, 1, size, f) == size;
    return fclose(f) == 0 && ok;
}

int main(int argc, char **argv)
{
    const char *entry = NULL, *profile = NULL, *name = NULL, *input = NULL, *output = NULL;
    struct vkd3d_shader_hlsl_source_info hlsl_info;
    struct vkd3d_shader_compile_option options[3];
    struct vkd3d_shader_compile_info info;
    struct vkd3d_shader_code code = {0};
    unsigned int option_count = 0;
    int backcompat = 0, row_major = 0, ret, i;
    char *messages = NULL, *source;
    size_t source_size;

    for (i = 1; i < argc; ++i)
    {
        if (!strcmp(argv[i], "--version"))
        {
            printf("%s\n", vkd3d_shader_get_version(NULL, NULL));
            return 0;
        }
        else if (!strcmp(argv[i], "-E") && i + 1 < argc)
            entry = argv[++i];
        else if (!strcmp(argv[i], "-T") && i + 1 < argc)
            profile = argv[++i];
        else if (!strcmp(argv[i], "--name") && i + 1 < argc)
            name = argv[++i];
        else if (!strcmp(argv[i], "--backcompat"))
            backcompat = 1;
        else if (!strcmp(argv[i], "--row-major"))
            row_major = 1;
        else if (argv[i][0] == '-')
            return usage();
        else if (!input)
            input = argv[i];
        else if (!output)
            output = argv[i];
        else
            return usage();
    }
    if (!entry || !profile || strlen(profile) < 4 || !input || !output)
        return usage();

    if (!(source = read_file(input, &source_size)))
    {
        fprintf(stderr, "mgvkd3d: cannot read %s\n", input);
        return 2;
    }

    memset(&hlsl_info, 0, sizeof(hlsl_info));
    hlsl_info.type = VKD3D_SHADER_STRUCTURE_TYPE_HLSL_SOURCE_INFO;
    hlsl_info.entry_point = entry;
    hlsl_info.profile = profile;

    options[option_count].name = VKD3D_SHADER_COMPILE_OPTION_API_VERSION;
    options[option_count++].value = VKD3D_SHADER_API_VERSION_2_2;
    if (backcompat)
    {
        options[option_count].name = VKD3D_SHADER_COMPILE_OPTION_BACKWARD_COMPATIBILITY;
        options[option_count++].value = VKD3D_SHADER_COMPILE_OPTION_BACKCOMPAT_MAP_SEMANTIC_NAMES;
    }
    options[option_count].name = VKD3D_SHADER_COMPILE_OPTION_PACK_MATRIX_ORDER;
    options[option_count++].value = row_major
            ? VKD3D_SHADER_COMPILE_OPTION_PACK_MATRIX_ROW_MAJOR
            : VKD3D_SHADER_COMPILE_OPTION_PACK_MATRIX_COLUMN_MAJOR;

    memset(&info, 0, sizeof(info));
    info.type = VKD3D_SHADER_STRUCTURE_TYPE_COMPILE_INFO;
    info.next = &hlsl_info;
    info.source.code = source;
    info.source.size = source_size;
    info.source_type = VKD3D_SHADER_SOURCE_HLSL;
    /* "vs_3_0" -> shader model 3 */
    info.target_type = (profile[3] >= '1' && profile[3] <= '3')
            ? VKD3D_SHADER_TARGET_D3D_BYTECODE
            : VKD3D_SHADER_TARGET_DXBC_TPF;
    info.options = options;
    info.option_count = option_count;
    info.log_level = VKD3D_SHADER_LOG_WARNING;
    info.source_name = name ? name : input;

    ret = vkd3d_shader_compile(&info, &code, &messages);

    if (messages)
    {
        fputs(messages, stdout);
        vkd3d_shader_free_messages(messages);
    }
    fflush(stdout);

    if (ret < 0 || !code.code || !code.size)
    {
        if (ret >= 0)
            fputs("mgvkd3d: the compiler produced no code\n", stderr);
        ret = 1;
    }
    else if (!write_file(output, code.code, code.size))
    {
        fprintf(stderr, "mgvkd3d: cannot write %s\n", output);
        ret = 2;
    }
    else
    {
        ret = 0;
    }

    vkd3d_shader_free_shader_code(&code);
    free(source);
    return ret;
}
