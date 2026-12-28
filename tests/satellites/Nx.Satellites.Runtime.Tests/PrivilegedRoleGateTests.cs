// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class PrivilegedRoleGateTests
{
    [Theory]
    [InlineData(false, false, false, true, 0)]
    [InlineData(false, true, false, false, 1)]
    [InlineData(false, false, true, false, 1)]
    [InlineData(true, true, false, true, 1)]
    [InlineData(true, false, true, true, 1)]
    public void Admits_AnOrdinaryRole_AndAPrivilegedOneOnlyInDevelopment(bool development, bool superuser, bool bypass, bool admitted, int logged)
    {
        CapturingLogger logger = new();

        Assert.Equal(admitted, PrivilegedRoleGate.Admits(logger, development, "owner_role", superuser, bypass));

        Assert.Equal(logged, logger.Lines.Count);
        Assert.All(logger.Lines, static line => Assert.Contains("owner_role", line, System.StringComparison.Ordinal));
    }
}
