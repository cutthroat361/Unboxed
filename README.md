<p align="center"><img src="assets/logo-256.png" width="128" height="128" alt="Unboxed logo: an open blue box with a lightning bolt"></p>

# Unboxed

From out of the box to fully working: one exe that looks at what is inside and plugged into a Windows PC and installs the matching drivers and vendor software.

- Logitech G mouse plugged in -> **Logitech G HUB**
- Razer headset -> **Razer Synapse 4**
- Corsair / SteelSeries / NZXT / HyperX / ROCCAT / Elgato -> their app
- NVIDIA GPU -> **NVIDIA App**, AMD GPU -> **AMD Adrenalin**, Intel -> **Intel Driver & Support Assistant**
- Dell / Lenovo / HP laptop -> the maker's driver + BIOS tool
- Every missing or outdated driver Windows Update has -> installed

Works on existing PCs (update mode) and on fresh Windows installs. Needs internet.

<p align="center"><img src="assets/screenshot.png" width="900" alt="Unboxed on a gaming PC: tiles for the processor, graphics, memory and drivers, an Update all button, and a card for every device with its app and update status"></p>
<p align="center"><sub>Unboxed on a real gaming PC: every device, its app, and whether it needs an update</sub></p>

## Use it

1. Download `Unboxed.exe` from [Releases](../../releases).
2. Run it and accept the admin prompt. Windows may show "Windows protected your PC" because the exe is not code-signed yet: click **More info -> Run anyway**.
3. It scans the PC (about 10-20 seconds) and shows a card for every device: its app and whether it is **Not installed**, has an **Update available** or is **Up to date** (asked from winget).
4. Press **Update all**. A restore point is made first, then Windows Update drivers, then each app, with progress for every step.

Untick a device app on its card to skip it, click a popular app to add it, or see everything in one list on the **Apps** page. **Activity** shows the log, **Settings** has dark mode (remembered), the restore point, Windows Update drivers and a driver backup.

Requires Windows 10 1903 or later / Windows 11. Nothing else, .NET Framework 4.8 is built into Windows.

### Command line (advanced)

```
Unboxed.exe /scan     list hardware and what would be installed, change nothing
Unboxed.exe /auto     install everything recommended without asking
    /apps        also install the popular apps
    /nowu        skip Windows Update drivers
    /norestore   no restore point
    /backup      export current drivers first (pnputil)
```

Exit code: `0` all done, `1` something was not done, `2` error.
In `/auto`, items that need a person (vendor web pages, installers with their own window) are skipped and listed in the log.

Logs: `%ProgramData%\Unboxed\logs`
Driver backups: `%ProgramData%\Unboxed\DriverBackup`

## How it works

1. **Scan** (WMI): PC maker and model, laptop or desktop, motherboard, CPU, GPUs (PCI vendor ID), every USB and Bluetooth device (USB vendor ID + product ID + the product name the device reports), and devices with driver errors.
2. **Match** the scan against `catalog/catalog.json`.
3. **Check for updates**: one `winget list` shows which of the matched apps are installed, up to date or have a newer version.
4. **Install**, in this order: restore point -> Windows Update drivers -> runtimes -> maker tools -> graphics -> chipset -> peripheral apps -> apps.
   Each package installs with **winget** if possible, then a **direct download** (https only, Authenticode signature and publisher checked), then by opening the **vendor's download page** (for vendors like AMD and ASUS that block direct downloads).

## Adding hardware (no new build needed)

The exe downloads the newest `catalog/catalog.json` from this repo every time it starts (falls back to the copy built into the exe). To support a new brand, add a package and a rule, then push:

```json
{ "id": "wooting-wootility", "name": "Wootility", "category": "peripherals",
  "winget": "Vendor.PackageId", "detectName": "Wootility" }
```
```json
{ "package": "wooting-wootility", "match": "usb", "vid": "31E3", "reason": "Wooting keyboard: {name}" }
```

Rule fields:

| field | used with | meaning |
|---|---|---|
| `match` | all | `usb`, `gpu`, `cpu`, `board`, `system`, `memory`, `always` |
| `vid`, `pids` | usb | USB vendor ID, optional list of product IDs |
| `nameRegex` | usb, gpu, cpu, board, system, memory | regex on device / GPU / CPU / board / model name / RAM part number |
| `classes` | usb | device must have one of these Windows classes (`HIDClass`, `Mouse`, `Keyboard`, `MEDIA`, ...) |
| `pciVendor` | gpu | `10DE` NVIDIA, `1002` AMD, `8086` Intel |
| `vendorRegex` | cpu, board, system, memory | regex on the manufacturer |
| `formFactor` | all | `laptop` or `desktop` |
| `optional` | all | listed but not ticked |
| `fallback` | usb | only when no specific rule matched any device of that brand |

Find a device's VID/PID: run `Unboxed.exe /scan` and look in the log, or Device Manager -> device -> Details -> Hardware Ids.
Find a winget ID: `winget search <name>`.
To test a catalog before pushing, put `catalog.json` next to the exe - a local file wins.

## Build

Push to `main` -> GitHub Actions builds the exe (Artifacts on the run page).
Push a tag like `v0.1.0` -> the exe is attached to a GitHub Release.

Local build (Windows, .NET SDK 8+): `dotnet build src/Unboxed/Unboxed.csproj -c Release -o out`

The window is WPF (part of .NET Framework 4.8, nothing to install). `Unboxed.exe /selftest <folder>` renders every screen with sample data to PNG files; the GitHub build runs it and puts the pictures and the build log on the `ci-screens` branch.

## Known limits

- Online only. A fresh install with no working network driver needs the network driver first (USB tether or a driver on a USB stick).
- winget is needed for most packages. On a fresh install the tool tries to register App Installer; if that fails, update **App Installer** from the Microsoft Store.
- Per-user apps (Discord, Telegram) install into the account that approved the admin prompt.
- Not code-signed yet, so SmartScreen warns on first run (signing through SignPath Foundation is being set up, see below).

## Uninstall

Unboxed is a single exe with no installer:

1. Delete `Unboxed.exe`.
2. Optional: delete `C:\ProgramData\Unboxed` (logs and the driver backup, if you made one) and the registry key `HKEY_CURRENT_USER\Software\Unboxed` (the light / dark and update check settings).

Drivers and apps that Unboxed installed are normal Windows programs: remove them in **Settings > Apps > Installed apps** like any other app. A restore point Unboxed made can undo driver changes in **System Restore**.

## Privacy

Unboxed does not collect or send information about you or your PC. It only downloads: the device list and update check from GitHub, update information from winget, and the drivers and apps you choose. The update check on start can be turned off in **Settings > Privacy**. Details are in the [privacy policy](CODE_SIGNING.md#privacy-policy).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

Team: committer, reviewer and approver - [cutthroat361](https://github.com/cutthroat361). Which files are signed, how they are built and approved, and what Unboxed changes on your PC: [Code signing policy](CODE_SIGNING.md).

## License

[MIT](LICENSE)

