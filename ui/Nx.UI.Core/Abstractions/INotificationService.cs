// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Plays audible cues for incoming message notifications when enabled by user preferences.
/// </summary>
public interface INotificationService
{
    /// <summary>Plays a brief notification sound cue on supported desktop platforms.</summary>
    void PlayNotificationSound();
}
