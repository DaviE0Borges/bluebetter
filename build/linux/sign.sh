#!/usr/bin/env bash
# sign.sh <folder with the repository>, with the private key in ARCH_SIGNING_KEY
set -euo pipefail

: "${ARCH_SIGNING_KEY:?The ARCH_SIGNING_KEY secret is missing: pacman would refuse the unsigned package}"
GNUPGHOME=$(mktemp -d)
export GNUPGHOME
trap 'rm -rf "$GNUPGHOME"' EXIT
gpg --batch --quiet --import <<< "$ARCH_SIGNING_KEY"
cd "$1"
for file in ./*.pkg.tar.zst bluebetter.db bluebetter.files; do
  gpg --batch --yes --detach-sign "$file"
done
# What each person imports once to trust the repository.
gpg --batch --yes --armor --export --output bluebetter.asc
