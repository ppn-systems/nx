// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ClientPlatformTests
{
    [Fact]
    public void Web_IsAppendedAsFive_AndKeepsExistingValues()
    {
        Assert.Equal((byte)0, (byte)ClientPlatform.Unknown);
        Assert.Equal((byte)1, (byte)ClientPlatform.Windows);
        Assert.Equal((byte)2, (byte)ClientPlatform.MacOs);
        Assert.Equal((byte)3, (byte)ClientPlatform.Android);
        Assert.Equal((byte)4, (byte)ClientPlatform.Ios);
        Assert.Equal((byte)5, (byte)ClientPlatform.Web);
    }
}
