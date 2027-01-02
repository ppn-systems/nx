// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>
/// The pages of people speak of people: no text on them says "record" or "link", and the list does not call an employee
/// a member. A permission keeps its name.
/// </summary>
public sealed partial class PeoplePageWordsTests
{
    private static readonly string[] s_pages =
    [
        "Pages/People/Members.razor", "Pages/People/Member.razor", "Pages/People/StaffRecord.razor",
        "Components/People/PeopleList.razor", "Components/People/PersonPage.razor", "Components/People/PersonAddDialog.razor",
        "Components/People/PersonPickDialog.razor", "Components/People/PersonMergeDialog.razor", "Components/People/MemberAccountView.razor",
        "Components/StaffRecords/StaffPersonalTab.razor", "Components/StaffRecords/StaffWorkTab.razor", "Components/StaffRecords/StaffSignInTab.razor",
        "Pages/People/StaffReminders.razor", "Components/People/Dialogs/MemberEraseDialogView.razor", "Components/People/Dialogs/MemberProvisionDialogView.razor",
        "Components/StaffRecords/StaffPapersSection.razor", "Components/StaffRecords/StaffSecretFact.razor", "Components/StaffRecords/StaffSecretInput.razor",
        "Components/StaffRecords/StaffProtectionNote.razor", "Components/StaffRecords/StaffFormButtons.razor", "Components/StaffRecords/StaffContractsTab.razor",
        "Components/StaffRecords/StaffPayTab.razor", "Components/StaffRecords/StaffHistoryTab.razor", "Components/StaffRecords/StaffRowDialog.razor",
        "Components/StaffRecords/StaffDeleteSection.razor", "Components/StaffRecords/StaffRetentionLine.razor",
        "Components/StaffRecords/RecordFiles/StaffFilesTab.razor", "Components/StaffRecords/RecordFiles/StaffFilePick.razor", "Components/StaffRecords/RecordFiles/StaffFileUploads.razor",
        "Components/StaffRecords/RecordFiles/StaffFilePreview.razor", "Components/StaffRecords/RecordFiles/StaffFileDialog.razor", "Components/StaffRecords/RecordFiles/StaffFileText.cs",
    ];

    // The role notice names the permission; the entry of the list's menu names the time its owner words this way.
    private static readonly string[] s_named = ["Staff_RoleNeedsOwner", "Members_Retention"];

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
