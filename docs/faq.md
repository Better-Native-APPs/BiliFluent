# 常见问题

## BiliFluent 是什么？
BiliFluent 是采用 Fluent UI 与 WinUI 3 原生控件、专为 Windows 优化的哔哩哔哩第三方桌面客户端。无广告，注重低资源占用与流畅播放。项目基于 Richasy 开源的「哔哩助理」([Bili Copilot](https://github.com/Richasy/Bili.Copilot)) 二次开发，遵循 GPL-3.0 协议。

## 如何安装与更新？是否会与官方客户端冲突？
- **独立共存**：包身份为 `BiliFluent` / `CN=BiliFluent`，不覆盖官方桌面客户端或原「哔哩助理」，配置互相独立。
- **首次安装**：从 [GitHub Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载 `BiliFluent-<version>.zip`（已内置离线 Windows App SDK 运行时），解压后双击 `安装 BiliFluent.cmd`，UAC 确认后完成安装；或通过 PowerShell 执行 `Install.ps1 -Install`。
- **自动更新（自 2.2612.2.0 起）**：Windows 11 用户安装正式版后，Windows 系统会通过内嵌的 MSIX App Installer 在启动与后台静默检查并完成差分升级；Windows 10 或已信任证书的用户也可直接双击 Release 附件中的 `Update.appinstaller` 启用同一自动更新通道。也可随时下载新版 ZIP 覆盖升级。

## 低配设备和平板有哪些优化？
1. **mpv 内嵌省电弹幕**：默认基于 libass 渲染，大幅降低 CPU 与显存占用。
2. **显存自适应渲染预设**：「设置 → 播放与画质 → MPV 附加设置 → 内置配置切换」默认「自动」，专用显存不足 1.5 GB（多数核显）自动启用 `profile=fast`。
3. **动态清晰度与设备上限保护**：默认「自动」结合网速、显示器分辨率与解码能力选档，持续丢帧时自动降档并短期记忆上限。
4. **播放资源及时释放**：关闭视频窗口时即时完全释放 mpv 实例与显存。
5. **进度合并刷新与合理缓存**：节流合并高频进度通知，默认前向缓冲 64 MiB、后向缓冲 32 MiB。
6. **后台效率模式**：窗口最小化且无播放任务时自动进入 Windows 效率模式（EcoQoS）。
7. **WMP 风格全屏**：支持双击画面或 `F` / `F11` / `Esc` 快捷切换。

## 播放卡顿、掉帧如何处理？
1. 在**播放器弹幕显示面板**确认弹幕渲染方式为「mpv 内嵌（省电）」。
2. 在「设置 → 播放与画质 → 播放控制」将编码偏好设置为「AVC/H.264」。
3. 在「设置 → 播放与画质 → MPV 附加设置」确认「内置配置切换」为「自动」或手动改为「快速」。
4. 适当降低播放清晰度，并更新显卡驱动以确保硬解支持正常。
5. 如仍频繁卡顿，可在「设置 → 缓存与日志 → 日志记录」开启 **「播放卡顿诊断」**（默认关闭，不记录观看内容），复现后附脱敏日志反馈。

## 画面黑屏或异常怎么办？
1. 关闭播放窗口后重新打开。
2. 在「设置 → 播放与画质 → MPV 附加设置」切换 D3D11 适配器或 Vulkan 设备（或恢复为 `Auto`）。
3. 若在「设置 → 播放与画质 → 播放行为」启用了自定义 `mpv.conf`，请先切回默认解码方式排查自定义参数冲突。
4. 开启「设置 → 缓存与日志 → 日志记录 → 播放卡顿诊断」并导出脱敏日志提交 Issue 排查。

## 没有大会员能播放大会员内容吗？
不能。清晰度上限与大会员专享权益由账号本身权限决定，应用不提供破解或绕过功能。

## 什么是空降助手？节点无法连接怎么办？
内置基于 SponsorBlock 协议的片段跳过功能，支持自动或提示跳过合作广告、片头片尾与闲聊片段，可在「设置 → 空降助手」自定义策略。
原 `bsbsb.top` 公共服务已于 2026-12-04 停服，BiliFluent 现默认接入社区接续项目 `BilibiliSponsorBlock/plugin` 的双 HTTPS 节点（`https://bsb.prts.cc` 与 `https://bsb.mugendaimewtype.com`），并支持自动故障切换与每 24 小时 OTA 刷新节点清单；如网络环境受限，可在「设置 → 空降助手 → 联网与隐私」点击手动更新节点清单或填写自定义服务器地址。

## 如何反馈问题？
前往 [BiliFluent Issues](https://github.com/Better-Native-APPs/BiliFluent/issues) 提交反馈，提供应用版本、Windows 版本、硬件信息与复现步骤。上传日志或截图前请务必脱敏，删除个人用户名、本地路径、Cookie 或 Token 等信息。
