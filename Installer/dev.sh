#!/usr/bin/env bash
# Builds Rabbid Lab Dev (build.ps1 -Dev) and its Docker zip, signs the installer and publishes them as the dev-latest pre-release on GitHub. Dev installs update from it.
#   bash Installer/dev.sh              build, then upload
#   bash Installer/dev.sh --no-build   upload what artifacts\ already has for this version
set -euo pipefail
cd "$(dirname "$0")/.."
. Installer/release-lib.sh

repo="https://github.com/Rabbid85/rabbidlab"
[ "$(git rev-parse --abbrev-ref HEAD)" = dev ] || { echo "Dev builds are made from the dev branch: git checkout dev first."; exit 1; }
# The installer is built from the files here and the Docker download from the commit: they have to be the same.
[ -z "$(git status --porcelain)" ] || { echo "Commit or put away the changes first: the dev build is what the dev branch holds."; exit 1; }
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Src/RabbidLab.Server/RabbidLab.Server.csproj | head -1)
setup="artifacts/RabbidLab-Dev-Setup-$version.exe"
remover="artifacts/RabbidLab-Dev-Uninstall-$version.exe"
docker="artifacts/RabbidLab-Dev-Docker-$version.zip"

if [ "${1:-}" != "--no-build" ]; then
  # Each dev build needs a new <Version>; one already published isn't built again. Checked against the release.json on GitHub, which uploads last, so a half-finished publish is retried.
  built=$(curl -sfL "$repo/releases/download/dev-latest/release.json" 2>/dev/null | sed -n 's/.*"version": *"\([0-9.]*\)".*/\1/p' | head -1 || true)
  [ "$built" != "$version" ] || { echo "Rabbid Lab Dev $version is already built: raise <Version> in Src/RabbidLab.Server/RabbidLab.Server.csproj first."; exit 1; }
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File Installer/build.ps1 -Dev -Release
  git archive --format=zip --prefix=RabbidLab-Dev/ -o "$docker" HEAD Dockerfile docker-compose.dev.yml .dockerignore README.md Src/RabbidLab.Server Src/Utilities
fi
for f in "$setup" "$remover" "$docker"; do
  [ -f "$f" ] || { echo "$f is missing: build it first (bash Installer/dev.sh)."; exit 1; }
done

# Sign with the offline release key as "Rabbid Lab Dev": Dev installs no unsigned update, and a dev build can't pass as a release.
signature=$(sign_release "$setup" "$version" "Rabbid Lab Dev") \
  || { echo "The dev build could not be signed with the release key, so nothing was uploaded."; exit 1; }

# On GitHub under fixed names, so each upload replaces the last. release.json points at a copy named after its version, so a server that is downloading the last one still gets it.
named="RabbidLab-Dev-Setup-$version.exe"
files=$(mktemp -d)
trap 'rm -rf "$files"' EXIT
cp "$setup" "$files/RabbidLab-Dev-Setup.exe"
cp "$setup" "$files/$named"
cp "$remover" "$files/RabbidLab-Dev-Uninstall.exe"
cp "$docker" "$files/RabbidLab-Dev-Docker.zip"
write_manifest "$files/release.json" "Rabbid Lab Dev" "$version" "$setup" "$named" "RabbidLab-Dev-Docker.zip" dev-latest "$signature"
commit=$(git rev-parse --short HEAD)
title="Rabbid Lab Dev $version ($commit)"
notes="The newest dev build: $(git rev-parse --abbrev-ref HEAD) at $commit. Installs beside Rabbid Lab as Rabbid Lab Dev (port 8421); on Docker, docker compose -f docker-compose.dev.yml up -d."

git tag -f dev-latest >/dev/null
git push -q -f origin refs/tags/dev-latest
put_release dev-latest "$title" "$notes" yes "$files/$named" "$files/RabbidLab-Dev-Setup.exe" "$files/RabbidLab-Dev-Uninstall.exe" "$files/RabbidLab-Dev-Docker.zip" "$files/release.json"
echo "Rabbid Lab Dev $version ($commit) is on GitHub: $(gh release view dev-latest --json url --jq .url)"

# This version's copy and the one before it stay on GitHub.
gh release view dev-latest --json assets --jq '.assets[].name' | grep -E '^RabbidLab-Dev-Setup-[0-9.]+\.exe$' | sort -V | head -n -2 | while read -r old; do
  gh release delete-asset dev-latest "$old" --yes
done

# Only the newest dev build stays in artifacts\.
for f in artifacts/RabbidLab-Dev-Setup-[0-9]*.exe; do
  [ "$f" = "$setup" ] || rm -f "$f" "${f/-Setup-/-Uninstall-}"
done
for f in artifacts/RabbidLab-Dev-Docker-[0-9]*.zip; do
  [ "$f" = "$docker" ] || rm -f "$f"
done
