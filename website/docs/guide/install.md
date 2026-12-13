# 安装与更新

本指南以当前源码为准。已发布版本的架构和功能以 [GitHub Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 上的对应说明为准。

## 系统要求

- Windows 10（Build 19041 或更高）或 Windows 11。
- x64 或 ARM64。双架构 `.msixbundle` 由 Windows 选择与设备匹配的应用包。
- 离线安装脚本使用 Windows PowerShell 5.1。交付 ZIP 附带两种架构所需的 Windows App Runtime，脚本会按设备选用依赖。

## 首次安装

1. 从 [GitHub Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载 `BiliFluent-<version>.zip` 并完整解压。
2. 双击解压目录里的 `安装 BiliFluent.cmd`，在 Windows 权限提示中确认。
3. 安装完成后，从「开始」菜单打开 BiliFluent。

脚本会核验交付文件，并将发布者公钥证书导入本机「受信任的人」（`TrustedPeople`），不导入「受信任的根证书颁发机构」。BiliFluent 使用独立的包身份，可与官方客户端共存。

如需先检查环境，在解压目录打开 Windows PowerShell：

```powershell
# 只读预检
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1

# 安装
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -Install
```

## 自动更新与手动升级

- **Windows 11（含框架依赖自动更新）**：正式版内嵌 `Update.appinstaller`，并在 `<Dependencies>` 中声明 x64 / ARM64 微软原签 `WindowsAppRuntime` 框架包。系统在应用启动时（间隔至少 4 小时）与后台静默检查更新，即使新版本升级了 Windows App SDK 运行时，也会按设备架构自动补齐依赖与应用更新。已信任发布者证书时，也可直接下载并双击正式版附件中的 `Update.appinstaller` 在线安装，无需下载完整离线 ZIP。
- **Windows 10、离线环境或需要手动更新**：下载新版 ZIP 并再次运行安装脚本。已有 BiliFluent x64 安装可通过保留的包身份原位升级。
- **预发布版**：从 Releases 手动下载。自动更新通道指向最新正式版。

Windows 提示安装失败时，先确认 ZIP 已完整解压、系统版本满足要求。仍失败可到 [Issues](https://github.com/Better-Native-APPs/BiliFluent/issues) 提交错误码和[脱敏后的诊断信息](./privacy-and-logging.md)。

## 卸载

在 Windows「设置 → 应用」中找到 BiliFluent 并卸载。
