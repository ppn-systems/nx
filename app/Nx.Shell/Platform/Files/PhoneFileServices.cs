// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Shell.Platform.Files.Abstractions;
using Nx.Shell.Services.Storage;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.Files;

/// <summary>Chooses the file services of the shell: those of the desktop, or over them those of a phone.</summary>
internal static class PhoneFileServices
{
    /// <summary>
    /// Returns <paramref name="files"/> and <paramref name="copies"/> as they are without a handoff. With one, returns the
    /// phone's services and sweeps the copies an earlier run left.
    /// </summary>
    public static (IFilePickerService Files, VideoPlaybackService Copies) Choose(
        IFilePickerService files,
        VideoPlaybackService copies,
        IPhoneFileHandoff? handoff)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(copies);
        if (handoff is null)
        {
            return (files, copies);
        }

        VideoPlaybackService phoneCopies = VideoPlaybackService.CreateForPhone(handoff);
        phoneCopies.SweepAllScopes();
        return (new PhoneFilePickerService(files, handoff), phoneCopies);
    }
}
