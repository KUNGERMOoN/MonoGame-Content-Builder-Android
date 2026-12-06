// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MonoGame.Effect
{
    /// <summary>
    /// Compiles HLSL with vkd3d-shader (Wine's open source HLSL compiler) instead of Microsoft's
    /// d3dcompiler, which doesn't exist on Android.
    /// </summary>
    /// <remarks>
    /// The compiler is the mgvkd3d tool (native/android-pipeline/vkd3d), run as a separate process so
    /// that HLSL vkd3d-shader can't handle fails the effect instead of crashing the app the content
    /// pipeline runs in. The content pipeline implements <see cref="RunCompiler"/>; mgfxc doesn't use
    /// vkd3d-shader.
    /// </remarks>
    internal static partial class Vkd3dShaderCompiler
    {
        private static readonly Regex _messageRegex = new(
            @"^(?<file>.*?):(?<line>\d+):(?<column>\d+): (?<kind>[EW])(?<code>\d+): (?<message>.*)$",
            RegexOptions.Compiled);

        // #line 12 "C:\\Effects\\Common.fxh"  (CppNet escapes the file name)
        private static readonly Regex _lineDirectiveRegex = new(
            @"^\s*#\s*line\s+(?<line>\d+)(?:\s+""(?<file>(?:[^""\\]|\\.)*)"")?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly record struct SourcePosition(string? File, int Line);

        // ": register(vs, c0)", ": register(ps_3_0, s1)"
        private static readonly Regex _targetRegisterRegex = new(
            @":\s*register\s*\(\s*(?<stage>vs|ps)(?:_\w+)?\s*,\s*(?<register>[a-zA-Z]+\d+)\s*\)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// True when effects should be compiled with vkd3d-shader.
        /// </summary>
        public static bool ShouldUse => IsAndroid;

        private static bool IsAndroid
        {
            get
            {
                if (OperatingSystem.IsAndroid())
                    return true;
                try
                {
                    // Some hosts report Android as Linux.
                    return OperatingSystem.IsLinux() && File.Exists("/system/bin/linker64") && Directory.Exists("/system/app");
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Runs the mgvkd3d tool with <paramref name="arguments"/>. Implemented by the content pipeline,
        /// which knows where the tool is; <paramref name="ran"/> stays false when there's no implementation.
        /// </summary>
        static partial void RunCompiler(string arguments, ref int exitCode, ref string stdout, ref string stderr, ref bool ran);

        /// <summary>
        /// Compiles one shader entry point.
        /// </summary>
        /// <param name="source">The preprocessed HLSL source.</param>
        /// <param name="sourceName">File name used in messages.</param>
        /// <param name="entryPoint">The shader function.</param>
        /// <param name="profile">D3DCompile style profile, e.g. "vs_3_0" or "ps_4_0_level_9_1".</param>
        /// <param name="backwardsCompatibility">Equivalent of D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY.</param>
        /// <param name="messages">Errors and warnings, in the fxc "file(line,col): error X: text" format.</param>
        /// <returns>The shader bytecode (Direct3D 9 bytecode for SM 1-3, DXBC otherwise), or null on failure.</returns>
        public static byte[]? Compile(string source, string sourceName, string entryPoint, string profile, bool backwardsCompatibility, out string messages)
        {
            var temp = Path.Combine(Path.GetTempPath(), "mgvkd3d-" + Guid.NewGuid().ToString("N"));
            var input = temp + ".hlsl";
            var output = temp + ".bin";
            try
            {
                source = StripLineDirectives(source, out var positions);
                File.WriteAllText(input, ApplyTargetRegisters(source, profile), new UTF8Encoding(false));

                var arguments = new StringBuilder()
                    .Append("-E ").Append(Quote(entryPoint))
                    .Append(" -T ").Append(Quote(profile))
                    .Append(" --name ").Append(Quote(string.IsNullOrEmpty(sourceName) ? "shader.fx" : sourceName));
                if (backwardsCompatibility)
                    arguments.Append(" --backcompat");
                arguments.Append(' ').Append(Quote(input)).Append(' ').Append(Quote(output));

                int exitCode = -1;
                string stdout = string.Empty, stderr = string.Empty;
                bool ran = false;
                RunCompiler(arguments.ToString(), ref exitCode, ref stdout, ref stderr, ref ran);
                if (!ran)
                    throw new PlatformNotSupportedException("The vkd3d-shader HLSL compiler is only available in the content pipeline on Android.");

                messages = ToFxcFormat(stdout, positions);

                if (exitCode == 0 && File.Exists(output))
                    return File.ReadAllBytes(output);

                var name = string.IsNullOrEmpty(sourceName) ? entryPoint : sourceName;
                if (exitCode == 1)
                {
                    if (string.IsNullOrWhiteSpace(messages))
                        messages = $"{name}: error: vkd3d-shader failed to compile '{entryPoint}' ({profile}). {stderr.Trim()}";
                }
                else
                {
                    // 128 + N: killed by signal N (e.g. 139 = SIGSEGV, 134 = SIGABRT).
                    var what = exitCode > 128
                        ? "crashed (signal " + (exitCode - 128).ToString(CultureInfo.InvariantCulture) + ")"
                        : "failed with exit code " + exitCode.ToString(CultureInfo.InvariantCulture);
                    messages += string.Format(CultureInfo.InvariantCulture,
                        "{0}: error: the HLSL compiler (vkd3d-shader) {1} while compiling '{2}' ({3}). " +
                        "The shader probably uses a feature vkd3d-shader doesn't support yet. {4}",
                        name, what, entryPoint, profile, stderr.Trim());
                }
                return null;
            }
            finally
            {
                TryDelete(input);
                TryDelete(output);
            }
        }

        // vkd3d-shader ignores #line directives (and warns about each one), so its messages would point
        // into the preprocessed text. Blank them out, which keeps the line numbering, and remember which
        // file and line each line of the preprocessed text came from.
        private static string StripLineDirectives(string source, out SourcePosition[] positions)
        {
            var lines = source.Split('\n');
            positions = new SourcePosition[lines.Length + 1];
            string? file = null;
            var next = 1;
            for (var i = 0; i < lines.Length; i++)
            {
                var match = _lineDirectiveRegex.Match(lines[i]);
                if (match.Success && int.TryParse(match.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line))
                {
                    next = line;
                    if (match.Groups["file"].Success)
                        file = match.Groups["file"].Value.Replace("\\\\", "\\").Replace("\\\"", "\"");
                    positions[i + 1] = new SourcePosition(file, next);
                    lines[i] = string.Empty;
                    continue;
                }
                positions[i + 1] = new SourcePosition(file, next++);
            }
            return string.Join('\n', lines);
        }

        // fxc applies "register(vs, c0)" and "register(ps_3_0, s1)" only when compiling for that shader
        // type, and vkd3d-shader doesn't support such target specific reservations. Keep the ones for the
        // stage being compiled as plain register() reservations and drop the others, which is what fxc does.
        private static string ApplyTargetRegisters(string source, string profile)
        {
            var stage = profile.Length >= 2 ? profile.Substring(0, 2) : profile;
            return _targetRegisterRegex.Replace(source, match =>
                string.Equals(match.Groups["stage"].Value, stage, StringComparison.OrdinalIgnoreCase)
                    ? ": register(" + match.Groups["register"].Value + ")"
                    : string.Empty);
        }

        private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // vkd3d: "file.fx:12:5: E5017: message"  ->  fxc: "file.fx(12,5): error E5017: message"
        private static string ToFxcFormat(string messages, SourcePosition[] positions)
        {
            var builder = new StringBuilder();
            foreach (var text in messages.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var match = _messageRegex.Match(text);
                if (!match.Success)
                {
                    builder.AppendLine(text);
                    continue;
                }

                var file = match.Groups["file"].Value;
                var line = match.Groups["line"].Value;
                if (int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && number < positions.Length)
                {
                    var position = positions[number];
                    file = position.File ?? file;
                    line = position.Line.ToString(CultureInfo.InvariantCulture);
                }

                var kind = match.Groups["kind"].Value == "E" ? "error" : "warning";
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"{file}({line},{match.Groups["column"].Value}): " +
                    $"{kind} {match.Groups["kind"].Value}{match.Groups["code"].Value}: {match.Groups["message"].Value}");
            }
            return builder.ToString();
        }
    }
}
