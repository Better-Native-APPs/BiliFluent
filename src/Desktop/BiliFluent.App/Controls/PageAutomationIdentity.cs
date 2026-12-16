// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls;

/// <summary>
/// The readable name and stable page/activation status published by a navigation container.
/// </summary>
/// <param name="Name">Localized page name.</param>
/// <param name="ItemStatus">Page type and current activation state.</param>
internal readonly record struct PageAutomationIdentity(string Name, string ItemStatus)
{
    /// <summary>
    /// Creates an identity from the selected page, without depending on XAML or UI Automation.
    /// </summary>
    /// <param name="pageTypeName">Selected page type, or null for an empty container.</param>
    /// <param name="localizedName">The name exposed by the selected page root.</param>
    /// <param name="isActive">Whether the page is visible, selected and uncovered.</param>
    /// <returns>An empty identity for an empty container; otherwise the current page identity.</returns>
    public static PageAutomationIdentity Create(string? pageTypeName, string? localizedName, bool isActive)
        => string.IsNullOrWhiteSpace(pageTypeName)
            ? new(string.Empty, string.Empty)
            : new(
                string.IsNullOrWhiteSpace(localizedName) ? pageTypeName : localizedName,
                $"{pageTypeName}; {(isActive ? "Active" : "Inactive")}");
}
