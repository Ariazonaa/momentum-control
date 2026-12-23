# Privacy policy

For MOMENTUM Control, the unofficial desktop app for Sennheiser MOMENTUM headphones from
<https://github.com/Ariazonaa/momentum-control>. Last changed: 13 December 2026.

The app is an independent project. It is not affiliated with, endorsed by or connected to Sennheiser or Sonova.

## In short

- The maintainer collects nothing. The app has no server and no account, and sends no statistics and no crash reports.
- It controls the headset over Bluetooth, straight from your computer.
- It contacts the internet only to look for updates and install them, and only if you switch that on or click the button.
- Your location is used only for sound zones, only on your computer, and only if you use that feature.

## What the app reads from the headset

Model, firmware, battery, its settings, its Bluetooth address and name, and the names of the other devices paired with it
(for example your phone), which the app shows as the device list. This stays on your computer.

## Location (sound zones)

Sound zones are optional and off until you use them. A zone applies an equalizer preset when you arrive at a saved place.

- The app asks the system for your location when you click to add a zone at the current place (on Linux "Use current
  location"), and about once a minute while the automation is on and the headset is connected. While Linux is still
  looking for a position, it can ask more often.
- A zone is saved with its name, coordinates, radius, equalizer preset and the headset's Bluetooth address. Positions
  read in between are compared with the zones and not stored.
- The app does not send your location anywhere. It is left out of the diagnostics export.

The position comes from the location service of your system: on Windows from Microsoft's, on Linux from GeoClue. To find
it, that service may contact servers of its own. On Windows
[Microsoft's privacy statement](https://privacy.microsoft.com/privacystatement) applies to it, and you can take the
access away under Settings → Privacy → Location.

## What the app sends

| Contacts | Sends | When |
| --- | --- | --- |
| `api.github.com` | on Windows the app's name and version, on Linux its name; nothing about you or the headset | with the update check on (off by default), when you switch it on and at each start; also when you click to check |
| `github.com` and the addresses it serves downloads from | the same | when you click "Update now" |
| `api.s-consumer-cloud.com`, `firmware.s-consumer-cloud.com` (Sennheiser's firmware service) | which firmware for the BTD 700 is wanted; no serial number, no account | Linux only, when you check for firmware for a BTD 700 dongle |

Every server you contact sees your IP address. What GitHub does with a request is described in its
[privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## What is kept on your computer, and for how long

On Windows in `%LOCALAPPDATA%\Momentum4Control`, with the portable version in the folder `Data` next to the program:

| File or folder | Holds | Kept |
| --- | --- | --- |
| `settings.json` | the settings | until you delete it |
| `presets.json` | your equalizer presets | until you delete them in the app, or the file |
| `zones.json` | your sound zones, with coordinates and the headset's Bluetooth address | until you delete them in the app, or the file |
| `logs` | what the app did, with the headset's name and Bluetooth address; with "Protocol logging" on (off by default) every message to and from the headset, which can include the names of paired devices | 14 days |
| `updates` | a downloaded update and the log of its installation | the download until a later start of the app, the log until it is replaced or you delete it |

"Start with Windows" adds an entry to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, which switching it off
removes.

On Linux in the folder `momentum-control` of your configuration directory, usually under `~/.config`:
`preferences.json` with the settings, the presets and the address of the last headset, and `sound-zones.json` with the
sound zones. Both stay until you delete them.

What you change on the headset is stored in the headset.

## Diagnostics export

The export is a file you create and save yourself. The app does not send it anywhere. On Windows, Bluetooth addresses,
device names, the headset's serial number, your computer's name and your user name are taken out unless you switch that
off; on Linux they are never in it. Sound zones are not part of it on either system.

## Sharing

The maintainer receives no data from the app and so has none to share or sell. Data reaches others only in the ways
listed above.

If you open an issue on GitHub, what you write and attach there is public. Look through an export before you attach it.

## Deleting your data

Uninstalling the app leaves the files listed above. To remove everything, switch off "Start with Windows", uninstall
the app and delete the folder named above.

## Changes and questions

Changes to this policy are made in this file, and its
[history](https://github.com/Ariazonaa/momentum-control/commits/main/PRIVACY.md) shows them. Questions are welcome as an
[issue](https://github.com/Ariazonaa/momentum-control/issues).
