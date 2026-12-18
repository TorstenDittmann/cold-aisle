#!/bin/bash
# Compile tools/front/front.glsl into Assets/Prepared with Mantis's own `prepare`, in a scratch
# project: the game keeps its hand-written manifest, so it cannot be prepared in place. Needs
# glslangValidator and spirv-cross on PATH, and MANTIS_ROOT pointing at a Mantis checkout.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
game=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/Art" "$work/Assets"
cp "$here/front.glsl" "$here/prepare.json" "$work/Art/"
echo '{}' > "$work/Assets/manifest.json"
cat > "$work/Game.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><ProjectReference Include="$MANTIS_ROOT/src/Mantis.Game/Mantis.Game.csproj" /></ItemGroup>
</Project>
XML
dotnet "$MANTIS_ROOT/src/Mantis.Cli/bin/Release/net10.0/mantis.dll" prepare --project "$work" >/dev/null
surface=$(cd "$work/Assets/Prepared" && ls *.surface)
rm -f "$game"/Assets/Prepared/*.surface
cp "$work/Assets/Prepared/$surface" "$game/Assets/Prepared/"
python3 - "$game/Assets/manifest.json" "Prepared/$surface" <<'PY'
import json, sys
path, surface = sys.argv[1], sys.argv[2]
manifest = json.load(open(path))
manifest["surfaces"] = {"front": surface}
with open(path, "w") as f:
    json.dump(manifest, f, indent=2)
    f.write("\n")
PY
echo "front: $surface"
