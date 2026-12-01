#!/usr/bin/env bash
# Inside the container: repository.sh <folder with the package>
# Turns the folder into a pacman repository. Signing happens outside, where no project code runs.
set -euo pipefail

cd "$1"
repo-add bluebetter.db.tar.gz ./*.pkg.tar.zst
# pacman asks for these names, and a release cannot hold the links repo-add makes.
for index in db files; do
  rm "bluebetter.$index"
  mv "bluebetter.$index.tar.gz" "bluebetter.$index"
done
