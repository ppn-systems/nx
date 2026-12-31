// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Host.Composition;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Composition;

public sealed class PageTokenKeyLogTests
{
    [Fact]
    public void CreatePageTokenProtector_WithoutAKey_SaysOnceThatConnectIsUnavailable()
    {
        CapturingLogger logger = new();

        Assert.Null(OmnichannelComposition.CreatePageTokenProtector(null, logger));

        string[] lines = logger.Dump().Split(Environment.NewLine);
        Assert.Contains("NX_PAGE_TOKEN_KEY is not set", Assert.Single(lines), StringComparison.Ordinal);
    }
}
