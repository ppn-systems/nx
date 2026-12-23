// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.UI.Core.Text;
using Xunit;

namespace Nx.UI.Tests.Text;

/// <summary>The replacement of quick-reply placeholders, and that client and server mean the same four.</summary>
public sealed class QuickReplyPlaceholderTests
{
    private static readonly QuickReplyValues s_all = new("Trần Thị Mai", "Nguyễn Văn Đạt", "PPN Systems");

    [Theory]
    [InlineData("Chào {{contact.name}}!", "Chào Trần Thị Mai!")]
    [InlineData("Chào {{contact.first_name}}!", "Chào Mai!")]
    [InlineData("Em là {{agent.name}}.", "Em là Nguyễn Văn Đạt.")]
    [InlineData("{{account.name}} xin chào", "PPN Systems xin chào")]
    [InlineData("{{contact.name}}, {{contact.name}}", "Trần Thị Mai, Trần Thị Mai")]
    [InlineData("{{{agent.name}}} {{order.id}} {{ agent.name }} {{", "{Nguyễn Văn Đạt} {{order.id}} {{ agent.name }} {{")]
    public void Fill_ReplacesEachPlaceholder(string template, string expected)
    {
        QuickReplyFill fill = QuickReplyPlaceholders.Fill(template, s_all);

        Assert.Equal(expected, fill.Text);
        Assert.Empty(fill.Missing);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0912 345 678")]
    [InlineData("+84 (912) 345-678")]
    [InlineData("0912***678")]
    [InlineData("•••• 678")]
    [InlineData("0909 882 xxx")]
    public void Fill_WithoutAName_LeavesThePlaceholderAndNamesItOnce(string? name)
    {
        QuickReplyFill fill = QuickReplyPlaceholders.Fill(
            "{{contact.name}} {{contact.first_name}} {{contact.name}}",
            new QuickReplyValues(name, null, null));

        Assert.Equal("{{contact.name}} {{contact.first_name}} {{contact.name}}", fill.Text);
        Assert.Equal(["{{contact.name}}", "{{contact.first_name}}"], fill.Missing);
    }

    [Fact]
    public void Fill_NameEndingInAPhoneNumber_KeepsOnlyTheFirstNameToFill()
    {
        QuickReplyFill fill = QuickReplyPlaceholders.Fill("{{contact.name}} {{contact.first_name}}", new QuickReplyValues("Mai 0912345678", null, null));

        Assert.Equal("Mai 0912345678 {{contact.first_name}}", fill.Text);
    }

    [Fact]
    public void Fill_NeverLooksForPlaceholdersInAnInsertedName()
    {
        QuickReplyFill fill = QuickReplyPlaceholders.Fill("Chào {{contact.name}}", s_all with { ContactName = "{{agent.name}}" });

        Assert.Equal("Chào {{agent.name}}", fill.Text);
    }

    [Fact]
    public void Placeholders_AreThoseTheServerAccepts()
    {
        string[] server =
        [
            .. typeof(QuickReplyRules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(static f => (string)f.GetRawConstantValue()!)
                .Where(static v => v.StartsWith("{{", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(server, QuickReplyPlaceholders.All.Order(StringComparer.Ordinal));
        Assert.All(QuickReplyPlaceholders.All, static token => Assert.True(QuickReplyRules.TryValidate(token, out _)));
    }
}
