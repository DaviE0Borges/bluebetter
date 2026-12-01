#!/usr/bin/env bash
# Inside the container: builds the app and drives it on a virtual screen.
set -euo pipefail
mkdir -p /work && cd "${1:-/src}"
tar --exclude=bin --exclude=obj --exclude=node_modules --exclude=artifacts --exclude=.git --exclude=.vs -cf - . | tar -xf - -C /work
cd /work
(cd ui && npm ci --no-audit --no-fund && npm run build)
dotnet publish src/BlueBetter.Gtk --configuration Release --runtime linux-x64 --self-contained --output /work/out
xvfb-run -a -s '-screen 0 1000x800x24' bash build/linux/test.sh python3 tests/BlueBetter.Gtk.EndToEnd/run.py /work/out/bluebetter
