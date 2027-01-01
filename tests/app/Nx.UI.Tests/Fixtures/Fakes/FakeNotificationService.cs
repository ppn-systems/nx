// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// In-memory <see cref="INotificationService"/> tracking notification sound triggers for tests.
/// </summary>
public sealed class FakeNotificationService : INotificationService
{
    /// <summary>Total number of times <see cref="PlayNotificationSound"/> was invoked.</summary>
    public int SoundPlayedCount { get; private set; }

    /// <inheritdoc />
    public void PlayNotificationSound() => this.SoundPlayedCount++;
}
