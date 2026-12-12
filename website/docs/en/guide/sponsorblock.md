# SponsorBlock

SponsorBlock marks segments such as sponsorships, intros, outros, and filler on the playback timeline. After enabling it in Settings, choose whether to skip each category automatically or on request. You can also manage the creator allowlist, edit local drafts, or contribute a segment.

## Network access and privacy

- **Read segments online:** Off by default. When it's off, SponsorBlock uses local drafts and does not query a server for segments.
- **Report segment views:** This is a separate permission. Even when enabled, a report is sent only when you click the report action.
- The default endpoints, `https://bsb.prts.cc` and `https://bsb.mugendaimewtype.com`, are maintained by the community continuation [BilibiliSponsorBlock/plugin](https://github.com/BilibiliSponsorBlock/plugin). The client can switch between HTTPS endpoints and use jsDelivr as a fallback source for the server list.
- Automatic refresh waits 24 hours after a successful refresh. In the network and privacy settings, you can also refresh the list manually or enter a custom address. Optional HTTP mirror fallback is read-only: votes and submissions don't use the unencrypted mirror.

When online lookup is allowed, segment queries use a hash prefix of the video ID without sending Bilibili credentials. Auto-skipped segments don't count toward the effective playback buffer, so the player can prepare content past the skip point.

See [Privacy and logging](./privacy-and-logging.md) for other network features.
