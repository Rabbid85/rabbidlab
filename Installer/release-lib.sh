#!/usr/bin/env bash
# what dev.sh and publish.sh share. Sourced from the root of the repository, not run

repo="https://github.com/Rabbid85/rabbidlab"

# stop <message>
stop() {
  echo "$1"
  exit 1
}

# project_value <name>
# something the server's project says, such as Version
project_value() {
  sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" Src/RabbidLab.Server/RabbidLab.Server.csproj | head -1
}

# write_docker_zip <zip> <folder in it> <compose file>
# everything the Dockerfile copies and the README links to, as it is in the last commit
write_docker_zip() {
  git archive --format=zip --prefix="$2/" -o "$1" HEAD \
    Dockerfile "$3" .dockerignore README.md CHANGELOG.md LICENSE Tools/Remove-RabbidLabClient.ps1 \
    Src/RabbidLab.Server Src/Utilities \
    Installer/Setup/DnsPlan.cs Src/Client/RabbidLab.Client/UninstallCode.cs
}

# sign_release <installer> <version> <product>
# prints the signature, made with the offline key and checked with the public one every console has.
# The product is signed too, so a dev build can't pass as a release
sign_release() {
  local setup="$1" version="$2" product="$3" signature
  signature=$(dotnet run --project Tools/ReleaseSign -v q -- sign "$setup" "$version" "$product" | tail -1) || return 1
  dotnet run --project Tools/ReleaseSign -v q -- verify "$setup" "$version" "$signature" "$product" >/dev/null || return 1
  printf '%s\n' "$signature"
}

# write_manifest <release.json> <product> <version> <installer> <its name on GitHub> <Docker zip's name> <tag> <signature>
# release.json is where the console and Setup look for a newer version
write_manifest() {
  local manifest="$1" product="$2" version="$3" setup="$4" file="$5" docker="$6" tag="$7" signature="$8"
  local size sha
  size=$(stat -c %s "$setup")
  sha=$(sha256sum "$setup" | cut -d' ' -f1)
  cat > "$manifest" <<JSON
{
  "product": "$product",
  "version": "$version",
  "windows": {
    "version": "$version",
    "file": "$file",
    "size": $size,
    "sha256": "$sha",
    "url": "$repo/releases/download/$tag/$file",
    "signature": "$signature"
  },
  "docker": {
    "version": "$version",
    "file": "$docker",
    "url": "$repo/releases/download/$tag/$docker"
  }
}
JSON
}

# release_exists <tag>
# 0 when it's on GitHub, 1 when it isn't, 2 when GitHub didn't answer
release_exists() {
  local tag="$1" try answer
  for try in 1 2 3 4 5; do
    if answer=$(gh release view "$tag" --json tagName 2>&1); then
      return 0
    fi
    case "$answer" in
      *'release not found'*) return 1 ;;
    esac
    sleep 5
  done
  echo "GitHub did not say whether the release $tag exists: $answer" >&2
  return 2
}

# is_draft <tag>
is_draft() {
  [ "$(gh release view "$1" --json isDraft --jq .isDraft)" = true ]
}

# put_release <tag> <title> <notes> <prerelease: yes|no> <file>... <release.json>
# makes the release, or puts new files in the one that's there. release.json goes last, or it names an installer nobody can get yet
put_release() {
  local tag="$1" title="$2" notes="$3" prerelease="$4"
  shift 4

  local found=0
  release_exists "$tag" || found=$?
  if [ "$found" = 2 ]; then
    return 1
  fi

  # the notes of a release are too long for a windows command line
  local said
  said=$(mktemp)
  printf '%s\n' "$notes" > "$said"

  if [ "$found" = 1 ]; then
    if [ "$prerelease" = yes ]; then
      gh release create "$tag" "$@" --verify-tag --prerelease --title "$title" --notes-file "$said" >/dev/null
    else
      gh release create "$tag" "$@" --verify-tag --title "$title" --notes-file "$said"
    fi
    rm -f "$said"
    return
  fi

  if [ "$prerelease" = yes ]; then
    gh release edit "$tag" --prerelease --title "$title" --notes-file "$said" >/dev/null
  fi
  gh release upload "$tag" "${@:1:$#-1}" --clobber
  gh release upload "$tag" "${@: -1}" --clobber

  # GitHub gave up half way the last time
  if [ "$prerelease" = no ] && is_draft "$tag"; then
    gh release edit "$tag" --draft=false --latest --notes-file "$said" >/dev/null
  fi
  rm -f "$said"
}
