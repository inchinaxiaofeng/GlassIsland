#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
if [[ "$(uname -s)" != Darwin ]]; then
    echo "Glass Island requires macOS." >&2
    exit 1
fi
usage() {
    echo "Usage: $0 [--package | --test | --release]"
    echo "Default: --package (ad hoc preview). Only --release uses the signing key."
}
if (( $# > 1 )); then usage >&2; exit 2; fi
mode=--package
if (( $# == 1 )); then mode=$1; fi
case "$mode" in
    --package|--test) ;;
    --release)
        cert="$HOME/.config/clawd-studio/signing/clawd-float.cer"
        [[ -r "$cert" ]] || { echo "Missing Glass Island certificate: $cert" >&2; exit 1; }
        fingerprint=$(/usr/bin/openssl x509 -inform DER -in "$cert" -noout -fingerprint -sha1)
        identity=$(printf '%s' "${fingerprint#*=}" | tr -d :)
        [[ "$identity" =~ ^[a-fA-F0-9]{40}$ ]] || { echo "Invalid signing identity" >&2; exit 1; }
        ;;
    --help|-h) usage; exit 0 ;;
    *) usage >&2; exit 2 ;;
esac
temp=$(mktemp -d)
trap 'python3 -c "import shutil,sys; shutil.rmtree(sys.argv[1])" "$temp"' EXIT
name="Glass Island"
if [[ "$mode" == --package ]]; then name="Glass Island Preview"; fi
build="$temp/$name.app"
mkdir -p "$build/Contents/MacOS" "$build/Contents/Resources"
cp GlassIsland.icns "$build/Contents/Resources/"
cp ../Windows/Assets/{claude,codex,antigravity}.png "$build/Contents/Resources/"
cp Info.plist "$build/Contents/"
plutil -replace CFBundleName -string "$name" "$build/Contents/Info.plist"
opts=(-O)
if [[ "$mode" == --test ]]; then
    opts=(-D TEST test.swift)
    plutil -replace CFBundleIdentifier -string local.clawdstudio.float.tests "$build/Contents/Info.plist"
elif [[ "$mode" == --package ]]; then
    plutil -replace CFBundleIdentifier -string local.clawdstudio.float.preview "$build/Contents/Info.plist"
elif [[ "$(plutil -extract CFBundleIdentifier raw "$build/Contents/Info.plist")" != local.clawdstudio.float ]]; then
    echo "Unexpected Glass Island bundle identifier" >&2
    exit 1
fi
swiftc main.swift Model.swift ProjectColor.swift Views.swift SharedIsland.swift IslandShortcuts.swift Antigravity.swift CodexThreads.swift Attention.swift Desk.swift SecondAccount.swift TerminalNavigation.swift "${opts[@]}" -o "$build/Contents/MacOS/GlassIsland"
# No implicit keychain access and no ad hoc fallback for a release.
if [[ "$mode" == --release ]]; then
    /usr/bin/codesign --force --timestamp=none --sign "$identity" "$build"
    requirement="identifier \"local.clawdstudio.float\" and certificate leaf = H\"$identity\""
    /usr/bin/codesign --verify --strict -R="$requirement" "$build"
else
    /usr/bin/codesign --force --sign - "$build"
    /usr/bin/codesign --verify --strict "$build"
fi
if [[ "$mode" == --test ]]; then
    python3 -IB fixture.py "$build/Contents/MacOS/GlassIsland"
else
    # Packaging never replaces an existing bundle or installs into /Applications.
    cd ..
    mkdir -p .build
    out=$(mktemp -d "$PWD/.build/${mode#--}.XXXXXXXX")
    mv "$build" "$out/"
    printf '%s\n' "$out/$name.app"
fi
