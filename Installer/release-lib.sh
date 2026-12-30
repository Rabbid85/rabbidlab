#!/usr/bin/env bash
# Shared by publish.sh and dev.sh: release signature, release.json, GitHub upload. Sourced, not run. Callers set $repo and run from the repo root.

# sign_release <installer> <version> <product>
# Prints the base64 release signature, made with the offline key and checked against the built-in public key.
# product is "Rabbid Lab" or "Rabbid Lab Dev" and is part of what is signed. Returns 1 on failure.
sign_release() {
  local setup="$1" version="$2" product="$3" signature
  signature=$(dotnet run --project Tools/ReleaseSign -v q -- sign "$setup" "$version" "$product" | tail -1) || return 1
  dotnet run --project Tools/ReleaseSign -v q -- verify "$setup" "$version" "$signature" "$product" >/dev/null || return 1
  printf '%s\n' "$signature"
}

# write_manifest <release.json> <product> <version> <installer path> <installer name on GitHub> <Docker zip name> <tag> <signature>
# Writes release.json, which Rabbid Lab and Setup read to find a newer version.
write_manifest() {
  local manifest="$1" product="$2" version="$3" setup="$4" file="$5" docker="$6" tag="$7" signature="$8" size sha
  size=$(stat -c %s "$setup")
  sha=$(sha256sum "$setup" | cut -d' ' -f1)
  cat > "$manifest" <<EOF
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
EOF
}

# release_exists <tag>
# 0 when it's on GitHub, 1 when it isn't, 2 when GitHub didn't answer.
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

# put_release <tag> <title> <notes> <prerelease: yes|no> <file>... <release.json>
# Creates the GitHub release, or re-uploads its files. release.json goes last so it never points at a missing installer.
put_release() {
  local tag="$1" title="$2" notes="$3" prerelease="$4"
  shift 4
  local found=0
  release_exists "$tag" || found=$?
  if [ "$found" = 2 ]; then
    return 1
  fi
  # Notes go through a file: a prod release's notes are too long for a Windows command line.
  local said
  said=$(mktemp)
  printf '%s\n' "$notes" > "$said"
  if [ "$found" = 0 ]; then
    if [ "$prerelease" = yes ]; then
      gh release edit "$tag" --prerelease --title "$title" --notes-file "$said" >/dev/null
    fi
    gh release upload "$tag" "${@:1:$#-1}" --clobber
    gh release upload "$tag" "${@: -1}" --clobber
    # A prod release an earlier try left as a draft (GitHub failed half way) is published now, as the latest.
    if [ "$prerelease" = no ] && [ "$(gh release view "$tag" --json isDraft --jq .isDraft)" = true ]; then
      gh release edit "$tag" --draft=false --latest --notes-file "$said" >/dev/null
    fi
  elif [ "$prerelease" = yes ]; then
    gh release create "$tag" "$@" --verify-tag --prerelease --title "$title" --notes-file "$said" >/dev/null
  else
    gh release create "$tag" "$@" --verify-tag --title "$title" --notes-file "$said"
  fi
  rm -f "$said"
}
