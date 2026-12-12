# Privacy and logging

## Account and local storage

The app fetches videos, feeds, and other core content directly from Bilibili APIs and CDNs. Windows DPAPI encrypts sign-in tokens and cookies in the current user's app `LocalFolder`.

| Location | Purpose |
| --- | --- |
| `LocalFolder` | Encrypted sign-in credentials. |
| `LocalCacheFolder` | Device decoding limits remembered by Auto quality. |
| `TemporaryFolder` | Cover, article, and unavailable-favorite caches, and the preferred location for app logs. Windows can reclaim these temporary files. |

In **Settings → Cache & logging**, you can clear temporary caches and logs that aren't in use. Unavailable-favorite lookup sends the video's AV ID to Bilibili and public archives. Turn it off under **Settings → Notifications & system**. [SponsorBlock permissions](./sponsorblock.md) are separate. Windows connects to GitHub Releases for native update checks.

## Local logs and playback diagnostics

In **Settings → Cache & logging**, expand the logging settings to open the log folder or change the log level. Release builds log Error and above by default; Debug builds log all levels by default. Playback stutter diagnostics and performance sampling are off by default.

Before attaching logs to a GitHub [issue](https://github.com/Better-Native-APPs/BiliFluent/issues), remove personal details, local paths, and credentials.

## Anonymous error reports

The app asks if you haven't made a choice. The checkbox is selected initially, but the app sends nothing until you confirm with it selected. You can also enable or disable error reporting in the logging settings.

Reports contain a redacted exception summary, runtime environment, and failure context. Playback failures may include the current public media ID and playback parameters. The reporting client does not use cookies or send account credentials. The consent dialog shows a sample; the [client redaction code](https://github.com/Better-Native-APPs/BiliFluent/blob/main/src/Desktop/BiliFluent.App/Diagnostics/ErrorTelemetrySanitizer.cs) is public.
