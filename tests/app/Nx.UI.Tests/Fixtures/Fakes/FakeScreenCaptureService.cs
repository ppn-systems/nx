// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// In-memory <see cref="IScreenCaptureService"/> for headless UI and ViewModel tests.
/// </summary>
public sealed class FakeScreenCaptureService : IScreenCaptureService
{
    /// <summary>Number of captures including the Nx application window.</summary>
    public int CaptureWithWindowCount { get; private set; }

    /// <summary>Number of clean captures hiding the Nx application window chrome.</summary>
    public int CaptureWithoutWindowCount { get; private set; }

    /// <inheritdoc />
    public Task<ScreenCaptureOutcome> CaptureAsync(bool includeAppWindow, CancellationToken ct = default)
    {
        _ = ct;
        if (includeAppWindow)
        {
            this.CaptureWithWindowCount++;
            return Task.FromResult(new ScreenCaptureOutcome(true, "nx-window-test.png", 49152L));
        }

        this.CaptureWithoutWindowCount++;
        return Task.FromResult(new ScreenCaptureOutcome(true, "nx-clean-test.png", 49152L));
    }
}
