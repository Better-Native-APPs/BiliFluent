# 隐私与数据安全

BiliFluent 是开源无广告应用，不包含广告追踪。匿名错误报告由你决定是否开启。

## 数据请求与凭据安全

- **哔哩哔哩接口直连**：核心内容与播放请求直接发往哔哩哔哩接口及其 CDN，不经过自建中转服务器；正式构建启用 TLS 证书校验。
- **DPAPI 加密凭据**：登录 Token 与 Cookie 经 **Windows 数据保护（DPAPI）** 加密，保存在当前 Windows 用户的应用 `LocalFolder`，不以明文存储。
- **本地缓存**：自动画质在 `LocalCacheFolder` 暂存设备解码能力记录；封面、文章与失效收藏缓存存放在 Windows 管理的 `TemporaryFolder`，系统可回收这些文件。

## 本地日志与诊断

- 应用日志优先保存在 `TemporaryFolder`。可在「设置 → 缓存与日志 → 日志记录」打开目录或调整日志级别：Release 默认记录 Error 及以上，Debug 默认记录所有级别。
- 「播放卡顿诊断」与「性能采样」开关默认关闭，开启后仅用于记录播放状态与性能指标，**不记录用户观看内容**。
- 提交 Issue 反馈前，请人工检查并删除日志中的用户名、本地用户目录路径（如 `%USERPROFILE%`）、Cookie 与 Token 等信息；排查问题无需提供签名证书私钥或密码。

## 匿名错误报告

尚未作出选择时，应用会弹窗询问。复选框默认勾选，可取消；只有保留勾选并确认，或在「设置 → 缓存与日志 → 日志记录」主动开启后，才会发送错误报告。你可以随时关闭。

报告发送到 BiliFluent 的错误报告服务，包含脱敏的异常类型、错误码、精简堆栈、运行环境和故障上下文。播放故障可能附带当前公开媒体标识和播放参数。发送客户端不使用 Cookie 或发送账号凭据。弹窗提供报告示例，也可查阅[客户端脱敏源码](https://github.com/Better-Native-APPs/BiliFluent/blob/main/src/Desktop/BiliFluent.App/Diagnostics/ErrorTelemetrySanitizer.cs)。

## 第三方拓展与系统更新服务

以下功能可能连接非哔哩哔哩域名：

- **空降助手（SponsorBlock）**：「允许联网读取片段」与「允许上报观看」分开设置，默认关闭。片段查询使用视频标识的哈希前缀，不发送哔哩哔哩账号凭据；观看上报须手动触发。默认连接社区 HTTPS 节点，jsDelivr 可作为节点清单的备用来源。开启可选的 HTTP 镜像回退后，也只用于读取；投票与提交不走明文镜像。
- **收藏夹失效视频信息还原**：默认开启，可在「设置 → 通知与系统集成」随时关闭。仅对收藏夹中已失效的视频使用其 AV 号向 B 站接口及第三方公开归档站（`biliplus.com`、`jijidown.com`）查询原始标题、封面、UP 主与简介；结果缓存在 Windows 系统临时目录（`TemporaryFolder`），可随 Windows 存储感知自动回收，也可通过关闭开关或点击「清除缓存」立即清除。
- **Windows 原生自动更新检查**：Windows 11 的 App Installer 会按正式版内嵌清单访问 GitHub Releases，检查和下载正式版更新。

---

*基于 Richasy 的「哔哩助理」(Bili Copilot) 二次开发，遵循 GPL-3.0 协议。*
[关于项目](./about.md) · [账号登录](./sign-in.md) · [GitHub 仓库](https://github.com/Better-Native-APPs/BiliFluent)
