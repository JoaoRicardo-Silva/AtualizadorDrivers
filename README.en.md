<p align="center">
  <img src="src/logo.png" alt="Driver Updater logo" width="180">
</p>

<h1 align="center">Driver Updater</h1>

<p align="center">
  <b>Windows Update &middot; NVIDIA &middot; AMD &middot; Intel &middot; Intel Wi-Fi/Bluetooth</b><br>
  <sub>WPF &middot; .NET 8 &middot; Windows 10/11 x64</sub>
</p>

<p align="center">
  <a href="README.md">Português (BR)</a> &middot; <a href="README.en.md">English</a>
</p>

---

Windows desktop application that finds and installs **driver updates** from multiple official
sources: **Windows Update / Microsoft Update** (WUAPI) and the **NVIDIA, AMD, Intel and Intel
Wi-Fi/Bluetooth** vendor sites. Driver Booster style interface: driver list, per-item status,
progress bar, an **Update all** button and a checkbox to **create a restore point** before
installing.

> It uses no driver database of its own and no paid catalog. Every source is queried at the
> official origin: the Windows Update Agent API, the NVIDIA driver site lookup API, the Intel
> download pages (graphics) and the Intel Wi-Fi and Bluetooth download pages, plus the AMD
> download page.

---

## 1. Requirements

| Item | Version |
|---|---|
| Windows | 10 or 11 (x64) |
| .NET | SDK 8.0 (to build) · `Microsoft.WindowsDesktop.App 8.x` runtime (to run) |
| Permission | Administrator (the app requests elevation through UAC) |
| Services | `Windows Update` (`wuauserv`) running · `System Restore` for the restore point |

Install the SDK if you do not have it yet:

```powershell
winget install Microsoft.DotNet.SDK.8
```

---

## 2. Build and run

```powershell
# in the project folder
.\build.ps1          # builds in Release
.\run.ps1            # builds (if needed) and opens with UAC
```

Or directly with dotnet:

```powershell
dotnet build AtualizadorDrivers.sln -c Release
.\src\AtualizadorDrivers\bin\Release\net8.0-windows\AtualizadorDrivers.exe
```

Produce a **single .exe** that runs without .NET installed (to take to another PC):

```powershell
.\build.ps1 -SelfContained
# output: .\publish\AtualizadorDrivers.exe
```

You can also open `AtualizadorDrivers.sln` in Visual Studio 2022 and run it with F5.

---

## 3. How to use

1. Open the app (accept the UAC prompt).
2. Click **Check for updates** — it queries Microsoft Update and, if unavailable, falls back
   automatically to the standard Windows Update. With **Include vendors** checked, it also
   queries NVIDIA, AMD, Intel and Intel Wi-Fi/Bluetooth in parallel.
3. Use the **Source** filter to see a single origin. Each row shows source, class, manufacturer,
   new version, installed version, date, size and whether a reboot is required.
   Check/uncheck whatever you want (everything starts checked).
4. Leave **Create a restore point before installing** checked (recommended) and
   **Back up current drivers**.
5. Click **Update all** (or **Update selected**). Progress is shown per item.
6. If any driver requires a reboot, the app asks whether to restart now. With
   **Restart the computer automatically when finished** checked, it restarts on its own after a
   60-second countdown instead of asking (cancel with `shutdown /a`).
7. The **Installed drivers** tab lists every driver on the PC (WMI `Win32_PnPSignedDriver`),
   with search by name, class, version, INF or manufacturer.

---

## 4. Safety

- **Restore point**: created through `SRSetRestorePointW` (`srclient.dll`) with the
  `DEVICE_DRIVER_INSTALL` type. The app enables System Protection on the Windows drive when it is
  off and temporarily clears the one-restore-point-per-24-hours limit
  (`SystemRestorePointCreationFrequency`), restoring the original value at the end.
  If the restore point fails, the app **asks** before continuing.
- **Driver backup**: `pnputil /export-driver *` into
  `%ProgramData%\AtualizadorDrivers\Backups\drivers-YYYYMMDD-HHMMSS`.
- **Signed drivers**: Windows Update packages have already gone through Microsoft validation.
  Vendor installers pass **three gates** before running: the URL host must be on the allowlist
  (`download.nvidia.com`, `downloadmirror.intel.com`, `drivers.amd.com`, `www.amd.com`), every
  HTTP redirect is revalidated against that same allowlist, and the `.exe` **Authenticode**
  signature must be valid **and** issued to the expected publisher (NVIDIA, Advanced Micro
  Devices or Intel) for that update's source.
- **Download integrity**: the installer is written to a `.part` file and only moved into place
  once the byte count matches `Content-Length`, so a cancelled or failed download never leaves a
  truncated `.exe` behind.
- **Automatic restart**: only runs when at least one installed driver reported that a reboot is
  required, and only if the checkbox is checked. It uses `shutdown /r /t 60`, so the user can
  still cancel it with `shutdown /a` during the countdown.
- **One driver at a time**: download and installation are sequential, so a single failure does
  not abort the batch.
- **Log**: `%ProgramData%\AtualizadorDrivers\logs\atualizador-YYYYMMDD.log`.

To roll back a problematic driver: *Device Manager → device properties → Driver → Roll Back
Driver*, or *System Restore* using the point the app created.

---

## 5. Structure

```
AtualizadorDrivers.sln
build.ps1 / run.ps1
src/AtualizadorDrivers/
  app.manifest                     elevation (requireAdministrator) + DPI
  logo.ico                         .exe and window icon (generated from src/logo.png)
  App.xaml(.cs)                    startup and global error handling
  MainWindow.xaml(.cs)             window: list, progress, log, tabs
  Themes/Styles.xaml               dark theme (colors, buttons, grid, tabs)
  Models/
    DriverUpdate.cs                driver update + state/progress
    DriverSource.cs                source and package kind enums
    InstalledDriver.cs             already installed driver (inventory)
  Services/
    WindowsUpdateService.cs        WUAPI: search, download, install
    DriverInstallService.cs        routes download/install by package kind
    VendorInstallerService.cs      downloads the official .exe, validates the signature, installs silently
    GpuDetectionService.cs         detects GPU and vendor (WMI + PCI Vendor ID)
    WirelessDetectionService.cs    detects Intel Wi-Fi/Bluetooth adapters (WMI + Vendor ID)
    Http.cs                        HTTP client (20s metadata / no download timeout)
    RestorePointService.cs         restore point (srclient.dll)
    DriverBackupService.cs         export through pnputil
    DriverInventoryService.cs      inventory through WMI
    LogService.cs                  in-memory + file log
    ProcessRunner.cs               runs pnputil/powershell
    ElevationHelper.cs             admin check and machine summary
    Providers/
      IDriverProvider.cs           driver source contract
      ProviderRegistry.cs          runs providers in parallel and aggregates
      WindowsUpdateProvider.cs     WUAPI provider
      NvidiaProvider.cs            official NVIDIA driver API
      AmdProvider.cs               official AMD page (with manual fallback)
      IntelProvider.cs             official Intel download page (graphics)
      IntelWirelessProvider.cs     official Intel Wi-Fi and Bluetooth pages
  ViewModels/
    MainViewModel.cs               orchestrates scan, update, backup
    RelayCommand.cs                sync/async commands
    ObservableObject.cs            INotifyPropertyChanged
  Converters/StateToBrushConverter.cs
```

---

## 6. Known limits

- **Vendor coverage**: the NVIDIA provider uses the official driver site lookup API and compares
  the installed version with the published one. The Intel provider reads the official graphics
  download page (Arc / Iris Xe). The **Intel Wi-Fi/Bluetooth** provider detects Intel wireless
  adapters (Vendor ID `8086` on PCI and `8087` on USB) and reads the official Wi-Fi (ID 19351) and
  Bluetooth (ID 18649) pages of the Intel Download Center. The AMD provider depends on `amd.com`,
  which publishes no stable API: when the page does not respond or changes format, the app
  **does not invent data** and offers only the official link
  (`DriverPackageKind.LinkOnly`), which is opened in the browser.
- **Wi-Fi/Bluetooth version**: the package version (e.g. `24.90.0`) is compared with the same
  components of the installed version (e.g. `24.90.0.3`); the fourth component is ignored.
- **Vendor installers** run silently with the documented arguments
  (`-s -clean -noreboot -noeula` on NVIDIA, `-s -overwrite` on Intel graphics, `-s` on
  Wi-Fi/Bluetooth, `-INSTALL -SILENT` on AMD).
  If a vendor changes those arguments, the installation fails with the exit code in the log.
- **Microsoft Update** may answer `0x8024802A` when the MU service is not registered on the
  machine; in that case the app uses the standard Windows Update and records the warning in the
  log.
- **Cancellation** only happens between one driver and the next: WUAPI calls are synchronous and
  cannot be aborted midway.
- **Driver version**: WUAPI does not expose the version as a field; it is extracted from the
  package title.
- The app does **not** install drivers for unknown devices that are not in Windows Update.

---

## 7. Common issues

| Symptom | Likely cause | Fix |
|---|---|---|
| "Windows component not found" | Windows Update service stopped | `net start wuauserv` |
| No updates found | system is up to date, or driver already current | normal |
| Restore point fails | System Protection off / VSS stopped | the app tries to enable it; check `vssadmin list shadowstorage` |
| Backup exports 0 packages | no third-party driver installed | normal on a VM/clean install |
| UAC does not appear | you ran the `.dll` instead of the `.exe` | run `AtualizadorDrivers.exe` |

---

## License

MIT.
