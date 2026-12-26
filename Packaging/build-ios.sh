#!/usr/bin/env bash
# Compiles the iPhone and iPad app on GitHub's Mac.
#
#   1. In Unity: Dead Space > Build > iOS (Xcode project)
#   2. Packaging/build-ios.sh
#
# Sends Builds/iOS/Xcode (no game data is in it) to the development repository's "ios-build" pre-release, runs
# .github/workflows/build-ios.yml there and brings the unsigned app back as Builds/iOS/DeadSpaceSabatogeR.ipa,
# with a copy named for the release in Builds/Release.
set -euo pipefail

cd "$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
REPO="${IOS_BUILD_REPO:-cupa/DeadspaceMobile}"
OUT=Builds/iOS
test -d "$OUT/Xcode/Unity-iPhone.xcodeproj" || { echo "No Xcode project in $OUT/Xcode. Build it in Unity first." >&2; exit 1; }

tar -czf "$OUT/xcode.tar.gz" --exclude='*DoNotShip' -C "$OUT/Xcode" .
gh release view ios-build --repo "$REPO" >/dev/null 2>&1 ||
  gh release create ios-build --repo "$REPO" --prerelease --title "iOS build" --notes "Working files of the iOS build (Packaging/build-ios.sh)."
gh release upload ios-build "$OUT/xcode.tar.gz" --repo "$REPO" --clobber

before="$(gh run list --repo "$REPO" --workflow build-ios.yml --limit 1 --json databaseId --jq '.[0].databaseId // 0')"
gh workflow run build-ios.yml --repo "$REPO"
run="$before"
for _ in $(seq 1 30); do
  sleep 2
  run="$(gh run list --repo "$REPO" --workflow build-ios.yml --limit 1 --json databaseId --jq '.[0].databaseId // 0')"
  [ "$run" != "$before" ] && break
done
[ "$run" != "$before" ] || { echo "The build didn't start." >&2; exit 1; }
echo "Building: https://github.com/$REPO/actions/runs/$run"
gh run watch "$run" --repo "$REPO" --exit-status --interval 20 >/dev/null
gh release download ios-build --repo "$REPO" --pattern DeadSpaceSabatogeR.ipa --dir "$OUT" --clobber
RELEASE="Builds/Release/DeadSpaceSabatogeR-v$(tr -d '[:space:]' < Packaging/VERSION)-iOS.ipa"
mkdir -p Builds/Release
cp "$OUT/DeadSpaceSabatogeR.ipa" "$RELEASE"
ls -la "$RELEASE"
