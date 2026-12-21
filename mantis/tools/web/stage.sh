#!/bin/bash
# Stage a web export for hosting: every file but index.html moves into a folder named by the
# content hash, so a CDN that caches by path never serves a stale main.js next to a new runtime,
# and tools/web/scale.js is inlined ahead of main.js.
#   tools/web/stage.sh EXPORT_DIR OUT_DIR
set -euo pipefail
src=$(cd "$1" && pwd)
mkdir -p "$2"
out=$(cd "$2" && pwd)
here=$(cd "$(dirname "$0")" && pwd)
rm -rf "$out"
mkdir -p "$out"
hash=$(cd "$src" && find . -type f ! -name index.html | sort | xargs sha256sum | sha256sum | cut -c1-10)
mkdir "$out/$hash"
(cd "$src" && find . -mindepth 1 -maxdepth 1 ! -name index.html -exec cp -r {} "$out/$hash/" \;)
python3 - "$src/index.html" "$out/index.html" "$hash" "$here/scale.js" <<'PY'
import sys
src, dst, h, scale = sys.argv[1:]
html = open(src).read()
html = html.replace('./style.css', f'./{h}/style.css').replace('./main.js', f'./{h}/main.js')
tag = '<script type="module" src="./' + h + '/main.js"></script>'
assert tag in html, 'main.js script tag not found'
html = html.replace(tag, '<script>\n' + open(scale).read() + '</script>\n  ' + tag)
open(dst, 'w').write(html)
PY
echo "$out ($hash)"
