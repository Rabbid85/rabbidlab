#!/usr/bin/env bash
# releases what main holds: builds it here, signs it and puts it on GitHub. Needs gh signed in (gh auth login)
#   bash Installer/publish.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. Installer/release-lib.sh

[ "$(git rev-parse --abbrev-ref HEAD)" = main ] \
  || stop "Releases are made from main: merge dev into main first."
[ -z "$(git status --porcelain)" ] \
  || stop "Commit or put away the changes first: the release is what main holds."

version=$(project_value Version)
tag="v$version"
setup="artifacts/RabbidLab-Setup-$version.exe"
remover="artifacts/RabbidLab-Uninstall-$version.exe"
client="artifacts/RabbidLab-Client-$(project_value ClientVersion).msi"
policy="artifacts/RabbidLab-Client-Policy-$version.zip"
docker="artifacts/RabbidLab-Docker-$version.zip"
manifest="artifacts/release.json"
mkdir -p artifacts

# a tag on another commit would put a different version in the Docker zip than in the installer
if tagged=$(git rev-parse -q --verify "refs/tags/$tag^{commit}") && [ "$tagged" != "$(git rev-parse HEAD)" ]; then
  stop "The tag $tag is on another commit than main: raise <Version>, or delete the tag when that version was never released."
fi

# CHANGELOG.md has every dev build, the release page gets all of them since the last release
last=$(git tag -l 'v*' --sort=-v:refname | grep -vx "$tag" | head -1 | sed 's/^v//')
changes=$(awk -v version="$version" -v last="$last" '
  $1 == "##" {
    if ($2 == version) on = 1
    else if ($2 == last) on = 0
    if (on) {
      out = out (out ? "\n" : "") "### " $2 "\n"
      count++
    }
    next
  }
  on && NF { out = out $0 "\n" }
  END {
    if (count == 1) sub(/^### [^\n]*\n/, "", out)
    printf "%s", out
  }' CHANGELOG.md)
[ -n "$changes" ] || stop "CHANGELOG.md has nothing for $version yet: add it first."

powershell.exe -NoProfile -ExecutionPolicy Bypass -File Installer/build.ps1 -Release
for file in "$setup" "$remover" "$client" "$policy"; do
  [ -f "$file" ] || stop "$file is missing, so nothing was published."
done
write_docker_zip "$docker" RabbidLab docker-compose.yml

signature=$(sign_release "$setup" "$version" "Rabbid Lab") \
  || stop "The installer could not be signed with the release key, so nothing was published."
write_manifest "$manifest" "Rabbid Lab" "$version" "$setup" "$(basename "$setup")" "$(basename "$docker")" "$tag" "$signature"

# only now, a build that fails must not leave a tag without a release
git rev-parse -q --verify "refs/tags/$tag" >/dev/null || git tag "$tag"
git push -q origin "refs/tags/$tag"

notes="$changes

[Changelog]($repo/blob/main/CHANGELOG.md) · [How releases are built]($repo#how-releases-are-built)"
put_release "$tag" "Rabbid Lab $version" "$notes" no "$setup" "$remover" "$client" "$policy" "$docker" "$manifest"
echo "Released Rabbid Lab $version: $repo/releases/tag/$tag"
