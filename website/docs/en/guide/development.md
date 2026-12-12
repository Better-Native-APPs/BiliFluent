# Build from source

Build the desktop app on Windows. You'll need Visual Studio 2026 or Build Tools with .NET 11 support, the desktop and Windows App SDK components, Windows SDK 10.0.26100.0 x64 tools, and 7-Zip. [`global.json`](https://github.com/Better-Native-APPs/BiliFluent/blob/main/global.json) sets the .NET SDK baseline to `11.0.101` and allows later patches in the same feature band.

## Get the source

```powershell
git clone https://github.com/Better-Native-APPs/BiliFluent.git
cd BiliFluent
.\scripts\ci\Provision-NativeAssets.ps1
```

The provisioning script downloads pinned x64 and ARM64 builds of libmpv and verifies the SHA-256 hashes of the archives and extracted files. See [`scripts/native-assets.json`](https://github.com/Better-Native-APPs/BiliFluent/blob/main/scripts/native-assets.json) for the sources and hashes.

The desktop solution is `src/BiliFluent.sln`, and the app project is in `src/Desktop/BiliFluent.App/`. BiliKernel, BiliFluent.WinUIKernel, BiliFluent.Mpv, and Danmaku.Legacy are project references; they don't require submodules or a local NuGet feed.

## Build a signed delivery package

Run these commands in Windows PowerShell. Replace `<certificate-thumbprint>` with the thumbprint of a code-signing certificate in `CurrentUser\My` with a private key and the subject `CN=BiliFluent`.

```powershell
.\scripts\Build-Release.ps1 -CertificateThumbprint <certificate-thumbprint>
.\scripts\local-release\Make-Delivery.ps1 -CertificateThumbprint <certificate-thumbprint>
```

The default build produces x64 and ARM64 packages. The dual-architecture `.msixbundle` and the ZIP with offline dependencies go to `artifacts/release/`. The version comes from `Identity Version` in the app manifest. The CI [upgrade contract check](https://github.com/Better-Native-APPs/BiliFluent/blob/main/scripts/ci/Test-UpgradeContract.ps1) validates the package identity, COM registrations, executable name, preserved settings keys, and related compatibility requirements.

See the [contribution guide](https://github.com/Better-Native-APPs/BiliFluent/blob/main/CONTRIBUTING.md) for commit, branch, and release conventions.
