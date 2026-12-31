// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Connector.Zalo.Media;
using Nx.Satellites.Http;
using Xunit;

namespace Nx.Connector.Zalo.Tests.Media;

public sealed class ZaloMediaGuardTests
{
    [Fact]
    public void ZaloSuffixes_StayInZaloOptions()
    {
        Assert.True(GuardedMediaDownloader.IsAllowedHost("s120-ava-talk.zadn.vn", ZaloMediaOptions.DefaultHostSuffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("xzadn.vn", ZaloMediaOptions.DefaultHostSuffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("zadn.vn.example", ZaloMediaOptions.DefaultHostSuffixes));
    }
}
