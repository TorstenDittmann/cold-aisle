#!/bin/bash
# Compile the shaders here (front.glsl, monitor.glsl, post.glsl) into Assets/Prepared with Mantis's own `prepare`, in a scratch
# project: the game keeps its hand-written manifest, so it cannot be prepared in place. Needs
# glslangValidator and spirv-cross on PATH, and MANTIS_ROOT pointing at a Mantis checkout.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
game=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/Art" "$work/Assets"
cp "$here"/*.glsl "$here/prepare.json" "$work/Art/"
echo '{}' > "$work/Assets/manifest.json"
cat > "$work/Game.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><ProjectReference Include="$MANTIS_ROOT/src/Mantis.Game/Mantis.Game.csproj" /></ItemGroup>
</Project>
XML
dotnet "$MANTIS_ROOT/src/Mantis.Cli/bin/Release/net10.0/mantis.dll" prepare --project "$work" >/dev/null
rm -f "$game"/Assets/Prepared/*.surface "$game"/Assets/Prepared/*.screen
cp "$work"/Assets/Prepared/*.surface "$work"/Assets/Prepared/*.screen "$game/Assets/Prepared/"
python3 - "$game/Assets/manifest.json" "$work/Assets/manifest.json" <<'PY'
import json, sys
path, prepared = sys.argv[1], sys.argv[2]
manifest = json.load(open(path))
made = json.load(open(prepared))
for key in ("surfaces", "screens"):
    manifest[key] = made.get(key, {})
with open(path, "w") as f:
    json.dump(manifest, f, indent=2)
    f.write("\n")
PY
python3 -c "import json; m=json.load(open('$game/Assets/manifest.json')); print(m['surfaces'], m['screens'])"
