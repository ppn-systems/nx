// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Contacts;
using Xunit;

namespace Nx.Contracts.Tests.Chat;

public sealed class FriendRequestSourceNamesTests
{
    [Fact]
    public void ToName_DefinedValues_AreTheCanonicalLowercaseLabels()
    {
        Assert.Equal("directory", FriendRequestSourceNames.ToName(FriendRequestSource.Directory));
        Assert.Equal("chat", FriendRequestSourceNames.ToName(FriendRequestSource.Chat));
        Assert.Equal("profile", FriendRequestSourceNames.ToName(FriendRequestSource.Profile));
        Assert.Equal(string.Empty, FriendRequestSourceNames.ToName(FriendRequestSource.Unknown));
    }

    [Fact]
    public void ToName_UndefinedValue_IsEmpty()
        => Assert.Equal(string.Empty, FriendRequestSourceNames.ToName((FriendRequestSource)99));

    [Fact]
    public void Parse_CanonicalLabels_RoundTripWithToName()
    {
        foreach (FriendRequestSource source in System.Enum.GetValues<FriendRequestSource>())
        {
            if (source == FriendRequestSource.Unknown)
            {
                continue;
            }

            Assert.Equal(source, FriendRequestSourceNames.Parse(FriendRequestSourceNames.ToName(source)));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("src")]
    [InlineData("CHAT")]
    public void Parse_NullEmptyUnknownAndWrongCase_AreUnknown(string? name)
        => Assert.Equal(FriendRequestSource.Unknown, FriendRequestSourceNames.Parse(name));
}
