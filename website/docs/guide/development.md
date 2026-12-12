# 从源码构建

在 Windows 上构建桌面应用。需要支持 .NET 11 的 Visual Studio 2026 或 Build Tools（含桌面开发与 Windows App SDK 组件）、Windows SDK 10.0.26100.0 x64 工具和 7-Zip。`.NET SDK` 由 [`global.json`](https://github.com/Better-Native-APPs/BiliFluent/blob/main/global.json) 指定，当前基线为 `11.0.101`，允许滚动到同一功能带的较新补丁。

## 获取源码

```powershell
git clone https://github.com/Better-Native-APPs/BiliFluent.git
cd BiliFluent
.\scripts\ci\Provision-NativeAssets.ps1
```

准备脚本为 x64 和 ARM64 下载固定版本的 libmpv，并校验归档及解包文件的 SHA-256。下载来源及校验值见 [`scripts/native-assets.json`](https://github.com/Better-Native-APPs/BiliFluent/blob/main/scripts/native-assets.json)。

桌面解决方案是 `src/BiliFluent.sln`，主项目位于 `src/Desktop/BiliFluent.App/`。BiliKernel、BiliFluent.WinUIKernel、BiliFluent.Mpv 和 Danmaku.Legacy 作为源码项目引用，无需额外的子模块或本地 NuGet 源。

## 构建签名交付包

在 Windows PowerShell 中运行以下命令，将 `<证书指纹>` 替换为本地 `CurrentUser\My` 中包含私钥的代码签名证书指纹。发布者主题须为 `CN=BiliFluent`。

```powershell
.\scripts\Build-Release.ps1 -CertificateThumbprint <证书指纹>
.\scripts\local-release\Make-Delivery.ps1 -CertificateThumbprint <证书指纹>
```

默认生成 x64 和 ARM64 包，并在 `artifacts/release/` 生成双架构 `.msixbundle` 和带离线依赖的交付 ZIP。包版本来自应用清单的 `Identity Version`。CI 的[升级兼容检查](https://github.com/Better-Native-APPs/BiliFluent/blob/main/scripts/ci/Test-UpgradeContract.ps1)会校验包身份、COM 注册、可执行文件名和保留的设置键等。

提交格式、分支和发布流程见[贡献指南](https://github.com/Better-Native-APPs/BiliFluent/blob/main/CONTRIBUTING.md)。
