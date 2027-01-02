# MOMENTUM Control

**Change the settings of your Sennheiser MOMENTUM 4 from the PC.** Noise control, equalizer, battery and more, on
Windows and Linux. A free, open-source alternative to the Smart Control phone app.

**[Download](https://github.com/Ariazonaa/momentum-control/releases/latest)** · [Linux](#linux) · [Deutsch](#deutsch)

[![CI](https://github.com/Ariazonaa/momentum-control/actions/workflows/ci.yml/badge.svg)](https://github.com/Ariazonaa/momentum-control/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Ariazonaa/momentum-control)](https://github.com/Ariazonaa/momentum-control/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

<p>
  <img src="assets/main-window.png" width="360" alt="Main window: battery, noise control and the equalizer with presets">
  <img src="assets/devices.png" width="360" align="top" alt="Further down: behavior switches, automatic power-off and the list of paired devices">
</p>

The app talks to the headphones directly over Bluetooth. No account, no cloud, no telemetry. It is not affiliated with
Sennheiser or Sonova.

## Does it work with my headphones?

| Headphones | Windows | Linux |
|---|---|---|
| MOMENTUM 4 Wireless | Yes, checked with firmware 3.37.3 and 3.38.3. Other 3.x versions should work | Yes, but not yet tried with a real MOMENTUM 4 |
| MOMENTUM 5 Wireless | Partly, firmware 6.21.5. Not yet tried with a real one | Partly, firmware 6.21.5. Other versions are read-only |
| Other models, such as the HDB 630 | No | No |

The BTD 700 dongle is only supported on Linux: status and codec selection, plus a firmware updater that is experimental
and was never tried on a real dongle.

If you have one of the untested combinations, please [tell me how it goes](https://github.com/Ariazonaa/momentum-control/issues).

## Getting started

### Windows

You need Windows 11 (64-bit). Windows 10 version 2004 or newer should work but is not tested.

1. Pair the headphones in the Bluetooth settings of Windows.
2. Install the app with winget in a terminal:

   ```sh
   winget install Ariazonaa.MomentumControl
   ```

   Or download `Momentum4Control-Setup-<version>.exe` from the
   [latest release](https://github.com/Ariazonaa/momentum-control/releases/latest) and run it. It needs no administrator
   rights.
3. Start the app. It finds the headphones on its own.

Windows warns on the first start because the app is not signed. Click **More info** and then **Run anyway**.

**Without installing:** download `Momentum4Control-<version>-portable.zip`, unzip it and run `Momentum4Control.exe`.
Settings are then kept in a `Data` folder next to it.

### Linux

1. Pair the headphones in the Bluetooth settings of your desktop.
2. Install the Python packages the app needs. The [Linux guide](linux/README.md#requirements) lists them for Debian,
   Ubuntu, Fedora and Arch.
3. Download the `linux-x64` or `linux-arm64` archive from the
   [latest release](https://github.com/Ariazonaa/momentum-control/releases/latest), then:

```sh
tar -xzf Momentum4Control-<version>-linux-x64.tar.gz
cd momentum-control-linux-<version>
./install.sh
```

"Momentum Control" is then in your application menu. Everything else is in the [Linux guide](linux/README.md).

## What it can do

- **Noise control:** ANC with adjustable strength, adaptive ANC, transparency, off, and wind reduction
- **Equalizer:** five bands, bass boost, and presets you can save
- **Sound check:** compare bass, midrange and treble with your own music and save the result
- **Battery:** level and charging state, in the window and in the tray
- **Multipoint:** see the paired devices and connect to one
- **Behavior:** on-head detection, smart pause, touch controls, automatic call answering, comfort call, voice prompts and
  automatic power-off
- **Sound zones:** switch to an equalizer preset when you arrive at a place. Your location stays on the computer
- **Name:** rename the headphones
- **Tray icon:** a small panel with a left-click, the full menu with a right-click
- **Command line:** for scripts, hotkeys or a Stream Deck, see [below](#command-line)
- **MOMENTUM 5 only:** transparency level, immersive audio, head tracking, battery protection and transparency during
  calls. Its equalizer has eight bands, and wind reduction only knows off and maximum

The interface is in English and German.

Changes are saved in the headphones, so they also apply when you use them with your phone. The exception is transparency:
it is always off after the headphones are switched on.

Closing the window leaves the app in the tray. Quit it from the tray menu.

## If it doesn't work

| Message or problem | What to do |
|---|---|
| "No headset — no paired MOMENTUM 4 found" | Pair the headphones in Windows' Bluetooth settings, then click "Search again" |
| "MOMENTUM 4 disconnected" | The headphones are off, out of range, or Bluetooth is off. The app reconnects by itself, "Reconnect" tries right away |
| "Not applied: not accepted by the headset" | The headphones confirmed the command but did not change the value. The app shows the real state |
| "Not applied: no response from the headset" | Wait a moment. After several timeouts the app sets up the connection again |
| A device does not connect | It may have forgotten the pairing, so pair it again there. Only two connections are possible at once |
| The app does not start with Windows | Read the hint under "Start with Windows" in the settings. It says if Task Manager switched it off or if it points to another file |

Anything else: turn on protocol logging in the settings, repeat the problem and click "Export diagnostics". Then
[open an issue](https://github.com/Ariazonaa/momentum-control/issues) and attach the file. It is anonymized.

## What it doesn't do

- **Disconnect a device.** With some firmware that command deleted the pairing, so it is blocked. Disconnect on the other
  device instead.
- **Start pairing mode.** Do that on the headphones.
- **Sound Personalization.** The app leaves it alone.
- **Use several headphones at once.** It controls one at a time.
- **Transparency during calls on the MOMENTUM 4.** Nobody has confirmed yet that changing it has an effect.
- **The presets from Smart Control.** The included ones are my own.

I have not tested using the app and the Smart Control phone app at the same time.

## Command line

On Windows, `m4ctl.exe` is in the same folder as the app. On Linux the command is `momentumctl`, see the
[Linux guide](linux/README.md). `m4ctl help` lists everything:

```powershell
m4ctl status
m4ctl mode toggle          # switch between transparency and ANC, good for a hotkey
m4ctl strength 80          # ANC strength
m4ctl preset MyCurve
m4ctl battery              # only the number, for scripts
m4ctl status --json        # for Rainmeter or a Stream Deck, same format as on Linux
m4ctl peers --json         # paired devices
m4ctl autooff 30
m4ctl immersive on         # MOMENTUM 5 only
m4ctl sidetone 2           # transparency during calls, MOMENTUM 5 only for now
```

If the app is running, a command takes about 30 ms. Otherwise `m4ctl` connects on its own, which takes about 1.5 seconds.

## Privacy

Nothing leaves your computer unless you use the update check. It is off by default. When you turn it on or press "Check
now", the app asks GitHub for the latest version. It downloads an update only when you press "Update now" and compares it
with the SHA-256 that GitHub lists. The portable version only links to the release page.

Settings, presets and logs are in `%LOCALAPPDATA%\Momentum4Control\`. Logs are deleted after 14 days. What is stored and
how to delete it is in the [privacy policy](PRIVACY.md).

## Building from source

```powershell
dotnet build Momentum4Control.slnx
dotnet test --solution Momentum4Control.slnx      # includes shared device and captured-protocol tests
.\tools\publish-app.ps1                           # Native AOT release -> %LOCALAPPDATA%\Momentum4Control.build\publish\app
.\tools\make-release.ps1                          # setup.exe + portable.zip (needs Inno Setup 6)
```

You need the [.NET SDK 10.0.403+](https://dotnet.microsoft.com/download) (pinned by `global.json`) and the Visual
Studio Build Tools with "Desktop development with C++" for the Native AOT build.

The projects: `Momentum4.Protocol` (framing, codecs, the command catalog), `Momentum4.Core` (queue, state, service),
`Momentum4.Bluetooth` (WinRT RFCOMM), `Momentum4.App` (WinUI 3), `Momentum4.CoreHost` (private Linux process bridge),
`linux/` (Qt frontend and Linux OS adapters), and `tools/Momentum4.Poc` (`m4poc`, a command line
for hardware tests).

The app only sends commands from the catalog that were verified on hardware. The dangerous ones (firmware, reset,
deleting pairings) are blocked in every policy. A debug build adds a read-only protocol inspector under Settings →
Advanced. The workflows in [`.github/workflows/`](.github/workflows/) run the tests on Linux and the whole solution
(build, tests, format, Native AOT) on Windows; `linux-app.yml` builds the Linux helper and runs the Linux tests;
`release.yml` builds the installer, the portable zip and the Linux archives on a `v*` tag.

## Credits

The protocol knowledge builds on these reverse-engineering projects:

- [Zhengyang-Liu/m4-companion](https://github.com/Zhengyang-Liu/m4-companion) (MIT)
- [DanSmith888/omarchy-momentum4](https://github.com/DanSmith888/omarchy-momentum4) (MIT)
- [jarek102/ohr](https://github.com/jarek102/ohr) (MIT)
- [arjun1194/momentum-control-macos](https://github.com/arjun1194/momentum-control-macos) (MIT)
- [SilentSoulsSr/SenheiserMomentum4](https://github.com/SilentSoulsSr/SenheiserMomentum4) (MIT)
- [gjabell/momentumctl](https://github.com/gjabell/momentumctl) (MIT)
- [zaval/sennheiser-desktop-client](https://github.com/zaval/sennheiser-desktop-client): no stated license, so only
  facts like command IDs were used, no code or assets.

The official Android app **Sennheiser Smart Control Plus** (`com.sonova.chb.control`) was also analyzed locally for
interface information the projects above don't cover, such as renaming the headset. Only interoperability information
was taken (command IDs, payload formats, value ranges), no program code, text or graphics. See [LEGAL.md](LEGAL.md) for the basis.

## Contributing

Issues and pull requests are welcome: bug reports, results with other firmware or models, translations or code. The ground
rules are in [CONTRIBUTING.md](CONTRIBUTING.md). If you use AI, see [AI_POLICY.md](AI_POLICY.md).

## License and legal notes

[MIT](LICENSE), without any warranty. Commands known to be dangerous for the headphones, such as firmware updates, factory
reset and deleting pairings, are blocked.

This is an independent, non-commercial project. "Sennheiser", "MOMENTUM" and "Smart Control" are trademarks of their
owners and only used to describe what the app works with. The project contains no software, firmware or other material
from the manufacturer. The full notes, also on reverse engineering, are in [LEGAL.md](LEGAL.md).

The project used to be called *MOMENTUM 4 Control*. Existing installations keep their settings.

## Deutsch

**MOMENTUM Control ändert die Einstellungen deines Sennheiser MOMENTUM 4 am PC**, ohne das Handy: Geräuschunterdrückung,
Transparenz, Equalizer, Akkustand, verbundene Geräte und mehr. Es läuft unter Windows und Linux, ist kostenlos und braucht
kein Konto und keine Cloud. Der MOMENTUM 5 wird teilweise unterstützt, andere Modelle nicht.

**So geht's unter Windows:**

1. Kopfhörer in den Bluetooth-Einstellungen von Windows koppeln.
2. Im Terminal `winget install Ariazonaa.MomentumControl` ausführen, oder `Momentum4Control-Setup-<version>.exe` aus dem
   [neuesten Release](https://github.com/Ariazonaa/momentum-control/releases/latest) laden und ausführen.
   Administratorrechte sind nicht nötig.
3. App starten. Sie findet den Kopfhörer von selbst.

Beim ersten Start warnt Windows, weil die App nicht signiert ist. Auf **Weitere Informationen** und dann auf **Trotzdem
ausführen** klicken. Die Oberfläche ist auf Deutsch, wenn Windows auf Deutsch eingestellt ist.

Fragen und Fehler gern auf Deutsch als [Issue](https://github.com/Ariazonaa/momentum-control/issues) melden.
