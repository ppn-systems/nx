// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Omnichannel.Friends;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Friends;

public sealed class ChannelFriendAnswerSettingsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("1", true)]
    [InlineData("TRUE", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    public void Parse_IsOnUnlessSwitchedOff(string? value, bool enabled)
        => Assert.Equal(enabled, ChannelFriendAnswerSettings.Parse(value).Enabled);

    [Fact]
    public void Parse_AnythingElse_StopsStartup_NamingTheVariable()
        => Assert.Contains(
            ChannelFriendAnswerSettings.EnabledVariable,
            Assert.Throws<InvalidOperationException>(() => ChannelFriendAnswerSettings.Parse("off")).Message,
            StringComparison.Ordinal);
}
