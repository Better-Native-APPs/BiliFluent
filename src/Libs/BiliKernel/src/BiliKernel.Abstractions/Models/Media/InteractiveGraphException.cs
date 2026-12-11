// Copyright (c) BiliFluent. All rights reserved.
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;

namespace Richasy.BiliKernel.Models.Media;

/// <summary>A rejected interactive graph request, with the original API status code.</summary>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "An interactive graph API rejection requires its original status code.")]
public sealed class InteractiveGraphException(int code) : KernelException($"The interactive graph request failed (code {code}).")
{
    /// <summary>The graph was replaced and must be resolved again from the root.</summary>
    public bool IsStaleGraphVersion => Code == 99003;

    /// <summary>The server's API status code.</summary>
    public int Code { get; } = code;
}
