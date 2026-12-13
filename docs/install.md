# 安装 BiliFluent

BiliFluent 的包身份为 `BiliFluent` / `CN=BiliFluent`，可与官方客户端及上游「哔哩助理」并存。本页以当前源码为准，已发布版本的架构和功能见对应 Release 说明。

## 系统要求

- Windows 10（Build 19041 及以上）或 Windows 11。
- x64 或 ARM64。Windows 从双架构 `.msixbundle` 中选择适合本机的应用包。
- 离线安装脚本使用 Windows PowerShell 5.1。

交付 ZIP 包含两种架构的离线 Windows App Runtime。安装脚本选用本机架构的依赖，系统已有相同或更新版本时跳过。

## 安装步骤

### 便捷安装

1. 从 [BiliFluent Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载 `BiliFluent-<version>.zip` 并完整解压。
2. 双击解压目录中的 `安装 BiliFluent.cmd`。
3. 弹出 UAC 提权提示时确认允许。脚本会自动核验文件哈希、将公钥证书导入 `LocalMachine\TrustedPeople`、部署离线框架包并安装应用。
4. 安装完成后，在「开始」菜单启动 **BiliFluent**。

> **证书说明**：证书仅导入「受信任的人」（`TrustedPeople`），不会导入「受信任的根证书颁发机构」（`Root`）。

### PowerShell 手动安装

在解压目录打开 Windows PowerShell：

```powershell
# 1. 只读预检
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1

# 2. 正式安装
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -Install
```

若希望手动导入证书，可在管理员 PowerShell 中运行：

```powershell
Import-Certificate -FilePath .\payload\BiliFluent.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

随后回到普通用户窗口执行 `.\Install.ps1 -Install`。当前发布证书指纹为 `6727300457DD924DAD363FDD27C5166E0E62CF32`。

## 更新与卸载

- **Windows 11 原生在线安装与自动更新（含框架依赖）**：正式版内嵌 `Update.appinstaller`，清单通过 `<Dependencies>` 一并声明了 x64 / ARM64 微软原签 `WindowsAppRuntime` 框架包。系统在应用启动时（间隔至少 4 小时）及后台静默检查更新，即使后续升级 Windows App SDK 运行时，也会按本机架构自动按需拉取对应依赖与应用更新。已信任发布者证书的 Windows 11 用户，也可直接下载并双击 Release 附件中的 `Update.appinstaller` 在线安装（本机已有相同或更新的运行时会自动跳过，无需下载全量离线 ZIP）。
- **离线安装与手动更新**：Windows 10 或无网环境请下载新版 ZIP，解压后重跑 `安装 BiliFluent.cmd`。现有 BiliFluent x64 安装可原位升级。自动通道指向最新正式版，预发布版请从 Releases 手动下载。
- **卸载**：在 Windows「设置 → 应用 → 安装的应用」中找到 BiliFluent 点击「卸载」。如需移除证书，可在计算机证书控制台的「受信任的人」分类中按指纹删除。

## 排障

若安装遇到错误：
1. 确认已完整解压 ZIP，未在压缩包内部运行。
2. 确认系统是 x64 或 ARM64，且版本不低于 Build 19041。使用只读预检可查看当前环境和依赖。
3. 若提示权限或策略受限，确认当前账户具备管理员权限，或检查侧加载组策略。
4. 反馈问题时请附上错误码与脱敏后的日志，提交至 [BiliFluent Issues](https://github.com/Better-Native-APPs/BiliFluent/issues)。

---

*基于 Richasy 的「哔哩助理」(Bili Copilot) 二次开发，遵循 GPL-3.0 协议。*
[关于项目](./about.md) · [播放指南](./player.md) · [源码构建与 CI](https://better-native-apps.github.io/BiliFluent/guide/development)
