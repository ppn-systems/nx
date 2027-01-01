// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.Desktop;

/// <summary>
/// Desktop <see cref="INotificationSoundPlayer"/> playing a brief non-blocking audio cue on supported platforms.
/// </summary>
public sealed class DesktopNotificationSoundPlayer : INotificationSoundPlayer
{
    /// <inheritdoc />
    public void PlayNotificationSound()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Task.Run(static () =>
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                Console.Beep(880, 75);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
            {
                // Audio device may be unavailable on headless or muted systems.
            }
        });
    }
}
