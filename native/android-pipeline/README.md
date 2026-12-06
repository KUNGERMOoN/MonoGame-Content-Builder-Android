# MonoGame Content Builder for Android

This folder lets you run MonoGame's Content Builder on an Android device, inside an
on-device .NET IDE such as C# Shell. It works the same way as on desktop: a console
project with a `ContentBuilder` subclass turns the files in a `Content` folder into
`.xnb` files.

## What's in the package

| Path | Contents |
|---|---|
| `lib/` | The managed assemblies to reference. `MonoGame.Framework.Content.Pipeline.dll` has the Android native libraries and tools embedded and extracts them when it first runs. |
| `native/<abi>/` | The same native libraries and tools as loose files. You don't need these unless you want to load the natives from a folder you choose (see [Native libraries](#native-libraries)). |
| `sample/MyContentBuilder/` | A ready-to-run Content Builder project that references `lib/`. |

## Using it in C# Shell

1. Copy the whole `MonoGame.ContentBuilder.Android` folder to the phone, keeping its layout.
2. Open `sample/MyContentBuilder` as a project. To use your own project instead, add a
   reference to every `.dll` in `lib/`. Referencing only the pipeline doesn't work,
   because the IDE has to load its dependencies too.
3. Put your assets in the project's `Content` folder.
4. Run the project. The `.xnb` files are written under `bin/Content`, next to `Content`.

The sample builds for Android when it gets no arguments. To change that, pass Content
Builder arguments such as `build -p DesktopGL -l Debug`. `Program.cs` lists them.
Builds are incremental: the next run only rebuilds the files that changed.

## What it can build

| Content | Files | Done by |
|---|---|---|
| Textures | png, jpg, bmp, tga, gif, dds, ... | `libmgpipeline.so` (stb_image) |
| Texture compression | ETC1/ETC2 (the Android default), DXT | `crunch` |
| | ASTC, PVRTC | `basisu` |
| Sprite fonts | `.spritefont` | `libfreetype.so` |
| Effects | `.fx`, for OpenGL platforms (Android, iOS, DesktopGL) | `mgvkd3d` compiles the HLSL, `libmojoshader.so` turns it into GLSL |
| Audio | wav, mp3, ogg, wma | `ffmpeg`, `ffprobe` |
| Video | mp4 | `ffprobe` |
| Models | fbx, obj, dae, blend, gltf, x, 3ds, ... | `libassimp.so` |
| XML | `.xml` (IntermediateSerializer) | managed code |

Font names are looked up in the spritefont's own folder first, then in Android's
system fonts (`/system/fonts`: Roboto, NotoSans*, DroidSans*, ...).

## Effects

On desktop, `fxc` (Microsoft's d3dcompiler) compiles HLSL. It doesn't exist on
Android, so this package uses vkd3d-shader, Wine's open source HLSL compiler, built as
the `mgvkd3d` tool. The things to know about it:

- Effects built with it work the same way, but the shader code isn't identical to
  what `fxc` produces, and it's often larger because vkd3d-shader optimizes less.
- It runs in its own process. If it fails on HLSL it doesn't support, that one effect
  fails to build with an error, and the IDE keeps running.
- It reports errors at the original `.fx`/`.fxh` file and line, in the same format
  as `fxc`.
- `register(vs, c0)` / `register(ps, s0)` reservations are handled the way `fxc`
  handles them, so effects written in the style of MonoGame's stock effects build.

Some HLSL that `fxc` accepts isn't supported by vkd3d-shader yet. Two examples are
writing to a vector component through a variable index (`v[i] = x`) and comparison
samplers in shader model 2/3. If an effect fails only on Android, the error message
names the feature.

## Limitations

- **Effects for DirectX and Vulkan platforms.** Building effects for `Windows`,
  `WindowsDX12` or `DesktopVK` needs d3dcompiler or DXC, and neither runs on Android.
- **ABIs.** The package contains the ABIs it was built for, normally `arm64-v8a`
  (phones) and `x86_64` (emulators).

## Native libraries

On first use, the pipeline extracts its embedded `<rid>.zip` (for example
`android-arm64.zip`) into the app's private files folder, under
`MonoGame/ContentPipeline/native`. It loads the shared libraries from there with
`dlopen`, and it runs `crunch`, `basisu`, `ffmpeg`, `ffprobe` and `mgvkd3d` from there
too.

Android 10 and later don't allow an app to start executables it has written. When
starting a tool directly fails, the pipeline starts it through the system dynamic
linker instead (`/system/bin/linker64 <tool> <args>`).

To load the natives from somewhere else, set one of these:

- The environment variable `MONOGAME_PIPELINE_NATIVE_DIR` to a folder holding
  `<abi>/lib*.so` or `lib*.so`.
- `MonoGame.Framework.Content.Pipeline.PipelineNativeLibraries.SearchDirectories`.
- The environment variable `MONOGAME_PIPELINE_CACHE_DIR` to choose where the natives
  are extracted.

Files outside the app's private storage are copied there before loading, because
shared storage can't hold executable code.

## Troubleshooting

- **See what each step does.** Run with `build -p Android -l Debug`.
- **"Could not load file or assembly 'YamlDotNet'" (or another library in `lib/`).**
  The IDE has a different version of that library loaded. Make sure the project
  references the DLLs from `lib/` rather than NuGet packages of the same names.
- **Songs report "Failed to convert using Medium quality".** This isn't Android
  specific. For a 44.1 kHz source, Medium asks the AAC encoder for 33,075 Hz, which
  the encoder doesn't support, so the builder falls back to Low. Desktop builds for
  Android do the same.

## Building the package

You need the Android NDK (r27 or later), CMake, Ninja, Git, Perl, bison and flex
(`win_bison`/`win_flex` on Windows), and the .NET SDK. Run these from bash (on
Windows, Git Bash works):

```sh
export ANDROID_NDK_ROOT=/path/to/ndk
native/android-pipeline/build.sh      # natives -> Artifacts/android-pipeline/native/<abi>
native/android-pipeline/package.sh    # package -> Artifacts/android-pipeline/MonoGame.ContentBuilder.Android
```

`build.sh` builds the native libraries and tools from the same sources as the
MonoGame.Library.* and MonoGame.Tool.* NuGet packages the pipeline uses on desktop.
There are two differences:

- vkd3d-shader replaces d3dcompiler.
- MojoShader gets two small patches (`patches/`) so it accepts the shader model 2
  bytecode that vkd3d-shader writes.

`package.sh` then does four things:

1. It builds AssimpNetter with a small Android fix (`patches/`).
2. It builds the pipeline with the natives embedded.
3. It assembles the package.
4. It generates the sample's project file.
