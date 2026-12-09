# Code signing policy

Unboxed releases are not code-signed yet. This policy says how signing works once a certificate is in place: which file is signed, how it is built and approved, what Unboxed sends over the network, and what it changes on your PC.

## What is signed

- `Unboxed.exe`, the file attached to each [GitHub Release](https://github.com/cutthroat361/Unboxed/releases) of this repository.

Signed files are built by GitHub Actions ([`.github/workflows/build.yml`](.github/workflows/build.yml)) on GitHub-hosted runners from the tagged source in this repository. Nothing built anywhere else is signed. The exe contains only this project's own code and its device list ([`catalog/catalog.json`](catalog/catalog.json)); it bundles no third-party binaries. It runs on .NET Framework 4.8 and WPF, which are part of Windows.

Every signing request is approved by hand before the release is published.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [cutthroat361](https://github.com/cutthroat361) |
| Approvers | [cutthroat361](https://github.com/cutthroat361) |

Pull requests from anyone outside the team are reviewed before they are merged. Build scripts and the workflow file get the same review as the code. All team members use two-factor authentication on GitHub and on the signing service.

## Privacy policy

Unboxed does not collect, store or send information about you or your PC. The hardware scan and the log stay on your computer (`C:\ProgramData\Unboxed\logs`).

Unboxed connects to these systems, only to download:

| When | What | From |
|---|---|---|
| Every start | The current device list (`catalog.json`) | GitHub (`raw.githubusercontent.com`) |
| Every start (can be turned off in **Settings > Privacy**), and when you press "Check for updates" | Whether a newer Unboxed exists | GitHub Releases API (`api.github.com`) |
| After the scan | Which installed apps have an update (`winget list`) | winget sources (Microsoft) |
| When you press Update / Install | The drivers and apps you ticked | winget, Microsoft Store, Windows Update, or the device maker's website |
| When you press the update button | The new `Unboxed.exe` | GitHub Releases |

Like any download, these requests show the server your IP address and the name and version of the program asking (for example `Unboxed/0.2.5`). Nothing else is sent.

The drivers and apps Unboxed installs (for example Logitech G HUB or NVIDIA App) are separate programs with their own privacy policies. Unboxed installs them only when you choose to.

## Changes to your system

Unboxed only changes your system when you press **Update all** / **Install**, and the screen shows each step:

- **Restore point** (on by default, can be turned off): creates a Windows restore point first. If System Restore is turned off for the system drive, Unboxed turns it on to do this.
- **Windows Update drivers** (on by default, can be turned off): installs the driver updates Windows Update offers.
- **Driver backup** (off by default): copies the installed drivers to `C:\ProgramData\Unboxed\DriverBackup`.
- **Apps**: installs or updates only the apps that are ticked.
- **Close and retry**: when another program blocks an install, Unboxed offers to close it. It asks first, then opens the program again afterwards.
