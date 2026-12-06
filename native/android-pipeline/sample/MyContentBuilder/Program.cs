using MonoGame.Framework.Content.Pipeline.Builder;

// A MonoGame Content Builder project: builds every file in the "Content" folder
// into .xnb files in "bin/Content", for the platform given with -p.
//
// Arguments (all optional):
//   build                    build the content (default when no arguments are given)
//   --workingDir <folder>    folder the other paths are relative to (default: this project's folder if it
//                            can be found, otherwise the current directory)
//   -s <folder>              source folder (default: Content)
//   -o <folder>              output folder (default: bin/Content)
//   -i <folder>              intermediate folder (default: obj/Content)
//   -p <platform>            target platform: Android, DesktopGL, iOS, ... (default here: Android)
//   -l <level>               log level: Debug, Info, Warning, Error

if (args.Length == 0)
    args = ["build", "-p", "Android"];

if (!args.Contains("--workingDir") && FindProjectDirectory() is string projectDir)
    args = [.. args, "--workingDir", projectDir];

var builder = new Builder();
builder.Run(args);
Console.WriteLine($"Built: {builder.SucceededToBuild}, failed: {builder.FailedToBuild}");
return builder.FailedToBuild > 0 ? 1 : 0;

// The folder that contains the Content folder: the current directory, or a parent
// of the folder this program runs from (IDEs often run it from bin/...).
static string? FindProjectDirectory()
{
    foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
    {
        for (var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Content")))
                return dir.FullName;
        }
    }
    return null;
}

public class Builder : ContentBuilder
{
    public override IContentCollection GetContentCollection()
    {
        var content = new ContentCollection();

        // Build everything, picking the importer and processor from the file extension.
        content.Include<WildcardRule>("*");

        // Examples of per-file settings:
        //
        // content.Include<WildcardRule>("Textures/*.png", contentProcessor: new TextureProcessor
        // {
        //     TextureFormat = TextureProcessorOutputFormat.Compressed, // ETC on Android
        //     GenerateMipmaps = true,
        // });
        //
        // content.IncludeCopy<WildcardRule>("Data/*.json"); // copied as is
        // content.Exclude<WildcardRule>("Raw/*");

        return content;
    }
}
