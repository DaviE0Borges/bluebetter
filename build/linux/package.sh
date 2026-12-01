#!/usr/bin/env bash
# Inside the container: package.sh <version> <source folder> <output folder>
set -euo pipefail

version=$1 source=$2 output=$3
# pacman does not allow hyphens in versions.
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Version must look like 1.2.3" >&2; exit 1; }

work=$(mktemp -d)
mkdir "$work/bluebetter-$version"
tar -C "$source" --exclude=bin --exclude=obj --exclude=node_modules --exclude=artifacts --exclude=dist --exclude=.git --exclude=.vs --exclude=.signing-key -cf - . \
  | tar -C "$work/bluebetter-$version" -xf -
tar -C "$work" -czf "$work/bluebetter-$version.tar.gz" "bluebetter-$version"
sed "s/^pkgver=.*/pkgver=$version/" "$source/packaging/arch/PKGBUILD" > "$work/PKGBUILD"
rm -r "$work/bluebetter-$version"

# makepkg refuses to run as root.
chown -R builder "$work"
su builder -c "cd '$work' && DOTNET_CLI_TELEMETRY_OPTOUT=1 makepkg --nodeps --noconfirm"
mkdir -p "$output"
cp "$work"/*.pkg.tar.zst "$output/"
