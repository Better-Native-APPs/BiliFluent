# Install and update

This guide follows the current source. Check the notes for your version on [GitHub Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) for its supported architectures and features.

## Requirements

- Windows 10 (build 19041 or later) or Windows 11.
- x64 or ARM64. Windows selects the matching app package from the dual-architecture `.msixbundle`.
- The offline installation script uses Windows PowerShell 5.1. The ZIP includes the Windows App Runtime for both architectures and the script selects the matching dependency.

## First install

1. Download `BiliFluent-<version>.zip` from [GitHub Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) and extract the entire archive.
2. Double-click `安装 BiliFluent.cmd` (Install BiliFluent) and approve the Windows permission prompt.
3. Open BiliFluent from the Start menu.

The script verifies the delivery files and imports the publisher certificate into the local machine's Trusted People store, not the Trusted Root Certification Authorities store. BiliFluent uses a separate package identity and can coexist with the official client.

To check your installation environment first, open Windows PowerShell in the extracted directory:

```powershell
# Read-only preflight
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1

# Install
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -Install
```

## Automatic and manual updates

- **Windows 11 (including framework dependencies):** Stable packages embed `Update.appinstaller` with `<Dependencies>` entries for the Microsoft-signed x64 and ARM64 `WindowsAppRuntime` packages. Windows checks at app launch (at most once every four hours) and schedules silent background updates, automatically fetching only the matching architecture's runtime if a new release upgrades Windows App SDK. If you already trust the publisher certificate, you can also open the stable release's `Update.appinstaller` attachment directly for a lightweight online install without downloading the full offline ZIP.
- **Windows 10, offline environments, or manual updates:** Download the new ZIP and run the installation script again. The bundle retains the package identity for in-place upgrades from an existing x64 BiliFluent installation.
- **Prereleases:** Download these manually from Releases. The automatic update channel points to the latest stable release.

If installation fails, check that you extracted the entire ZIP and that your Windows version meets the requirements. If it still fails, open an [issue](https://github.com/Better-Native-APPs/BiliFluent/issues) with the error code and [redacted diagnostics](./privacy-and-logging.md).

## Uninstall

Find BiliFluent in **Settings → Apps** in Windows and uninstall it.
