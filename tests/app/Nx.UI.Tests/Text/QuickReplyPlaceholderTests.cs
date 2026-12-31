// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Text.MessageText;
using Xunit;

namespace Nx.UI.Tests.Text;

/// <summary>The replacement of quick-reply placeholders.</summary>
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
        string fill = QuickReplyPlaceholders.Fill(template, s_all);

        Assert.Equal(expected, fill);
        Assert.Empty(QuickReplyPlaceholders.Find(fill));
    }

    [Theory]
    [InlineData("Chị Lan Anh (Công ty Minh Tâm)", "Anh")]
    [InlineData("Lan Anh [VIP]", "Anh")]
    [InlineData("Lan Anh (Công ty (chi nhánh 2)) [VIP]", "Anh")]
    [InlineData("Lan (Lanie) Anh", "Anh")]
    public void Fill_FirstName_SkipsATrailingPartInBrackets(string name, string expected)
    {
        string fill = QuickReplyPlaceholders.Fill("{{contact.first_name}}", s_all with { ContactName = name });

        Assert.Equal(expected, fill);
    }

    [Fact]
    public void Fill_NameThatIsOnlyInBrackets_LeavesTheFirstNameToFill()
    {
        string fill = QuickReplyPlaceholders.Fill("{{contact.first_name}}", s_all with { ContactName = "(Công ty Minh Tâm)" });

        Assert.Equal(["{{contact.first_name}}"], QuickReplyPlaceholders.Find(fill));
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
    public void Fill_WithoutAName_LeavesThePlaceholders(string? name)
    {
        string fill = QuickReplyPlaceholders.Fill(
            "{{contact.name}} {{contact.first_name}} {{contact.name}}",
            new QuickReplyValues(name, null, null));

        Assert.Equal("{{contact.name}} {{contact.first_name}} {{contact.name}}", fill);
        Assert.Equal(["{{contact.name}}", "{{contact.first_name}}"], QuickReplyPlaceholders.Find(fill));
    }

    [Fact]
    public void Fill_NameEndingInAPhoneNumber_KeepsOnlyTheFirstNameToFill()
    {
        string fill = QuickReplyPlaceholders.Fill("{{contact.name}} {{contact.first_name}}", new QuickReplyValues("Mai 0912345678", null, null));

        Assert.Equal("Mai 0912345678 {{contact.first_name}}", fill);
    }

    [Fact]
    public void Fill_NeverLooksForPlaceholdersInAnInsertedName()
    {
        string fill = QuickReplyPlaceholders.Fill("Chào {{contact.name}}", s_all with { ContactName = "{{agent.name}}" });

        Assert.Equal("Chào {{agent.name}}", fill);
    }
}
