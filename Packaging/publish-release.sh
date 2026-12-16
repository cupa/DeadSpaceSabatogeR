#!/usr/bin/env bash
# Publishes one version of the project to the public release repository as a single commit.
#
#   Packaging/publish-release.sh            # the version in Packaging/VERSION
#   Packaging/publish-release.sh 1.0.1      # or a given one (must match Packaging/VERSION)
#
# Development stays in this repository with its full history. The release repository
# (https://github.com/cupa/DeadSpaceSabatogeR) gets only snapshots: the files committed at HEAD here, as one commit
# whose message is the version, tagged v<version>. None of this repository's commits or messages go there.
# Uncommitted changes and ignored files (Library, Builds, local notes) are never included.
#
# The release builds and notes go on the GitHub release for the tag (see the steps at the end).
set -euo pipefail

RELEASE_URL="https://github.com/cupa/DeadSpaceSabatogeR.git"
DEV="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
WORK="$DEV/Builds/ReleaseRepo"   # Builds/ is ignored, so the clone never ends up in this repository

VERSION="${1:-$(tr -d '[:space:]' < "$DEV/Packaging/VERSION")}"
FILE_VERSION="$(tr -d '[:space:]' < "$DEV/Packaging/VERSION")"
if [ "$VERSION" != "$FILE_VERSION" ]; then
  echo "Version $VERSION doesn't match Packaging/VERSION ($FILE_VERSION). Update the file, commit, and build first." >&2
  exit 1
fi
TAG="v$VERSION"

if [ -n "$(git -C "$DEV" status --porcelain --untracked-files=no -- Assets Packaging README.md FEATURES.md .github)" ]; then
  echo "Note: there are uncommitted changes in this repository. Only what is committed at HEAD is published." >&2
fi

# The same identity as this repository's commits.
NAME="$(git -C "$DEV" config user.name)"
EMAIL="$(git -C "$DEV" config user.email)"

if [ ! -d "$WORK/.git" ]; then
  rm -rf "$WORK"
  git clone --quiet "$RELEASE_URL" "$WORK"
else
  git -C "$WORK" fetch --quiet --tags origin
fi
cd "$WORK"
git checkout --quiet -B main
if git rev-parse --quiet --verify origin/main >/dev/null; then git reset --quiet --hard origin/main; fi
if git rev-parse --quiet --verify "refs/tags/$TAG" >/dev/null; then
  echo "$TAG is already in the release repository." >&2
  exit 1
fi

# Replace every file with this repository's HEAD.
git rm -r --quiet --cached . >/dev/null 2>&1 || true
find . -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
git -C "$DEV" archive --format=tar HEAD | tar -x -f -
git add -A

if git diff --cached --quiet; then
  echo "Nothing changed since the last published version." >&2
  exit 1
fi
git -c user.name="$NAME" -c user.email="$EMAIL" commit --quiet -m "$VERSION"
git -c user.name="$NAME" -c user.email="$EMAIL" tag -a "$TAG" -m "$VERSION"
git push --quiet origin main
git push --quiet origin "$TAG"

echo "Published $VERSION to $RELEASE_URL as $(git rev-parse --short HEAD), tagged $TAG."
echo "Next: create the GitHub release for $TAG with the notes and the three archives in Builds/Release:"
echo "  gh release create $TAG --repo cupa/DeadSpaceSabatogeR --title \"$VERSION\" --notes-file Builds/Release/NOTES.md Builds/Release/*-v$VERSION-*"
