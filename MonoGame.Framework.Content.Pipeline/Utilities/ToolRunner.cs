// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using System.ComponentModel;
using System.Diagnostics;

namespace MonoGame.Framework.Content.Pipeline;

/// <summary>
/// Runs the command line tools the pipeline depends on (ffmpeg, ffprobe, crunch, basisu and, on
/// Android, the mgvkd3d HLSL compiler).
/// </summary>
/// <remarks>
/// On desktop this simply forwards to the MonoGame.Tool.* packages. On Android the tools come from
/// <see cref="PipelineNativeLibraries"/>, and because Android 10+ doesn't let apps exec() files they
/// wrote themselves (W^X), they are started through the system dynamic linker when a direct start
/// is refused: <c>/system/bin/linker64 /path/to/ffmpeg args...</c>.
/// </remarks>
internal static class ToolRunner
{
    private static bool _useLinker;

    public static int FFmpeg(string arguments, out string stdout, out string stderr, string? stdin = null, string? workingDirectory = null) =>
        AndroidPlatform.IsAndroid
            ? RunAndroid("ffmpeg", arguments, out stdout, out stderr, stdin, workingDirectory)
            : MonoGame.Tool.FFmpeg.Run(arguments, out stdout, out stderr, stdin, workingDirectory);

    public static int FFprobe(string arguments, out string stdout, out string stderr, string? stdin = null, string? workingDirectory = null) =>
        AndroidPlatform.IsAndroid
            ? RunAndroid("ffprobe", arguments, out stdout, out stderr, stdin, workingDirectory)
            : MonoGame.Tool.FFprobe.Run(arguments, out stdout, out stderr, stdin, workingDirectory);

    public static int Crunch(string arguments, out string stdout, out string stderr, string? stdin = null, string? workingDirectory = null) =>
        AndroidPlatform.IsAndroid
            ? RunAndroid("crunch", arguments, out stdout, out stderr, stdin, workingDirectory)
            : MonoGame.Tool.Crunch.Run(arguments, out stdout, out stderr, stdin, workingDirectory);

    public static int Basisu(string arguments, out string stdout, out string stderr, string? stdin = null, string? workingDirectory = null) =>
        AndroidPlatform.IsAndroid
            ? RunAndroid("basisu", arguments, out stdout, out stderr, stdin, workingDirectory)
            : MonoGame.Tool.Basisu.Run(arguments, out stdout, out stderr, stdin, workingDirectory);

    /// <summary>
    /// Runs mgvkd3d, the vkd3d-shader based HLSL compiler used instead of d3dcompiler on Android.
    /// </summary>
    public static int Vkd3d(string arguments, out string stdout, out string stderr) =>
        AndroidPlatform.IsAndroid
            ? RunAndroid("mgvkd3d", arguments, out stdout, out stderr, null, null)
            : throw new PlatformNotSupportedException("mgvkd3d is only available on Android.");

    private static int RunAndroid(string tool, string arguments, out string stdout, out string stderr, string? stdin, string? workingDirectory)
    {
        var path = AndroidNatives.Resolve(tool) ??
            throw new FileNotFoundException(
                $"The '{tool}' tool for Android {AndroidPlatform.Abi} could not be found. {AndroidNatives.DescribeSearchLocations()}");

        if (!_useLinker)
        {
            try
            {
                return Run(path, arguments, out stdout, out stderr, stdin, workingDirectory);
            }
            catch (Win32Exception)
            {
                // EACCES: the app targets API 29+ on Android 10+, fall back to the linker.
                _useLinker = true;
            }
        }

        return Run(AndroidPlatform.Linker, $"\"{path}\" {arguments}", out stdout, out stderr, stdin, workingDirectory);
    }

    private static int Run(string fileName, string arguments, out string stdout, out string stderr, string? stdin, string? workingDirectory)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
            processInfo.WorkingDirectory = workingDirectory;

        using var process = new Process { StartInfo = processInfo };
        process.Start();

        // Read both streams on their own threads, reading one to the end
        // can deadlock when the other one's buffer fills up.
        var stdoutTemp = string.Empty;
        var stderrTemp = string.Empty;
        var stdoutThread = new Thread(() => stdoutTemp = ReadAll(process.StandardOutput.BaseStream));
        var stderrThread = new Thread(() => stderrTemp = ReadAll(process.StandardError.BaseStream));
        stdoutThread.Start();
        stderrThread.Start();

        if (stdin != null)
            process.StandardInput.Write(stdin);

        // Make sure interactive prompts don't block.
        process.StandardInput.Close();

        process.WaitForExit();
        stdoutThread.Join();
        stderrThread.Join();

        stdout = stdoutTemp;
        stderr = stderrTemp;
        return process.ExitCode;
    }

    private static string ReadAll(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return System.Text.Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }
}
