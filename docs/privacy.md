# 隐私与数据安全

BiliFluent 为开源无广告应用，尊重并保护用户隐私，不包含任何遥测埋点或广告追踪。

## 数据请求与凭据安全

- **哔哩哔哩接口直连**：核心内容与播放请求直接发往哔哩哔哩接口及其 CDN，不经过自建中转服务器；正式构建启用 TLS 证书校验。
- **DPAPI 加密凭据**：登录 Token 与 Cookie 经 **Windows 数据保护（DPAPI）** 加密后仅保存在当前 Windows 用户的应用私有数据目录中，不以明文存储，也不会上传至任何第三方服务器。

## 本地日志与诊断

- 应用日志保存在「设置 → 通用 → 日志记录」对应的本地日志目录中。
- 「播放卡顿诊断」与「性能采样」开关默认关闭，开启后仅用于记录播放状态与性能指标，**不记录用户观看内容**。
- 提交 Issue 反馈前，请人工检查并删除日志中的用户名、本地用户目录路径（如 `%USERPROFILE%`）、Cookie 与 Token 等信息；排查问题无需提供签名证书私钥或密码。

## 第三方拓展与系统更新服务

以下功能会在启用或系统检查时连接非哔哩哔哩域名，均为公开只读或按需触发，不发送哔哩哔哩账号凭据：

- **空降助手（SponsorBlock）**：在「设置 → 空降助手」启用后，默认连接社区接续项目 `BilibiliSponsorBlock/plugin` 的 HTTPS 节点（主节点 `https://bsb.prts.cc`、镜像 `https://bsb.mugendaimewtype.com`），并每 24 小时从 jsDelivr 拉取上游 `ota/servers.json` 节点清单（亦支持填写自定义服务器或按需开启只读 HTTP 镜像回退）。查询片段仅发送视频标识哈希前缀，不包含 B 站账号信息；投票与提交等写入操作绝不走明文 HTTP 镜像。
- **收藏夹失效视频信息还原**：默认开启，可在「设置 → 通用」随时关闭。仅对收藏夹中已失效的视频使用其 AV 号向 B 站接口及第三方公开归档站（`biliplus.com`、`jijidown.com`）查询原始标题、封面、UP 主与简介；结果缓存在 Windows 系统临时目录（`TemporaryFolder`），可随 Windows 存储感知自动回收，也可通过关闭开关或点击「清除缓存」立即清除。
- **Windows 原生自动更新检查**：安装 `2.2612.2.0` 及以上正式版后，Windows App Installer 会按内嵌清单定期请求 GitHub Releases（`github.com/Better-Native-APPs/BiliFluent/releases/latest/download/Update.appinstaller`）以检查并下载新版本安装包，请求中不携带任何用户或账号数据。

---

*基于 Richasy 的「哔哩助理」(Bili Copilot) 二次开发，遵循 GPL-3.0 协议。*
[关于项目](./about.md) · [账号登录](./sign-in.md) · [GitHub 仓库](https://github.com/Better-Native-APPs/BiliFluent)
