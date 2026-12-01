#!/usr/bin/env bash
# Inside the container: copies the sources out of the read-only mount and runs the Linux tests.
set -euo pipefail
mkdir -p /work && cd "${1:-/src}"
tar --exclude=bin --exclude=obj --exclude=node_modules --exclude=artifacts --exclude=.git --exclude=.vs -cf - . | tar -xf - -C /work
cd /work
bash build/linux/test.sh dotnet test tests/BlueBetter.Linux.Tests --configuration Release
