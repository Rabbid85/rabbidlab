#!/usr/bin/env bash
# builds Rabbid Lab Dev, signs it and puts it on GitHub as the dev-latest pre-release, that's where Dev installs update from
#   bash Installer/dev.sh              builds, then uploads
#   bash Installer/dev.sh --no-build   uploads what artifacts\ has for this version
set -euo pipefail
cd "$(dirname "$0")/.."
. Installer/release-lib.sh

[ "$(git rev-parse --abbrev-ref HEAD)" = dev ] \
  || stop "Dev builds are made from the dev branch: git checkout dev first."
# the installer is built from the files here, the Docker zip from the commit
[ -z "$(git status --porcelain)" ] \
  || stop "Commit or put away the changes first: the dev build is what the dev branch holds."

version=$(project_value Version)
setup="artifacts/RabbidLab-Dev-Setup-$version.exe"
remover="artifacts/RabbidLab-Dev-Uninstall-$version.exe"
docker="artifacts/RabbidLab-Dev-Docker-$version.zip"

if [ "${1:-}" != "--no-build" ]; then
  # release.json is uploaded last, so a publish that stopped half way can be done again
  published=$(curl -sfL "$repo/releases/download/dev-latest/release.json" 2>/dev/null \
    | sed -n 's/.*"version": *"\([0-9.]*\)".*/\1/p' | head -1 || true)
  [ "$published" != "$version" ] \
    || stop "Rabbid Lab Dev $version is already built: raise <Version> in Src/RabbidLab.Server/RabbidLab.Server.csproj first."
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File Installer/build.ps1 -Dev -Release
  write_docker_zip "$docker" RabbidLab-Dev docker-compose.dev.yml
fi
for file in "$setup" "$remover" "$docker"; do
  [ -f "$file" ] || stop "$file is missing: build it first (bash Installer/dev.sh)."
done

signature=$(sign_release "$setup" "$version" "Rabbid Lab Dev") \
  || stop "The dev build could not be signed with the release key, so nothing was uploaded."

# fixed names, so every upload replaces the last one. release.json names the copy with the version in it,
# a server that's still downloading the build before this one has to get the rest of it
named="RabbidLab-Dev-Setup-$version.exe"
files=$(mktemp -d)
trap 'rm -rf "$files"' EXIT
cp "$setup" "$files/$named"
cp "$setup" "$files/RabbidLab-Dev-Setup.exe"
cp "$remover" "$files/RabbidLab-Dev-Uninstall.exe"
cp "$docker" "$files/RabbidLab-Dev-Docker.zip"
write_manifest "$files/release.json" "Rabbid Lab Dev" "$version" "$setup" "$named" RabbidLab-Dev-Docker.zip dev-latest "$signature"

commit=$(git rev-parse --short HEAD)
title="Rabbid Lab Dev $version ($commit)"
notes="The newest dev build: dev at $commit. Installs beside Rabbid Lab as Rabbid Lab Dev (port 8421); on Docker, docker compose -f docker-compose.dev.yml up -d."

git tag -f dev-latest >/dev/null
git push -q -f origin refs/tags/dev-latest
put_release dev-latest "$title" "$notes" yes \
  "$files/$named" \
  "$files/RabbidLab-Dev-Setup.exe" \
  "$files/RabbidLab-Dev-Uninstall.exe" \
  "$files/RabbidLab-Dev-Docker.zip" \
  "$files/release.json"
echo "Rabbid Lab Dev $version ($commit) is on GitHub: $(gh release view dev-latest --json url --jq .url)"

# this build and the one before it stay on GitHub
gh release view dev-latest --json assets --jq '.assets[].name' \
  | grep -E '^RabbidLab-Dev-Setup-[0-9.]+\.exe$' | sort -V | head -n -2 \
  | while read -r old; do
    gh release delete-asset dev-latest "$old" --yes
  done

# here only this one does
for file in artifacts/RabbidLab-Dev-Setup-[0-9]*.exe; do
  [ "$file" = "$setup" ] || rm -f "$file" "${file/-Setup-/-Uninstall-}"
done
for file in artifacts/RabbidLab-Dev-Docker-[0-9]*.zip; do
  [ "$file" = "$docker" ] || rm -f "$file"
done
