// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// The pages of people speak of people: no text on them says "record" or "link", and the list does not call an employee
/// a member. A permission keeps its name.
/// </summary>
public sealed partial class PeoplePageWordsTests
{
    private static readonly string[] s_pages =
    [
        "Pages/Members.razor", "Pages/Member.razor", "Pages/StaffRecord.razor",
        "Components/PeopleList.razor", "Components/PersonPage.razor", "Components/PersonAddDialog.razor",
        "Components/PersonPickDialog.razor", "Components/PersonMergeDialog.razor", "Components/MemberAccountView.razor",
        "Components/StaffPersonalTab.razor", "Components/StaffWorkTab.razor", "Components/StaffSignInTab.razor",
        "Pages/StaffReminders.razor", "Components/EraseMemberDialog.razor", "Components/ProvisionMemberDialog.razor",
        "Components/StaffPapersSection.razor", "Components/StaffSecretFact.razor", "Components/StaffSecretInput.razor",
        "Components/StaffProtectionNote.razor", "Components/StaffFormButtons.razor", "Components/StaffContractsTab.razor",
        "Components/StaffPayTab.razor", "Components/StaffHistoryTab.razor", "Components/StaffRowDialog.razor",
        "Components/StaffDeleteSection.razor", "Components/StaffRetentionLine.razor",
        "Components/StaffFilesTab.razor", "Components/StaffFilePick.razor", "Components/StaffFileUploads.razor",
        "Components/StaffFilePreview.razor", "Components/StaffFileDialog.razor", "Components/StaffFileText.cs",
    ];

    // The role notice names the permission.
    private static readonly string[] s_named = ["Staff_RoleNeedsOwner"];

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.en.resx")]
    public void NoTextOfThesePages_SpeaksOfARecordOrALink(string file)
    {
        Dictionary<string, string> texts = XDocument.Parse(PortalAssets.ReadSource("Resources/" + file).TrimStart('\uFEFF')).Root!.Elements("data")
            .ToDictionary(static d => (string)d.Attribute("name")!, static d => (string)d.Element("value")!, StringComparer.Ordinal);
        string[] shown =
        [
            .. s_pages
                .SelectMany(page => KeyPattern().Matches(PortalAssets.ReadSource(page)).Select(static m => m.Groups[1].Value))
                .Concat(texts.Keys.Where(static k => AuditPattern().IsMatch(k)))
                .Where(k => texts.ContainsKey(k) && !s_named.Contains(k))
                .Distinct(StringComparer.Ordinal),
        ];

        Assert.True(shown.Length > 50);
        Assert.Empty(shown.Where(k => ForbiddenPattern().IsMatch(texts[k])).Select(k => k + ": " + texts[k]));
    }

    [GeneratedRegex("\"([A-Z][A-Za-z0-9]*(?:_[A-Za-z0-9]+)+)\"")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^Audit_(Name|Sentence|SentenceUnnamed)_(8[2-6]|9[0-5])$")]
    private static partial Regex AuditPattern();

    [GeneratedRegex("hồ sơ|gắn|liên kết|thành viên|\\brecords?\\b|\\blink(ed|s)?\\b|\\bmembers?\\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenPattern();
}
