#!/usr/bin/env bash
# Inside a clean container: installs the package, drives the installed app, removes it.
set -euo pipefail

source=$1 package=$2
pacman -U --noconfirm "$package"
missing=$(ldd /usr/lib/bluebetter/bluebetter | grep "not found" || true)
[ -z "$missing" ] || { echo "$missing" >&2; exit 1; }
desktop-file-validate /usr/share/applications/io.github.DaviE0Borges.BlueBetter.desktop
test "$(readlink -f /usr/bin/bluebetter)" = /usr/lib/bluebetter/bluebetter
# No SDK or runtime on the machine: the package must bring its own.
mv /usr/share/dotnet /usr/share/dotnet-away
xvfb-run -a -s '-screen 0 1000x800x24' bash "$source/build/linux/test.sh" \
  python3 "$source/tests/BlueBetter.Gtk.EndToEnd/run.py" /usr/lib/bluebetter/bluebetter
bash "$source/build/linux/test.sh" python3 "$source/tests/BlueBetter.Gtk.EndToEnd/pinned.py" /usr/bin/bluebetter
pacman -R --noconfirm bluebetter
test ! -e /usr/lib/bluebetter && test ! -e /usr/bin/bluebetter
echo "package ok"
