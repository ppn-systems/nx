// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Plays audible cues for incoming message notifications when enabled by user preferences.
/// </summary>
public interface INotificationSoundPlayer
{
    /// <summary>Plays a brief notification sound cue on supported desktop platforms.</summary>
    void PlayNotificationSound();
}
