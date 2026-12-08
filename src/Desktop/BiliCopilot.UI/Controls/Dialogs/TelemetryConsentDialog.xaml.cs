// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Diagnostics;

namespace BiliCopilot.UI.Controls.Dialogs;

/// <summary>
/// First-run anonymous error telemetry consent dialog built with 100% native WinUI 3 Fluent controls.
/// </summary>
public sealed partial class TelemetryConsentDialog : ContentDialog
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TelemetryConsentDialog"/> class.
    /// </summary>
    public TelemetryConsentDialog()
    {
        InitializeComponent();
        SamplePayloadTextBlock.Text = ErrorTelemetryReporter.GetSamplePayloadJson();
    }

    /// <summary>
    /// Gets a value indicating whether the user opted in to anonymous error reporting.
    /// </summary>
    public bool IsTelemetryEnabled => EnableTelemetryCheckBox.IsChecked == true;
}
