# Playback and danmaku

Videos, series, and live streams share the built-in libmpv 0.42 player. It supports `d3d11va` hardware decoding, Windows media controls, and HDR live streams (PQ and HLG). Double-click the picture or press `F` or `F11` to toggle fullscreen. Press `Esc` to exit fullscreen.

## Quality and rendering

Auto quality accounts for account entitlements, download speed, screen resolution, and decoding capacity. For example, it won't select 4K on a 1080p display; a 2K or higher display can qualify if the network and device can keep up. If frames keep dropping and playback falls behind, Auto can lower the quality and temporarily remember the device limit after repeated confirmation. Manual selection bypasses Auto's limits, but still requires the relevant account entitlements.

Standard quality changes can continue playback once the new stream is ready. If an automatic upgrade isn't ready, playback continues at the current quality. Changing HDR, Dolby Vision, Dolby audio, Hi-Res audio, or the track language can still reload the stream.

In **Settings → Playback & quality**, use the additional MPV settings to select a D3D11 adapter or Vulkan device. The default Auto render profile selects `profile=fast` below 1.5 GB of dedicated video memory. This category also contains the shader controls for Anime4K, ArtCNN, NNEDI3 with Adaptive Sharpen, and RAVU, as well as NVIDIA VSR. Changes take effect the next time you open a video or live stream.

## Player controls

- **Gear menu:** Depending on the content, it offers looping, the high-energy progress curve, black bar cropping, and subtitle settings.
- **High-energy progress curve:** Shows Bilibili's high-energy moments just above the progress track on supported videos, without adding height to the controls. Toggle it in the gear menu or in **Settings → Playback & quality**.
- **Brightness gesture:** On laptops that support system brightness control, use a vertical gesture on the left side of the picture to adjust the built-in screen.

## Danmaku renderers

For on-demand videos, change the renderer in the player's danmaku panel or in **Settings → Playback & quality → Danmaku**. Both use the same settings.

| Mode | Behavior |
| --- | --- |
| Auto (default) | Uses Win2D if the filtered 10-second peak count exceeds the threshold or includes Mode 7; otherwise, it uses Composition. The threshold is 80 comments, or 50 when the system reports at most four logical processors to the app. |
| Composition | Uses Windows Composition for ordinary danmaku. Supports mouse hover actions. |
| Win2D | Handles dense danmaku and advanced Mode 7 effects. Supports mouse hover actions and follows the display refresh rate (24–480 Hz). |
| MPV | Renders an embedded ASS track. Select it manually; native hover actions aren't available in this mode. |

Adjust font, size, opacity, area, speed, and outline. Filter by type, keyword, regular expression, or smart blocking level (0–10). Once signed in, you can manually sync Bilibili cloud block rules from the danmaku panel. Interactive danmaku cards for polls, ratings, follows, or related videos have a separate switch.

If playback stutters, turn off danmaku to isolate the cause. If it still stutters, lower the quality and check hardware decoding and your graphics driver. To report a problem, enable [playback stutter diagnostics](./privacy-and-logging.md).
