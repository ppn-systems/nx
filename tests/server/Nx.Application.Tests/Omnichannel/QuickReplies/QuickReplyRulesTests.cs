// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Tags;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.QuickReplies;

public sealed class QuickReplyRulesTests
{
    [Fact]
    public void TryValidate_ReportsUnknownVariable()
    {
        Assert.False(QuickReplyRules.TryValidate("Hi {{contact.name}} {{foo.bar}}", out string? unknown));
        Assert.Equal("{{foo.bar}}", unknown);
        Assert.True(QuickReplyRules.TryValidate("Hi {{contact.name}}", out unknown));
        Assert.Null(unknown);
    }

    [Theory]
    [InlineData("/Chao", true)]
    [InlineData("a_b-9", true)]
    [InlineData("", false)]
    [InlineData("chào", false)]
    [InlineData("a b", false)]
    public void IsValidShortcut_FollowsRules(string shortcut, bool expected)
        => Assert.Equal(expected, QuickReplyRules.IsValidShortcut(shortcut));

    [Fact]
    public void IsValidShortcut_RejectsTooLong()
    {
        Assert.False(QuickReplyRules.IsValidShortcut(new string('a', 33)));
        Assert.True(QuickReplyRules.IsValidShortcut(new string('a', 32)));
    }

    [Fact]
    public void StrayOpener_DoesNotHideLaterValidVariable()
    {
        Assert.True(QuickReplyRules.TryValidate("{{ oops {{contact.name}}", out string? unknown));
        Assert.Null(unknown);
        Assert.False(QuickReplyRules.TryValidate("{{ a {{foo}}", out unknown));
        Assert.Equal("{{foo}}", unknown);
    }

    [Fact]
    public void TagRules_IsValidName_AcceptsBoundariesAndRejectsOutside()
    {
        Assert.True(TagRules.IsValidName("a"));
        Assert.True(TagRules.IsValidName(new string('a', 40)));
        Assert.False(TagRules.IsValidName(string.Empty));
        Assert.False(TagRules.IsValidName(new string('a', 41)));
    }
}
