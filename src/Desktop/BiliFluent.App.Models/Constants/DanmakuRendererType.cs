// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Models.Constants;

public enum DanmakuRendererType
{
    /// <summary>
    /// The removed DirectX renderer. Only kept so stored settings still parse; it is treated as <see cref="Win2D"/>.
    /// </summary>
    DirectX = 0,

    Win2D = 1,

    /// <summary>
    /// Render inside mpv with a secondary ASS subtitle track.
    /// </summary>
    Mpv = 2,

    Auto = 3,

    Composition = 4,
}
