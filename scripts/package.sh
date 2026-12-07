#!/usr/bin/env bash
# Builds BaseCoverage in Release into out/ and makes the Thunderstore zip in dist/.
# Runs local only: the build needs Valheim's assemblies from your Steam install.
# The version comes from Version in Plugin.cs and is copied into manifest.json.
set -euo pipefail

command -v zip >/dev/null || { echo "error: zip is required" >&2; exit 1; }
cd "$(dirname "$0")/.."

[[ -f package/thunderstore/icon.png ]] || { echo "error: package/thunderstore/icon.png is missing; add the icon before packaging" >&2; exit 1; }

VERSION="$(sed -n 's/.*const string Version = "\([^"]*\)".*/\1/p' src/BaseCoverage/Plugin.cs | head -1)"
[[ -n "$VERSION" ]] || { echo "error: no Version in Plugin.cs" >&2; exit 1; }
echo "Packaging BaseCoverage $VERSION"

dotnet build src/BaseCoverage -c Release -p:OutputPath="$PWD/out/"
DLL=out/BaseCoverage.dll

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/plugins"
cp package/thunderstore/icon.png README.md "$STAGE/"
for f in CHANGELOG.md LICENSE; do [[ -f "$f" ]] && cp "$f" "$STAGE/"; done
cp "$DLL" "$STAGE/plugins/"
sed -E "s/(\"version_number\": \")[^\"]*\"/\1$VERSION\"/" package/thunderstore/manifest.json > "$STAGE/manifest.json"

mkdir -p dist
OUT="$PWD/dist/BaseCoverage-$VERSION.zip"
rm -f "$OUT"
(cd "$STAGE" && zip -rq "$OUT" .)
echo "Wrote $OUT"
