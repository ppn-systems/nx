// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Application.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

public sealed class QuickReplyTemplateRendererTests
{
    [Fact]
    public void Render_ReplacesEveryVariable()
    {
        string text = QuickReplyTemplateRenderer.Render(
            "{{contact.name}}|{{contact.first_name}}|{{agent.name}}|{{account.name}}",
            "Nguyễn Văn An",
            "Lan",
            "Shop A");

        Assert.Equal("Nguyễn Văn An|An|Lan|Shop A", text);
    }

    [Fact]
    public void FirstName_UsesLastWord()
    {
        Assert.Equal("An", QuickReplyTemplateRenderer.FirstName("Nguyễn Văn An"));
        Assert.Equal("An", QuickReplyTemplateRenderer.FirstName("  An "));
        Assert.Equal(string.Empty, QuickReplyTemplateRenderer.FirstName(" "));
    }

    [Fact]
    public void TryValidate_ReportsUnknownVariable()
    {
        Assert.False(QuickReplyTemplateRenderer.TryValidate("Hi {{contact.name}} {{foo.bar}}", out string? unknown));
        Assert.Equal("{{foo.bar}}", unknown);
        Assert.True(QuickReplyTemplateRenderer.TryValidate("Hi {{contact.name}}", out unknown));
        Assert.Null(unknown);
    }

    [Fact]
    public void Render_LeavesUnbalancedAndUnknownBracesVerbatim()
    {
        Assert.Equal("a {{contact.name b", QuickReplyTemplateRenderer.Render("a {{contact.name b", "X", "Y", "Z"));
        Assert.Equal("a }} {{ b", QuickReplyTemplateRenderer.Render("a }} {{ b", "X", "Y", "Z"));
        Assert.Equal("{{nope}} X", QuickReplyTemplateRenderer.Render("{{nope}} {{contact.name}}", "X", "Y", "Z"));
        Assert.True(QuickReplyTemplateRenderer.TryValidate("{{ unbalanced", out _));
    }

    [Theory]
    [InlineData("/Chao", true)]
    [InlineData("a_b-9", true)]
    [InlineData("", false)]
    [InlineData("chào", false)]
    [InlineData("a b", false)]
    public void IsValidShortcut_FollowsRules(string shortcut, bool expected)
        => Assert.Equal(expected, QuickReplyTemplateRenderer.IsValidShortcut(shortcut));

    [Fact]
    public void IsValidShortcut_RejectsTooLong()
    {
        Assert.False(QuickReplyTemplateRenderer.IsValidShortcut(new string('a', 33)));
        Assert.True(QuickReplyTemplateRenderer.IsValidShortcut(new string('a', 32)));
    }

    [Fact]
    public void StrayOpener_DoesNotHideLaterValidVariable()
    {
        Assert.Equal("{{ oops X", QuickReplyTemplateRenderer.Render("{{ oops {{contact.name}}", "X", "Y", "Z"));
        Assert.True(QuickReplyTemplateRenderer.TryValidate("{{ oops {{contact.name}}", out string? unknown));
        Assert.Null(unknown);
        Assert.False(QuickReplyTemplateRenderer.TryValidate("{{ a {{foo}}", out unknown));
        Assert.Equal("{{foo}}", unknown);
    }
}
