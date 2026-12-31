// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// Guards the Windows capture-exclusion affinity. Read as text on purpose: the value only reaches a Windows P/Invoke,
/// which no test on the build agents can observe.
/// </summary>
public sealed class ContentProtectionStructureTests
{
    [Fact]
    public void WindowsCaptureExclusion_UsesExcludeFromCaptureAndNeverWdaMonitor()
    {
        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root, "app", "Nx.Shell", "Platform", "ContentProtection", "WindowsCaptureExclusion.cs"));

        Assert.Contains("0x11", source, StringComparison.Ordinal);
        Assert.DoesNotContain("WDA_MONITOR", source, StringComparison.Ordinal);
        Assert.DoesNotContain("0x1;", source, StringComparison.Ordinal);
    }
}
