# 隐私与日志

## 账号与本地存储

视频、动态等核心内容直接从哔哩哔哩接口和 CDN 获取。登录 Token 与 Cookie 由 Windows DPAPI 加密后保存在当前用户的应用 `LocalFolder`。

| 位置 | 用途 |
| --- | --- |
| `LocalFolder` | 保存加密的登录凭据。 |
| `LocalCacheFolder` | 保存自动画质的本机解码能力记录。 |
| `TemporaryFolder` | 存放封面、文章和失效收藏等临时缓存，也是应用日志的首选目录。Windows 可回收这些临时文件。 |

「设置 → 缓存与日志」可清除临时缓存和未占用的日志。失效收藏还原会使用失效视频的 AV 号查询 B 站和第三方公开归档；可在「设置 → 通知与系统集成」关闭。[空降助手的联网许可](./sponsorblock.md)单独管理。Windows 原生更新会连接 GitHub Releases。

## 本地日志与播放诊断

在「设置 → 缓存与日志 → 日志记录」打开日志目录或调整日志级别。Release 构建默认记录 Error 及以上级别，Debug 构建默认记录所有级别。播放卡顿诊断与性能采样默认关闭，可按需开启。

提交 [Issue](https://github.com/Better-Native-APPs/BiliFluent/issues) 前，请检查附件，删除个人信息、本地路径和登录凭据。

## 匿名错误报告

尚未作出选择时，应用会弹窗询问。复选框默认勾选，但在你保留勾选并确认前不发送报告。你也可以在「设置 → 缓存与日志 → 日志记录」开启或关闭。

报告包含脱敏的异常摘要、运行环境和故障上下文；播放故障可能附带当前公开媒体标识和播放参数。发送端不使用 Cookie，也不发送账号凭据。可在询问弹窗中查看示例，或阅读[客户端脱敏源码](https://github.com/Better-Native-APPs/BiliFluent/blob/main/src/Desktop/BiliFluent.App/Diagnostics/ErrorTelemetrySanitizer.cs)。
