// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using MonoGame.Framework.Content.Pipeline;

namespace MonoGame.Effect;

// The process side of the vkd3d-shader effect compiler (Tools/MonoGame.Effect.Compiler/Effect/Vkd3dShaderCompiler.cs).
internal static partial class Vkd3dShaderCompiler
{
    static partial void RunCompiler(string arguments, ref int exitCode, ref string stdout, ref string stderr, ref bool ran)
    {
        exitCode = ToolRunner.Vkd3d(arguments, out stdout, out stderr);
        ran = true;
    }
}
