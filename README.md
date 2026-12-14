<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
    <img src="assets/logo-light.svg" width="112" alt="BlueBetter logo">
  </picture>
</p>

<h1 align="center">BlueBetter</h1>

<p align="center">Bluetooth and audio panel for Windows 11 and Linux.</p>

BlueBetter shows connected Bluetooth devices and their battery level on the taskbar (Windows) or in the system tray (Linux). Its panel connects and disconnects devices, sets the default audio endpoints, and pairs and removes devices.

## Features

- **Battery level** for each connected device, from the GATT Battery Service on BLE and the hands-free battery report on headsets.
- **Connect and disconnect without unpairing.** Success is reported only after the system confirms the new state.
- **Default audio endpoints drawn as cables.** Windows has separate defaults for media and communications, so it gets two cables; Linux has one per direction, so it gets one.
- **Low battery notification**, once per device when it falls below the limit that turns it red, and again only after a charge.
- **Switch the sound on connect.** A device you choose becomes the default output when it connects, and the previous output comes back when it leaves, unless you picked another one meanwhile.
- **Reconnect in one click**, for a headset whose sound got stuck or silent.
- **Names of your own** for paired devices. They are kept in BlueBetter; the system keeps its own name.
- **Pairing with numeric comparison**, and removal of a single device.
- **Light and dark themes**, accent colors and corner radius.

## Platforms

| | Windows 11 | Linux |
|---|---|---|
| Bluetooth | WinRT, Bluetooth radio API, Kernel Streaming | BlueZ over D-Bus (`Device1`, `Adapter1`, `Battery1`, `Agent1`) |
| Audio | Core Audio, `IPolicyConfig` | PulseAudio or PipeWire through `pactl` |
| Panel | WebView2 | GTK 4 + WebKitGTK 6 |
| Shell | strip above the taskbar | StatusNotifierItem tray icon; `gtk4-layer-shell` on Hyprland, Sway and KDE |
| Package | Velopack installer | signed pacman repository (Arch) |
| Updates | in-app, delta packages from GitHub Releases | `pacman -Syu` |

## Install

### Windows 11

Download `BlueBetter.Desktop-win-Setup.exe` from the [latest release](https://github.com/DaviE0Borges/bluebetter/releases/latest) and run it. The installer is not code-signed, so SmartScreen asks for confirmation ("More info", then "Run anyway").

BlueBetter checks GitHub Releases at startup and once a day, downloads updates in the background, and installs them only when you click "Restart to update".

### Arch Linux

The packages are served from a pacman repository attached to each release and signed with an ed25519 key. Download the key and check its fingerprint:

```bash
curl -LO https://github.com/DaviE0Borges/bluebetter/releases/latest/download/bluebetter.asc
gpg --show-keys bluebetter.asc   # 607416C162B057CF5972FED1A304C2520D91E02C
```

If it matches, trust the key and add the repository:

```bash
sudo pacman-key --add bluebetter.asc
sudo pacman-key --lsign-key 607416C162B057CF5972FED1A304C2520D91E02C
sudo tee -a /etc/pacman.conf <<'EOF'

[bluebetter]
SigLevel = Required
Server = https://github.com/DaviE0Borges/bluebetter/releases/latest/download
EOF
sudo pacman -Syu bluebetter
```

Dependencies: `bluez`, `gtk4`, `webkitgtk-6.0`, `libpulse`. Optional: `gtk4-layer-shell`, to pin the panel to the top right corner. GNOME needs the AppIndicator extension to show the tray icon.

`bluebetter --toggle` opens and closes the panel, for a keyboard shortcut. Hyprland does not read the XDG autostart folder, so start it from the compositor config:

```lua
hl.on("hyprland.start", function() hl.exec_cmd("bluebetter --background") end)
hl.bind("SUPER + B", hl.dsp.exec_cmd("bluebetter --toggle"))
```

## Architecture

The panel is a React app. Everything that touches the system is C# on .NET 10. The two sides talk through JSON messages; their shapes are kept in `contracts` and checked by both the C# and the TypeScript tests.

```
src/BlueBetter.Core      rules, validation and messages; no OS dependency
src/BlueBetter.Windows   Core Audio, Kernel Streaming, Bluetooth radio, WinRT
src/BlueBetter.Tray      Windows taskbar strip, panel window, updates
src/BlueBetter.Linux     BlueZ, pactl, StatusNotifierItem
src/BlueBetter.Gtk       Linux panel window
ui                       React 19, TanStack Query, zod
contracts                message samples shared by both test suites
spike                    command-line prototype that proved the risky APIs first
```

`Core` decides whether an action is allowed and returns a structured result; the platform layers carry it out. A platform declares what it supports (for example, Linux has no communications default), and `Core` rejects anything else before it reaches the system.

The panel is served from a local folder only. Navigation to any other origin and new windows are blocked, and messages are accepted only from the panel's own page: a virtual host on WebView2, a custom URI scheme on WebKitGTK.

### Windows

Some of this has no public API, and a few things were less obvious than they look:

- **An "ok" from the driver proves nothing.** On a machine with Intel Smart Sound, the audio driver accepted the disconnect request and the headset stayed connected. BlueBetter sends the command to the Bluetooth radio instead, and reports success only after Windows confirms the new state.
- **A connected device is not ready to play.** The Bluetooth link comes up seconds before the audio endpoint, so connecting waits for an active output.
- **The default endpoint is set through an undocumented COM interface**, `IPolicyConfig`, called by vtable slot. The default is read back after every change.
- **Headset battery is in an undocumented device property**; BLE devices use the standard GATT service.
- **A device that fails to read is listed with what is known** instead of hiding the whole list, with a timeout on each query.
- **Windows 11 no longer allows third-party taskbar bands.** The strip is a separate window kept above the taskbar, not attached to Explorer, so it cannot hang it.

Interfaces, GUIDs and constants come from [CsWin32](https://github.com/microsoft/CsWin32). The few values its metadata lacks live in `windows.settings.json`.

### Linux

- Device state comes from `org.freedesktop.DBus.ObjectManager` and `PropertiesChanged` signals, using `Tmds.DBus.Protocol`. The connection is restored if `bluetoothd` restarts.
- Pairing registers an `org.bluez.Agent1` with `DisplayYesNo`. A request left unanswered is rejected.
- Audio uses `pactl --format=json`, and `pactl subscribe` to notice changes made elsewhere. Arguments are passed as an argument list, never through a shell.
- Only one instance runs, enforced by a D-Bus name; starting it again opens the existing panel.
- BlueZ does not record when a device last connected, so that date is not shown.

## Build

You need the .NET 10 SDK and Node 22.

```bash
cd ui && npm ci && npm run build && cd ..
dotnet run --project src/BlueBetter.Tray   # Windows
```

`npm run dev` in `ui` runs the panel in a browser with demo data.

Windows installer, after running every test, in `artifacts/installer`:

```powershell
powershell -ExecutionPolicy Bypass -File build/pack.ps1 -Version 0.4.0
```

Arch package, built in a container, in `artifacts/linux`:

```bash
docker build -t bluebetter-arch build/linux
docker run --rm -v "$PWD:/src:ro" -v "$PWD/artifacts/linux:/out" bluebetter-arch \
  bash /src/build/linux/package.sh 0.4.0 /src /out
```

## Tests and release

- `tests/BlueBetter.Core.Tests`: rules, contracts, preferences and updates (xUnit).
- `ui`: panel behavior (Vitest).
- `tests/BlueBetter.Linux.Tests`: BlueZ simulated with `python-dbusmock` and a real PulseAudio with null sinks.
- `tests/BlueBetter.Gtk.EndToEnd` and `build/linux/package-test.sh`: the whole app and the installed package in an Arch container.

CI runs every suite on each push. Pushing a `v*` tag builds the Windows installer and delta packages and the signed pacman repository, and attaches them to a draft release.

## Limits

- The taskbar strip appears on the primary monitor only, and can cover icons when the taskbar is full.
- Connect and disconnect apply to audio devices; most others, like mice, connect on their own.
- Battery is read only over Bluetooth. Devices on a proprietary 2.4 GHz receiver do not report it to the system.
- Devices that need a PIN typed on the computer have to be paired in the system settings.
- Gamepad battery is not supported yet.

BlueBetter is not affiliated with or endorsed by the Bluetooth SIG.

## License

[MIT](LICENSE)
