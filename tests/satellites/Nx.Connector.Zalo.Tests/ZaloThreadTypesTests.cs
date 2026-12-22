// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Connector.Zalo.Internal;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloThreadTypesTests
{
    [Fact]
    public void ForConversation_False_IsUser()
        => Assert.Equal(ZaloThreadType.User, ZaloThreadTypes.ForConversation(false));

    [Fact]
    public void ForConversation_True_IsGroup()
        => Assert.Equal(ZaloThreadType.Group, ZaloThreadTypes.ForConversation(true));

    [Fact]
    public void IsGroup_True_ForGroup_False_ForUser()
    {
        Assert.True(ZaloThreadTypes.IsGroup(ZaloThreadType.Group));
        Assert.False(ZaloThreadTypes.IsGroup(ZaloThreadType.User));
    }

    [Fact]
    public void Direct_IsUser()
        => Assert.Equal(ZaloThreadType.User, ZaloThreadTypes.Direct);
}
