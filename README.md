<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
    <img src="assets/logo-light.svg" width="112" alt="BlueBetter logo">
  </picture>
</p>

<h1 align="center">BlueBetter</h1>

<p align="center">A better Bluetooth and audio panel for Windows 11, with experimental Linux support.</p>

BlueBetter puts your connected devices and their battery on the taskbar. Click it, and a panel lets you connect and disconnect devices, choose where sound and calls go, and pair or remove devices.

## What it does

- **Battery on the taskbar.** One icon per connected device, with a battery that turns red when it runs low.
- **Connect and disconnect without forgetting the device.** Audio devices reconnect in one click.
- **Sound and calls as cables.** Windows keeps separate defaults for sound and for calls. The panel draws each one as a cable, so you can see where it goes and plug it somewhere else.
- **Pair and remove devices**, with the date each one last connected.
- **Your look.** Light and dark themes, colors, corner rounding, and a logo that follows your accent color.

## Install

**Windows 11.** Download `BlueBetter.Desktop-win-Setup.exe` from the [latest release](https://github.com/DaviE0Borges/bluebetter/releases/latest) and run it. It is not signed, so SmartScreen warns first: choose "More info", then "Run anyway".

**Arch Linux (experimental).** Download the key that signs the packages and check its fingerprint:

```bash
curl -LO https://github.com/DaviE0Borges/bluebetter/releases/latest/download/bluebetter.asc
gpg --show-keys bluebetter.asc   # 607416C162B057CF5972FED1A304C2520D91E02C
```

If it matches, trust it and add the repository:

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

### Updates

On Windows, BlueBetter asks GitHub for new releases when it starts and once a day, and downloads them in the background. Nothing is installed until you click "Restart to update". On Arch, updates come with `pacman -Syu`, and the app itself does not look for them.

## How it works

The panel is React, hosted in WebView2 on Windows and WebKitGTK on Linux. Everything that touches the system is C#.

```
src/BlueBetter.Core      rules, validation and messages; no system dependency
src/BlueBetter.Windows   Core Audio, Kernel Streaming, Bluetooth radio, WinRT
src/BlueBetter.Tray      Windows taskbar strip and panel window
src/BlueBetter.Linux     BlueZ, pactl, tray icon over D-Bus
src/BlueBetter.Gtk       Linux panel window
ui                       React panel
contracts                message samples checked by both the C# and the TypeScript tests
spike                    command-line prototype that proved the risky APIs first
```

Windows has no public API for some of this, and a few things turned out to be less obvious than they look:

- **An "ok" from the driver proves nothing.** On a machine with Intel Smart Sound, the audio driver accepted the disconnect request and the headset stayed connected. BlueBetter sends the command to the Bluetooth radio instead, and only reports success after Windows confirms the new state.
- **A connected device is not ready to play.** The Bluetooth link comes up seconds before the audio does, so connecting waits for an active output.
- **The default device is set through an undocumented COM interface**, `IPolicyConfig`. It is called by vtable slot, and the default is read back after every change.
- **Headset battery is not in any documented property.** BLE devices use the standard GATT service; for headsets, Windows stores the value in an undocumented one.
- **Windows 11 no longer allows third-party taskbar bands.** The strip is a separate window kept above the taskbar. It is not attached to Explorer, so it cannot hang it.

Interfaces, GUIDs and constants come from [CsWin32](https://github.com/microsoft/CsWin32). The few values its metadata lacks live in `windows.settings.json`.

## Build

You need Windows 11, the .NET 10 SDK and Node 22.

```powershell
cd ui
npm ci
npm run build
cd ..
dotnet run --project src/BlueBetter.Tray
```

To run every test and create the installer in `artifacts/installer`:

```powershell
powershell -ExecutionPolicy Bypass -File build/pack.ps1 -Version 0.2.0
```

The installer is not signed, so Windows SmartScreen warns before running it.

To work on the panel with demo data, run `npm run dev` in `ui`.

## Linux (experimental)

The Linux version targets Arch and has only been tested against simulated Bluetooth, never on real hardware. Build the package in a container:

```bash
docker build -t bluebetter-arch build/linux
docker run --rm -v "$PWD:/src:ro" -v "$PWD/artifacts/linux:/out" bluebetter-arch \
  bash /src/build/linux/package.sh 0.2.0 /src /out
sudo pacman -U artifacts/linux/*.pkg.tar.zst
```

What differs from Windows:

- There is a tray icon instead of a taskbar strip. GNOME needs the AppIndicator extension for it.
- Linux has one default output and one default input, with no separate default for calls, so there is one cable.
- On Hyprland, Sway and KDE, install `gtk4-layer-shell` to pin the panel to the top right corner. Elsewhere the desktop decides where it opens.
- `bluebetter --toggle` opens and closes the panel, for a keyboard shortcut.
- Hyprland does not read the autostart folder by itself, so "Start at login" may have no effect there. In `hyprland.lua`:

  ```lua
  hl.on("hyprland.start", function() hl.exec_cmd("bluebetter --background") end)
  hl.bind("SUPER + B", hl.dsp.exec_cmd("bluebetter --toggle"))
  ```
- BlueZ does not record when a device last connected.

## Limits

- The taskbar strip appears on the primary monitor only, and can cover icons when the taskbar is full.
- Connecting and disconnecting works for audio devices. Others, like most mice, connect on their own.
- Devices that need a PIN typed on the PC have to be paired in Windows Settings.
- Gamepad battery is not supported yet.

BlueBetter is not affiliated with or endorsed by the Bluetooth SIG.

## License

[MIT](LICENSE)
