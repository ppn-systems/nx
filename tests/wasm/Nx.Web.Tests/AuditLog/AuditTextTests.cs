// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Identity.Compliance;
using Nx.Web.ViewModels.Screens.AuditLog;
using Xunit;

namespace Nx.Web.Tests.AuditLog;

public sealed class AuditTextTests
{
    public static TheoryData<AuditAction, string> KnownActionsAndLanguages()
    {
        TheoryData<AuditAction, string> data = [];
        foreach (AuditAction action in AuditText.KnownActions)
        {
            data.Add(action, "Resources/Strings.resx");
            data.Add(action, "Resources/Strings.en.resx");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(KnownActionsAndLanguages))]
    public void KnownAction_HasItsOwnNameAndSentence(AuditAction action, string file)
    {
        Dictionary<string, string> texts = Texts(file);

        Assert.Equal($"Audit_Name_{(byte)action}", AuditText.NameKey(action));
        Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
        Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(AuditText.NameKey(action))), AuditText.NameKey(action));
        Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(AuditText.SentenceKey(action))), AuditText.SentenceKey(action));
    }

    // Every action the server can write has a text; None is only the "any" value of the filter.
    [Fact]
    public void EveryAuditAction_IsKnown()
        => Assert.All(Enum.GetValues<AuditAction>().Except([AuditAction.None]), static action => Assert.Contains(action, AuditText.KnownActions));

    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public void SentencesWithoutAName_Exist_AndHaveNoPlaceForOne(string file)
    {
        Dictionary<string, string> texts = Texts(file);
        string[] keys = [.. AuditText.KnownActions.Select(AuditText.UnnamedSentenceKey).OfType<string>()];

        Assert.Equal(15, keys.Length);
        Assert.All(keys, key =>
        {
            Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(key)), key);
            Assert.DoesNotContain("{0}", texts[key], StringComparison.Ordinal);
        });
        // Switching receipts on or off names no target at all.
        Assert.All(["Audit_Sentence_42", "Audit_Sentence_43"], key => Assert.DoesNotContain("{0}", texts[key], StringComparison.Ordinal));
    }

    // The row of the hour's limit of deletions names no file and has its own sentence.
    [Theory]
    [InlineData("{\"objectId\":\"0198c000-0000-7000-8000-000000000001\",\"sizeBytes\":10}", "Audit_Sentence_107")]
    [InlineData("{\"fileLimit\":2000}", "Audit_Sentence_107_Limit")]
    public void DeletedFileRow_TellsTheLimitFromADeletion(string detail, string expected)
    {
        AuditEntrySnapshot entry = new(Guid.CreateVersion7(), 0, AuditAction.FileDeleted, Guid.CreateVersion7(), "An", AuditTargetKind.Message, Guid.CreateVersion7(), Guid.CreateVersion7(), "Binh", detail);

        Assert.Equal(expected, new AuditRow(entry).SentenceKey);
        Assert.All(["Resources/Strings.resx", "Resources/Strings.en.resx"], file => Assert.False(string.IsNullOrWhiteSpace(Texts(file).GetValueOrDefault(expected))));
    }

    [Theory]
    [InlineData(AuditAction.TagChanged, "VIP", "Audit_Sentence_51")]
    [InlineData(AuditAction.TagChanged, "", "Audit_SentenceUnnamed_51")]
    [InlineData(AuditAction.QuickReplyDeleted, "", "Audit_SentenceUnnamed_56")]
    [InlineData(AuditAction.OrganizationUnitDeleted, "", "Audit_SentenceUnnamed_33")]
    [InlineData(AuditAction.MemberDisabled, "", "Audit_Sentence_13")]
    public void Row_PicksTheSentenceByWhetherTheTargetHasAName(AuditAction action, string name, string expected)
    {
        AuditEntrySnapshot entry = new(Guid.CreateVersion7(), 0, action, Guid.CreateVersion7(), "An", AuditTargetKind.Tag, Guid.CreateVersion7(), Guid.Empty, name, string.Empty);

        Assert.Equal(expected, new AuditRow(entry).SentenceKey);
    }

    [Fact]
    public void NewActions_CarryAMark_AndTheAvailabilityStateHasWords()
    {
        Assert.All(
            Enum.GetValues<AuditAction>().Where(static a => a >= AuditAction.TagCreated || a == AuditAction.ChatMessageRemovedByModerator),
            static action => Assert.NotEqual(AuditCategory.None, AuditText.CategoryOf(action)));

        AuditDetailItem state = Assert.Single(AuditDetailReader.Parse("{\"state\":3}"));
        Assert.True(state.IsKnown);
        Assert.Equal("Availability_State_Locked", AuditText.ValueKey(AuditAction.AgentAvailabilityChanged, state.Key, state.Values[0]));
    }

    [Fact]
    public void AnAcceptedWarning_StandsWithTheChannelAccounts_AndShowsItsVersionAndPlatform()
    {
        AuditDetailItem[] items = AuditDetailReader.Parse(
            "{\"channelKind\":1,\"warningVersion\":4,\"channelAccountId\":\"0b8f3f0e-1111-2222-3333-444455556666\"}");

        Assert.Equal(["channelKind", "warningVersion"], items.Select(static item => item.Key));
        Assert.All(items, static item => Assert.True(item.IsKnown));
        Assert.Equal("Channels_Kind_Zalo", AuditText.ValueKey(AuditAction.ChannelAccountWarningAccepted, items[0].Key, items[0].Values[0]));
        Assert.Null(AuditText.ValueKey(AuditAction.ChannelAccountWarningAccepted, items[1].Key, items[1].Values[0]));
        Assert.Equal(AuditText.CategoryOf(AuditAction.ChannelAccountConnected), AuditText.CategoryOf(AuditAction.ChannelAccountWarningAccepted));
        Assert.Contains(AuditAction.ChannelAccountWarningAccepted, AuditQuery.ActionsOf(AuditQuestion.Channels));
        Assert.All(["Resources/Strings.resx", "Resources/Strings.en.resx"], file =>
            Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(Texts(file).GetValueOrDefault("Audit_Detail_" + item.Key)))));
    }

    [Fact]
    public void TheFiltersOfASavedCustomerList_AreWrittenInWords()
    {
        AuditDetailItem filters = Assert.Single(AuditDetailReader.Parse(
            "{\"filters\":[\"text\",\"stage\",\"tags\",\"assignee\",\"unassigned\",\"phone\",\"channelAccounts\",\"bought\",\"added\"]}"));

        Assert.True(filters.IsKnown);
        Dictionary<string, string> texts = Texts("Resources/Strings.resx");
        Assert.All(filters.Values, value => Assert.Contains(AuditText.ValueKey(AuditAction.CustomerListExported, filters.Key, value)!, texts.Keys));
    }

    // A key the server may write is shown with a label, or it is hidden on purpose: a new constant needs one of the two.
    [Fact]
    public void EveryDetailKey_HasALabel_OrIsHiddenOnPurpose()
    {
        string[] keys =
        [
            .. typeof(AuditDetailKeys).GetFields(BindingFlags.Public | BindingFlags.Static).Where(static f => f.IsLiteral)
                .Select(static f => (string)f.GetRawConstantValue()!),
        ];
        Assert.NotEmpty(keys);
        Dictionary<string, string>[] languages = [Texts("Resources/Strings.resx"), Texts("Resources/Strings.en.resx")];
        List<string> hidden = [];
        foreach (string key in keys)
        {
            AuditDetailItem[] items = AuditDetailReader.Parse($"{{\"{key}\":1}}");
            if (items.Length == 0)
            {
                hidden.Add(key);
                continue;
            }

            Assert.True(Assert.Single(items).IsKnown, key);
            Assert.All(languages, texts => Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault("Audit_Detail_" + key)), key));
        }

        Assert.Equal([AuditDetailKeys.ChannelAccountId], hidden);
    }

    // An action without a mark is shown as "other": one is added to this list only on purpose.
    [Fact]
    public void OnlyTheseActions_HaveNoMark()
        => Assert.Equal(
            [AuditAction.ChatReceiptsEnabled, AuditAction.ChatReceiptsDisabled],
            AuditText.KnownActions.Where(static a => AuditText.CategoryOf(a) == AuditCategory.None));

    // Every word a server stores in a detail, and a code with a text, is shown in the reader's language.
    [Theory]
    [InlineData(AuditAction.ChannelAccountProxyChanged, "{\"removed\":false}", "Audit_Detail_proxyRemoved", "Audit_Value_No")]
    [InlineData(AuditAction.ChannelAccountProxyChanged, "{\"removed\":true}", "Audit_Detail_proxyRemoved", "Audit_Value_Yes")]
    [InlineData(AuditAction.OrganizationUnitMembersChanged, "{\"removed\":2}", "Audit_Detail_removed", null)]
    [InlineData(AuditAction.StaffRecordChanged, "{\"row\":\"contract\"}", "Audit_Detail_row", "Audit_Row_contract")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"row\":\"pay\"}", "Audit_Detail_row", "Audit_Row_pay")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"row\":\"event\"}", "Audit_Detail_row", "Audit_Row_event")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"row\":\"year\"}", "Audit_Detail_row", "Audit_Row_year")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"change\":\"added\"}", "Audit_Detail_change", "Audit_Change_added")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"change\":\"corrected\"}", "Audit_Detail_change", "Audit_Change_corrected")]
    [InlineData(AuditAction.StaffRecordChanged, "{\"change\":\"deleted\"}", "Audit_Detail_change", "Audit_Change_deleted")]
    [InlineData(AuditAction.StaffValueRevealed, "{\"value\":\"idNumber\"}", "Audit_Detail_value", "Staff_IdNumber")]
    [InlineData(AuditAction.StaffValueRevealed, "{\"value\":\"taxCode\"}", "Audit_Detail_value", "Staff_TaxCode")]
    [InlineData(AuditAction.StaffValueRevealed, "{\"value\":\"accountNumber\"}", "Audit_Detail_value", "Staff_AccountNumber")]
    [InlineData(AuditAction.StaffValueRevealed, "{\"value\":\"salary\"}", "Audit_Detail_value", "Staff_Salary")]
    [InlineData(AuditAction.MemberProvisioned, "{\"via\":\"operatorAddOwner\"}", "Audit_Detail_via", "Audit_Via_operatorAddOwner")]
    [InlineData(AuditAction.ChatMessageRemovedByModerator, "{\"reason\":\"moderator_remove\"}", "Audit_Detail_reason", "Audit_Reason_moderator_remove")]
    [InlineData(AuditAction.FriendAttemptRefused, "{\"refusal\":11}", "Audit_Detail_refusal", "Audit_Refusal_11")]
    [InlineData(AuditAction.FriendAttemptRefused, "{\"refusal\":12}", "Audit_Detail_refusal", "Audit_Refusal_12")]
    [InlineData(AuditAction.FriendAttemptRefused, "{\"refusal\":13}", "Audit_Detail_refusal", "Audit_Refusal_13")]
    [InlineData(AuditAction.StaffRetentionChanged, "{\"before\":0,\"after\":12}", "Audit_Detail_termMonths", null)]
    public void Detail_SaysItsLabelAndValueInWords(AuditAction action, string detail, string label, string? value)
    {
        AuditDetailItem item = Assert.Single(AuditDetailReader.Parse(detail));

        Assert.True(item.IsKnown);
        Assert.Equal(label, AuditText.LabelKey(action, item.Key));
        Assert.Equal(value, AuditText.ValueKey(action, item.Key, item.Values[0]));
        Assert.All(["Resources/Strings.resx", "Resources/Strings.en.resx"], file =>
            Assert.All(new[] { label, value }.OfType<string>(), key => Assert.False(string.IsNullOrWhiteSpace(Texts(file).GetValueOrDefault(key)), key)));
    }

    [Theory]
    [InlineData("{\"hiddenUntil\":20270105}", "05/01/2027")]
    [InlineData("{\"leavingDate\":20261231}", "31/12/2026")]
    [InlineData("{\"leavingDate\":0}", "0")]
    public void Detail_ADayStoredAsANumber_ReadsAsADate(string detail, string expected)
        => Assert.Equal([expected], Assert.Single(AuditDetailReader.Parse(detail)).Values);

    private static Dictionary<string, string> Texts(string file)
        => XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);
}
