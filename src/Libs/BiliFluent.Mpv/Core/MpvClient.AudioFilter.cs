// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.MpvKernel.Core;

public sealed partial class MpvClient
{
    private readonly object _audioFilterSync = new();

    /// <summary>Replaces only the named audio filter, preserving user filters.</summary>
    public Task<MpvResult> SetLabeledAudioFilterAsync(string label, string? filterSpec)
    {
        ValidateAudioFilterLabel(label);
        return ApplyLabeledAudioFilterAsync(label, filterSpec);
    }

    /// <summary>Removes only the named audio filter; a missing label is a no-op.</summary>
    public Task<MpvResult> RemoveLabeledAudioFilterAsync(string label)
        => SetLabeledAudioFilterAsync(label, null);

    private static void ValidateAudioFilterLabel(string label)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        if (label.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
            throw new ArgumentException("Audio filter labels allow only ASCII letters, digits, underscores and hyphens.", nameof(label));
    }

    private Task<MpvResult> ApplyLabeledAudioFilterAsync(string label, string? filterSpec)
        => Task.Run(() =>
        {
            lock (_audioFilterSync)
            {
                using var work = _callbackWork.TryEnter();
                if (!work.IsActive || IsDisposed)
                    return WrapAsResult(MpvError.Uninitialized, "Mpv | audio filter client unavailable");
                // Use argv, not command-string parsing: the filter is one argument.
                _handle.Command(["af", "remove", "@" + label]);
                var error = string.IsNullOrWhiteSpace(filterSpec) ? MpvError.Success
                    : _handle.Command(["af", "add", "@" + label + ":" + filterSpec]);
                return WrapAsResult(error, "Mpv | set labeled audio filter failed");
            }
        });
}
