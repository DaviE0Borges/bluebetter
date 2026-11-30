<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
    <img src="assets/logo-light.svg" width="112" alt="BlueBetter logo">
  </picture>
</p>

<h1 align="center">BlueBetter</h1>

<p align="center">A better Bluetooth and audio panel for Windows 11.</p>

BlueBetter puts your connected devices and their battery on the taskbar. Click it, and a panel lets you connect and disconnect devices, choose where sound and calls go, and pair or remove devices.

## What it does

- **Battery on the taskbar.** One icon per connected device, with a battery that turns red when it runs low.
- **Connect and disconnect without forgetting the device.** Audio devices reconnect in one click.
- **Sound and calls as cables.** Windows keeps separate defaults for sound and for calls. The panel draws each one as a cable, so you can see where it goes and plug it somewhere else.
- **Pair and remove devices**, with the date each one last connected.
- **Your look.** Light and dark themes, colors, corner rounding, and a logo that follows your accent color.

## How it works

The panel is React, hosted in WebView2. Everything that touches Windows is C#.

```
src/BlueBetter.Core      rules, validation and messages; no Windows dependency
src/BlueBetter.Windows   Core Audio, Kernel Streaming, Bluetooth radio, WinRT
src/BlueBetter.Tray      taskbar strip and panel window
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

## Limits

- The taskbar strip appears on the primary monitor only, and can cover icons when the taskbar is full.
- Connecting and disconnecting works for audio devices. Others, like most mice, connect on their own.
- Devices that need a PIN typed on the PC have to be paired in Windows Settings.
- Gamepad battery is not supported yet.

BlueBetter is not affiliated with or endorsed by the Bluetooth SIG.

## License

[MIT](LICENSE)
