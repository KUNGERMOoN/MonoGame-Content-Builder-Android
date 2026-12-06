// MonoGame - Copyright (C) MonoGame Foundation, Inc
// This file is subject to the terms and conditions defined in
// file 'LICENSE.txt', which is part of this source code package.

using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonoGame.Framework.Content.Pipeline;

/// <summary>
/// Controls where the content pipeline looks for its native libraries (FreeType, Assimp, MojoShader, ...)
/// and command line tools (ffmpeg, ffprobe, crunch, basisu, mgvkd3d) on Android.
/// </summary>
/// <remarks>
/// <para>
/// On desktop platforms the native dependencies come from NuGet packages and none of this is used.
/// On Android (for example when the content builder runs inside an on-device IDE) NuGet native assets
/// aren't available, so the pipeline resolves them itself, in this order:
/// </para>
/// <list type="number">
/// <item>The folder named by the <c>MONOGAME_PIPELINE_NATIVE_DIR</c> environment variable.</item>
/// <item><see cref="SearchDirectories"/>.</item>
/// <item>The folder of the pipeline assembly, <see cref="AppContext.BaseDirectory"/> and the current directory.</item>
/// <item>Binaries embedded in the pipeline assembly (Android builds of MonoGame.Framework.Content.Pipeline).</item>
/// </list>
/// <para>
/// In each folder the files can be placed directly, or in an ABI subfolder (<c>arm64-v8a</c>, <c>x86_64</c>),
/// <c>native/&lt;abi&gt;</c>, <c>lib/&lt;abi&gt;</c> or <c>runtimes/android-arm64/native</c>.
/// Android only allows loading and running code from app-private storage, so files found anywhere else
/// (e.g. on shared storage) are copied to <see cref="CacheDirectory"/> first.
/// </para>
/// </remarks>
public static class PipelineNativeLibraries
{
    /// <summary>Environment variable naming an extra folder with native binaries.</summary>
    public const string NativeDirectoryEnvironmentVariable = "MONOGAME_PIPELINE_NATIVE_DIR";

    /// <summary>Environment variable that overrides <see cref="CacheDirectory"/>.</summary>
    public const string CacheDirectoryEnvironmentVariable = "MONOGAME_PIPELINE_CACHE_DIR";

    /// <summary>
    /// Extra folders to search for native binaries before the default locations.
    /// </summary>
    public static List<string> SearchDirectories { get; } = [];

    /// <summary>
    /// App-private folder that native binaries are copied or extracted to before they are loaded or run.
    /// When <c>null</c> a folder in the app's data directory is used.
    /// </summary>
    public static string? CacheDirectory { get; set; }

    /// <summary>
    /// Returns <c>true</c> when the pipeline is running on Android.
    /// </summary>
    public static bool IsAndroid => AndroidPlatform.IsAndroid;

    /// <summary>
    /// Returns the full path of a native binary (e.g. <c>libassimp.so</c> or <c>ffmpeg</c>) for the current
    /// Android ABI, ready to be loaded or executed, or <c>null</c> if it can't be found.
    /// Always <c>null</c> on other platforms.
    /// </summary>
    /// <param name="fileName">The file name of the library or tool.</param>
    public static string? Find(string fileName) => AndroidPlatform.IsAndroid ? AndroidNatives.Resolve(fileName) : null;
}

internal static class AndroidPlatform
{
    public static readonly bool IsAndroid = Detect();

    private static bool Detect()
    {
        if (OperatingSystem.IsAndroid())
            return true;

        // Runtimes built for linux-bionic (e.g. some embedded CoreCLR hosts) report Linux.
        try
        {
            return OperatingSystem.IsLinux() &&
                (File.Exists("/system/bin/linker64") || File.Exists("/system/bin/linker")) &&
                Directory.Exists("/system/app");
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Android ABI name of the current process.</summary>
    public static string Abi => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.Arm64 => "arm64-v8a",
        Architecture.X64 => "x86_64",
        Architecture.Arm => "armeabi-v7a",
        Architecture.X86 => "x86",
        _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
    };

    /// <summary>.NET runtime identifier of the current process.</summary>
    public static string Rid => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.Arm64 => "android-arm64",
        Architecture.X64 => "android-x64",
        Architecture.Arm => "android-arm",
        Architecture.X86 => "android-x86",
        _ => "android-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
    };

    /// <summary>The system dynamic linker, used to start executables the app extracted itself.</summary>
    public static string Linker => Environment.Is64BitProcess ? "/system/bin/linker64" : "/system/bin/linker";
}

internal static class AndroidNatives
{
    // Native libraries the pipeline itself P/Invokes (DllImport/LibraryImport names).
    private static readonly string[] _pipelineLibraries = ["mgpipeline", "freetype", "mojoshader"];

    private const string EmbeddedResourcePrefix = "MonoGame.Pipeline.Natives.";

    private static readonly object _lock = new();
    private static readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);
    private static string? _extractedDirectory;
    private static bool _extractAttempted;
    private static string? _appDataDirectory;

#pragma warning disable CA2255 // The ModuleInitializer attribute should not be used in libraries
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
    {
        if (!AndroidPlatform.IsAndroid)
            return;

        try
        {
            NativeLibrary.SetDllImportResolver(typeof(AndroidNatives).Assembly, ResolveDllImport);
        }
        catch (InvalidOperationException)
        {
            // A resolver was already registered for this assembly.
        }

        EnsureTempDirectory();
    }

    private static IntPtr ResolveDllImport(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        var name = Path.GetFileName(libraryName);
        if (name.EndsWith(".so", StringComparison.Ordinal))
            name = name[..^3];
        else if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        if (name.StartsWith("lib", StringComparison.Ordinal))
            name = name[3..];

        if (Array.IndexOf(_pipelineLibraries, name) < 0)
            return IntPtr.Zero;

        var path = Resolve("lib" + name + ".so");
        if (path != null && NativeLibrary.TryLoad(path, out var handle))
            return handle;

        return IntPtr.Zero;
    }

    public static string? Resolve(string fileName)
    {
        lock (_lock)
        {
            if (!_resolved.TryGetValue(fileName, out var path))
            {
                path = ResolveCore(fileName);
                _resolved[fileName] = path;
            }
            return path;
        }
    }

    /// <summary>
    /// Describes where binaries were searched for, for error messages.
    /// </summary>
    public static string DescribeSearchLocations()
    {
        var dirs = string.Join(Environment.NewLine, GetCandidateDirectories().Select(d => "  " + d));
        return $"Searched for {AndroidPlatform.Abi} binaries in:{Environment.NewLine}{dirs}{Environment.NewLine}" +
            $"and in resources of {typeof(AndroidNatives).Assembly.GetName().Name} " +
            $"('{EmbeddedResourcePrefix}{AndroidPlatform.Rid}.zip' {(HasEmbeddedNatives() ? "present" : "not present")}).";
    }

    private static string? ResolveCore(string fileName)
    {
        foreach (var dir in GetCandidateDirectories())
        {
            string path;
            try
            {
                path = Path.Combine(dir, fileName);
                if (!File.Exists(path))
                    continue;
            }
            catch
            {
                continue;
            }

            return MakeLoadable(path);
        }

        var extracted = ExtractEmbeddedNatives();
        if (extracted != null)
        {
            var path = Path.Combine(extracted, fileName);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    private static IEnumerable<string> GetCandidateDirectories()
    {
        var roots = new List<string>();

        var env = Environment.GetEnvironmentVariable(PipelineNativeLibraries.NativeDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(env))
            roots.Add(env);

        roots.AddRange(PipelineNativeLibraries.SearchDirectories);

        try
        {
            var location = typeof(AndroidNatives).Assembly.Location;
            if (!string.IsNullOrEmpty(location))
                roots.Add(Path.GetDirectoryName(location)!);
        }
        catch
        {
        }

        roots.Add(AppContext.BaseDirectory);
        roots.Add(Environment.CurrentDirectory);

        var abi = AndroidPlatform.Abi;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
                continue;

            foreach (var dir in new[]
            {
                root,
                Path.Combine(root, abi),
                Path.Combine(root, "native", abi),
                Path.Combine(root, "lib", abi),
                Path.Combine(root, "runtimes", AndroidPlatform.Rid, "native"),
            })
            {
                if (seen.Add(dir))
                    yield return dir;
            }
        }
    }

    /// <summary>
    /// Android refuses to map code from shared storage (noexec) and, for apps targeting API 29+,
    /// to exec() anything outside of the APK, so copy files to app-private storage when needed.
    /// </summary>
    private static string MakeLoadable(string path)
    {
        var full = Path.GetFullPath(path);
        if (IsAppPrivate(full))
        {
            EnsureExecutable(full);
            return full;
        }

        var cacheRoot = GetCacheRoot();
        if (cacheRoot == null)
            return full;

        var sourceDir = Path.GetDirectoryName(full) ?? string.Empty;
        var dir = Path.Combine(cacheRoot, "copied-" + StableHash(sourceDir));
        Directory.CreateDirectory(dir);

        var target = Path.Combine(dir, Path.GetFileName(full));
        var source = new FileInfo(full);
        var existing = new FileInfo(target);
        if (!existing.Exists || existing.Length != source.Length || existing.LastWriteTimeUtc < source.LastWriteTimeUtc)
        {
            var temp = target + ".tmp" + Environment.ProcessId;
            File.Copy(full, temp, true);
            File.Move(temp, target, true);
        }

        EnsureExecutable(target);
        return target;
    }

    private static bool IsAppPrivate(string path) =>
        path.StartsWith("/data/", StringComparison.Ordinal) &&
        !path.StartsWith("/data/media/", StringComparison.Ordinal);

    private static bool HasEmbeddedNatives() =>
        typeof(AndroidNatives).Assembly.GetManifestResourceInfo(EmbeddedResourcePrefix + AndroidPlatform.Rid + ".zip") != null;

    /// <summary>
    /// Android builds of the pipeline carry the native binaries as an embedded zip per ABI,
    /// so referencing the managed assemblies is enough. Extract them once per assembly build.
    /// </summary>
    private static string? ExtractEmbeddedNatives()
    {
        if (_extractAttempted)
            return _extractedDirectory;
        _extractAttempted = true;

        var assembly = typeof(AndroidNatives).Assembly;
        var resourceName = EmbeddedResourcePrefix + AndroidPlatform.Rid + ".zip";
        if (assembly.GetManifestResourceInfo(resourceName) == null)
            return null;

        var cacheRoot = GetCacheRoot();
        if (cacheRoot == null)
            return null;

        var version = assembly.ManifestModule.ModuleVersionId.ToString("N")[..16];
        var target = Path.Combine(cacheRoot, $"{AndroidPlatform.Rid}-{version}");
        var marker = Path.Combine(target, ".complete");
        if (File.Exists(marker))
            return _extractedDirectory = target;

        var temp = target + ".tmp" + Environment.ProcessId;
        if (Directory.Exists(temp))
            Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);

        using (var stream = assembly.GetManifestResourceStream(resourceName)!)
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue;

                var file = Path.Combine(temp, entry.Name);
                entry.ExtractToFile(file, true);
                EnsureExecutable(file);
            }
        }
        File.WriteAllText(Path.Combine(temp, ".complete"), resourceName);

        try
        {
            if (Directory.Exists(target))
                Directory.Delete(target, true);
            Directory.Move(temp, target);
        }
        catch (IOException)
        {
            // Another process extracted it at the same time.
            if (!File.Exists(marker))
                throw;
            Directory.Delete(temp, true);
        }

        // Clean up extractions of older pipeline builds.
        foreach (var old in Directory.GetDirectories(cacheRoot, AndroidPlatform.Rid + "-*"))
        {
            if (old != target && !old.Contains(".tmp", StringComparison.Ordinal))
            {
                try { Directory.Delete(old, true); } catch { }
            }
        }

        return _extractedDirectory = target;
    }

    private static string? GetCacheRoot()
    {
        var configured = PipelineNativeLibraries.CacheDirectory ??
            Environment.GetEnvironmentVariable(PipelineNativeLibraries.CacheDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            Directory.CreateDirectory(configured);
            return configured;
        }

        var appData = GetAppDataDirectory();
        if (appData == null)
            return null;

        var dir = Path.Combine(appData, "MonoGame", "ContentPipeline", "native");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Finds a writable, app-private folder (where Android allows loading/executing code).
    /// </summary>
    private static string? GetAppDataDirectory()
    {
        if (_appDataDirectory != null)
            return _appDataDirectory;

        var candidates = new List<string?>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetEnvironmentVariable("HOME"),
            Environment.GetEnvironmentVariable("TMPDIR"),
        };

        var package = GetPackageName();
        if (package != null)
        {
            candidates.Add($"/data/user/0/{package}/files");
            candidates.Add($"/data/data/{package}/files");
        }

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !IsAppPrivate(Path.GetFullPath(candidate)))
                continue;
            if (IsWritable(candidate))
                return _appDataDirectory = candidate;
        }

        return null;
    }

    private static string? GetPackageName()
    {
        try
        {
            // The process name of an Android app is its package name (optionally ":process").
            var cmdline = File.ReadAllText("/proc/self/cmdline");
            var name = cmdline.Split('\0')[0].Split(':')[0].Trim();
            return name.Length > 0 && !name.Contains('/') ? name : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".mgcp-probe-" + Environment.ProcessId);
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The pipeline uses Path.GetTempFileName() a lot; make sure TMPDIR points somewhere writable.
    /// </summary>
    private static void EnsureTempDirectory()
    {
        try
        {
            if (IsWritable(Path.GetTempPath()))
                return;

            var appData = GetAppDataDirectory();
            if (appData == null)
                return;

            var tmp = Path.Combine(appData, "tmp");
            Directory.CreateDirectory(tmp);
            Environment.SetEnvironmentVariable("TMPDIR", tmp);
        }
        catch
        {
        }
    }

    private static void EnsureExecutable(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
            }
        }
        catch
        {
        }
    }

    private static string StableHash(string text)
    {
        // FNV-1a, string.GetHashCode() is randomized per process.
        ulong hash = 14695981039346656037UL;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }
}
