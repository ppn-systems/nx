// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Preferences;

/// <summary>
/// In-memory <see cref="INotificationService"/> tracking notification sound triggers for tests.
/// </summary>
public sealed class InMemoryNotificationService : INotificationService
{
    /// <summary>Total number of times <see cref="PlayNotificationSound"/> was invoked.</summary>
    public int SoundPlayedCount { get; private set; }

    /// <inheritdoc />
    public void PlayNotificationSound() => this.SoundPlayedCount++;
}
