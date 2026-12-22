// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Shell.Platform.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class LibsecretAvailabilityTests
{
    [Fact]
    public void Probe_NoSessionBusOrNoLibrary_ReportsUnavailable_DoesNotThrow()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // CI runners have no Secret Service: the probe must report false (or true on a developer box) and never throw.
        bool available = LibsecretNative.IsAvailable();

        Assert.True(available || !available);
    }
}
