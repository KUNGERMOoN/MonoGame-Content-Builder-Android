#!/usr/bin/env bash
# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Assembles the Android Content Builder package from the natives built by
# build.sh:
#
#   lib/                       managed assemblies a Content Builder project references;
#                              MonoGame.Framework.Content.Pipeline.dll embeds the natives
#                              of every ABI in NATIVE_DIR and extracts them at runtime
#   native/<abi>/              the same natives as loose files (optional, see README)
#   sample/MyContentBuilder/   a Content Builder console project referencing lib/
#   README.md
#
# Requirements: git and the .NET SDK. Run build.sh first.
#
# Environment:
#   NATIVE_DIR    natives from build.sh (default: <repo>/Artifacts/android-pipeline/native)
#   PACKAGE_DIR   output folder (default: <repo>/Artifacts/android-pipeline/MonoGame.ContentBuilder.Android)
#   WORK_DIR      scratch folder (default: <repo>/Artifacts/android-pipeline/work)
#   SRC_DIR       where AssimpNetter is cloned (default: $WORK_DIR/src)
#   DOTNET        dotnet executable (default: dotnet)

set -euo pipefail

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
REPO_ROOT=$(cd "$SCRIPT_DIR/../.." && pwd)

NATIVE_DIR=${NATIVE_DIR:-$REPO_ROOT/Artifacts/android-pipeline/native}
PACKAGE_DIR=${PACKAGE_DIR:-$REPO_ROOT/Artifacts/android-pipeline/MonoGame.ContentBuilder.Android}
WORK_DIR=${WORK_DIR:-$REPO_ROOT/Artifacts/android-pipeline/work}
SRC_DIR=${SRC_DIR:-$WORK_DIR/src}
DOTNET=${DOTNET:-dotnet}

# Must match the AssimpNetter version MonoGame.Framework.Content.Pipeline.csproj references.
ASSIMPNET_URL=https://github.com/Saalvage/AssimpNetter
ASSIMPNET_TAG=v6.0.5.0

PIPELINE_PROJECT=$REPO_ROOT/MonoGame.Framework.Content.Pipeline/MonoGame.Framework.Content.Pipeline.csproj

log() { printf '\n\033[1;36m==> %s\033[0m\n' "$*"; }
die() { printf '\033[1;31merror: %s\033[0m\n' "$*" >&2; exit 1; }
npath() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi
}

abis=()
for dir in "$NATIVE_DIR"/*/; do
    [ -f "$dir/libmgpipeline.so" ] && abis+=("$(basename "$dir")")
done
[ ${#abis[@]} -gt 0 ] || die "No natives found in $NATIVE_DIR; run build.sh first"
log "ABIs: ${abis[*]}"

# --- AssimpNetter -----------------------------------------------------------
# The NuGet build throws "Cannot determine OS-specific implementation" on
# Android, which .NET reports as "ANDROID" rather than Linux.
log "Building AssimpNetter $ASSIMPNET_TAG with Android support"
assimpnet=$SRC_DIR/assimpnetter
if [ ! -d "$assimpnet/.git" ]; then
    mkdir -p "$SRC_DIR"
    git clone --filter=blob:none "$ASSIMPNET_URL" "$assimpnet"
fi
git -C "$assimpnet" rev-parse -q --verify "$ASSIMPNET_TAG^{commit}" >/dev/null || git -C "$assimpnet" fetch --tags origin
git -C "$assimpnet" -c advice.detachedHead=false checkout -f "$ASSIMPNET_TAG"
git -C "$assimpnet" apply --ignore-whitespace "$SCRIPT_DIR/patches/assimpnetter-android.patch"
# The project only signs under the .NET Framework MSBuild; sign explicitly so
# the strong name (PublicKeyToken 0d51b391f59f42a6) matches what the pipeline
# was compiled against.
(cd "$assimpnet/AssimpNet" && "$DOTNET" build AssimpNet.csproj -c Release -f net6.0 \
    -p:SignAssembly=true -p:AssemblyOriginatorKeyFile=AssimpKey.snk -p:GeneratePackageOnBuild=false \
    -nologo -v:minimal)
assimpnet_dll=$assimpnet/AssimpNet/bin/Release/net6.0/AssimpNetter.dll

# --- Content pipeline -------------------------------------------------------
log "Building MonoGame.Framework.Content.Pipeline with the Android natives embedded"
publish=$WORK_DIR/pipeline-publish
rm -rf "$publish"
props=(-c Release -p:DisableNativeBuild=True "-p:MonoGameAndroidNativesDir=$(npath "$NATIVE_DIR")")
"$DOTNET" build "$(npath "$PIPELINE_PROJECT")" "${props[@]}" -nologo -v:minimal
"$DOTNET" publish "$(npath "$PIPELINE_PROJECT")" "${props[@]}" --no-build -o "$(npath "$publish")" -nologo -v:minimal

# --- Package ----------------------------------------------------------------
log "Assembling $PACKAGE_DIR"
rm -rf "$PACKAGE_DIR"
mkdir -p "$PACKAGE_DIR/lib"

# Managed assemblies only: desktop natives (runtimes/) don't apply on Android.
cp "$publish"/*.dll "$PACKAGE_DIR/lib/"
cp -f "$assimpnet_dll" "$PACKAGE_DIR/lib/AssimpNetter.dll"
[ -f "$publish/MonoGame.Framework.Content.Pipeline.xml" ] && cp "$publish/MonoGame.Framework.Content.Pipeline.xml" "$PACKAGE_DIR/lib/"
[ -f "$publish/MonoGame.Framework.xml" ] && cp "$publish/MonoGame.Framework.xml" "$PACKAGE_DIR/lib/"

for abi in "${abis[@]}"; do
    mkdir -p "$PACKAGE_DIR/native/$abi"
    cp "$NATIVE_DIR/$abi"/* "$PACKAGE_DIR/native/$abi/"
done

cp "$SCRIPT_DIR/README.md" "$PACKAGE_DIR/README.md"

# Sample project, with one reference per assembly in lib/ (explicit references
# work with every project system, including ones that don't expand wildcards).
sample=$PACKAGE_DIR/sample/MyContentBuilder
mkdir -p "$sample"
cp -r "$SCRIPT_DIR/sample/MyContentBuilder/." "$sample/"
{
    cat <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RootNamespace>MyContentBuilder</RootNamespace>
    <!-- Folder holding the MonoGame Content Builder for Android assemblies. -->
    <MonoGamePipelineLib>../../lib</MonoGamePipelineLib>
  </PropertyGroup>

  <ItemGroup>
EOF
    for dll in "$PACKAGE_DIR"/lib/*.dll; do
        name=$(basename "$dll" .dll)
        printf '    <Reference Include="%s">\n      <HintPath>$(MonoGamePipelineLib)/%s.dll</HintPath>\n    </Reference>\n' "$name" "$name"
    done
    cat <<'EOF'
  </ItemGroup>

  <ItemGroup>
    <Compile Remove="Content/**;bin/**;obj/**" />
    <None Remove="Content/**;bin/**;obj/**" />
  </ItemGroup>

</Project>
EOF
} > "$sample/MyContentBuilder.csproj"

log "Done"
du -sh "$PACKAGE_DIR"/lib "$PACKAGE_DIR"/native/* 2>/dev/null || true
ls -la "$PACKAGE_DIR/lib"
