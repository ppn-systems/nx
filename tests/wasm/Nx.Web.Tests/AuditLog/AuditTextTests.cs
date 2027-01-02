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

    [Fact]
    public void TheTable_AnswersAsTheListsAndRangesItReplaces()
    {
        AuditAction[] order =
        [
            AuditAction.StaffRecordCreated, AuditAction.StaffRecordChanged, AuditAction.StaffValueRevealed, AuditAction.StaffRecordDeleted,
            AuditAction.StaffRetentionChanged, AuditAction.StaffFileAdded, AuditAction.StaffFileOpened, AuditAction.StaffFileDownloaded,
            AuditAction.StaffFileChanged, AuditAction.StaffFileDeleted, AuditAction.StaffReminderChanged, AuditAction.SessionRevoked,
            AuditAction.TokenReuseDetected, AuditAction.PasswordSignInSucceeded, AuditAction.PasswordChanged, AuditAction.MemberProvisioned,
            AuditAction.CustomRoleUpserted, AuditAction.CustomRoleDeleted, AuditAction.MemberRolesUpdated,
            AuditAction.OrganizationBootstrapped, AuditAction.MemberDisabled, AuditAction.MemberEnabled, AuditAction.MemberUpdatedByAdmin,
            AuditAction.PasswordResetByAdmin, AuditAction.ChannelAccountManagerSet, AuditAction.ChannelAccountManagerCleared,
            AuditAction.ChannelAccountConnected, AuditAction.ChannelAccountDisconnected, AuditAction.ChannelAccountRelogin,
            AuditAction.ChannelAccountTokenUpdated, AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut,
            AuditAction.ChatOverseeRoomsListed, AuditAction.ChatOverseeRoomRead, AuditAction.ContactsMerged,
            AuditAction.ChatMessageRemovedByModerator, AuditAction.OrganizationUnitCreated, AuditAction.OrganizationUnitUpdated,
            AuditAction.OrganizationUnitDeleted, AuditAction.OrganizationUnitMembersChanged, AuditAction.DataSubjectExportRequested,
            AuditAction.DataSubjectExportGenerated, AuditAction.DataSubjectExportDownloaded, AuditAction.MemberErased,
            AuditAction.ContactErased, AuditAction.DataSubjectRequestBlocked, AuditAction.DataSubjectErasureRequested,
            AuditAction.ChatReceiptsEnabled, AuditAction.ChatReceiptsDisabled, AuditAction.GroupSenderErased, AuditAction.FriendLookupStarted,
            AuditAction.FriendRequestStarted, AuditAction.FriendRequestWithdrawn, AuditAction.FriendAttemptRefused,
            AuditAction.SessionTokenReissued, AuditAction.TagCreated, AuditAction.TagChanged, AuditAction.TagArchived, AuditAction.TagRestored,
            AuditAction.QuickReplyCreated, AuditAction.QuickReplyChanged, AuditAction.QuickReplyDeleted, AuditAction.AgentAvailabilityChanged,
            AuditAction.EgressProxyCreated, AuditAction.EgressProxyChanged, AuditAction.EgressProxyDeleted,
            AuditAction.ChannelAccountProxyChanged, AuditAction.StorageLimitChanged, AuditAction.OrganizationRenamed,
            AuditAction.OrganizationLogoChanged, AuditAction.SignInRulesChanged, AuditAction.RoomRoleChangedByAdministrator,
            AuditAction.RoomMemberAddedByAdministrator, AuditAction.RoomMemberRemovedByAdministrator, AuditAction.RoomClosedStateChanged,
            AuditAction.PrivateRoomMembersViewed, AuditAction.AnnouncementCreated, AuditAction.AnnouncementChanged,
            AuditAction.AnnouncementEnded, AuditAction.RoomHistoryClearedForEveryone, AuditAction.RoomDeleted, AuditAction.FileListViewed,
            AuditAction.FileLinksGiven, AuditAction.FileOpened, AuditAction.FileDownloaded, AuditAction.FileFiguresViewed,
            AuditAction.FileDeleted, AuditAction.DealStagesChanged, AuditAction.CustomerListExported, AuditAction.CustomersImported,
            AuditAction.DealPipelinesChanged, AuditAction.ChannelPollVoted, AuditAction.ChannelPollEnded, AuditAction.ChannelPollCreated,
            AuditAction.ChannelPollActionRefused, AuditAction.FriendInviteAccepted, AuditAction.FriendInviteDeclined,
            AuditAction.FriendInviteDismissed, AuditAction.ChannelAccountWarningAccepted,
        ];
        AuditAction[] security =
        [
        AuditAction.SessionRevoked, AuditAction.TokenReuseDetected, AuditAction.PasswordChanged, AuditAction.PasswordResetByAdmin,
        AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut, AuditAction.SessionTokenReissued, AuditAction.SignInRulesChanged,
        ];
        AuditAction[] access =
        [
        AuditAction.MemberProvisioned, AuditAction.CustomRoleUpserted, AuditAction.CustomRoleDeleted, AuditAction.MemberRolesUpdated,
        AuditAction.OrganizationBootstrapped, AuditAction.MemberDisabled, AuditAction.MemberEnabled, AuditAction.ChannelAccountManagerSet,
        AuditAction.ChannelAccountManagerCleared, AuditAction.ChannelAccountConnected, AuditAction.ChannelAccountDisconnected,
        AuditAction.ChannelAccountRelogin, AuditAction.ChannelAccountTokenUpdated, AuditAction.OrganizationUnitMembersChanged,
        AuditAction.AgentAvailabilityChanged, AuditAction.EgressProxyCreated, AuditAction.EgressProxyChanged,
        AuditAction.EgressProxyDeleted, AuditAction.ChannelAccountProxyChanged, AuditAction.OrganizationRenamed,
        AuditAction.OrganizationLogoChanged, AuditAction.RoomRoleChangedByAdministrator, AuditAction.RoomMemberAddedByAdministrator,
        AuditAction.RoomMemberRemovedByAdministrator, AuditAction.RoomClosedStateChanged, AuditAction.RoomDeleted,
        AuditAction.ChannelAccountWarningAccepted,
        ];
        AuditAction[] data =
        [
        AuditAction.MemberUpdatedByAdmin, AuditAction.ChatOverseeRoomsListed, AuditAction.ChatOverseeRoomRead, AuditAction.ContactsMerged,
        AuditAction.DataSubjectExportRequested, AuditAction.DataSubjectExportGenerated, AuditAction.DataSubjectExportDownloaded,
        AuditAction.MemberErased, AuditAction.ContactErased, AuditAction.DataSubjectRequestBlocked,
        AuditAction.DataSubjectErasureRequested, AuditAction.GroupSenderErased, AuditAction.FriendLookupStarted,
        AuditAction.ChatMessageRemovedByModerator, AuditAction.TagCreated, AuditAction.TagChanged, AuditAction.TagArchived,
        AuditAction.TagRestored, AuditAction.QuickReplyCreated, AuditAction.QuickReplyChanged, AuditAction.QuickReplyDeleted,
        AuditAction.PrivateRoomMembersViewed, AuditAction.StorageLimitChanged, AuditAction.AnnouncementCreated,
        AuditAction.AnnouncementChanged, AuditAction.AnnouncementEnded, AuditAction.RoomHistoryClearedForEveryone,
        AuditAction.DealStagesChanged, AuditAction.CustomerListExported, AuditAction.CustomersImported, AuditAction.DealPipelinesChanged,
        AuditAction.StaffRecordCreated, AuditAction.StaffRecordChanged, AuditAction.StaffValueRevealed, AuditAction.StaffRecordDeleted,
        AuditAction.StaffRetentionChanged, AuditAction.StaffFileAdded, AuditAction.StaffFileOpened, AuditAction.StaffFileDownloaded,
        AuditAction.StaffFileChanged, AuditAction.StaffFileDeleted, AuditAction.StaffReminderChanged, AuditAction.ChannelPollVoted,
        AuditAction.ChannelPollEnded, AuditAction.ChannelPollCreated, AuditAction.ChannelPollActionRefused,
        AuditAction.FriendInviteAccepted, AuditAction.FriendInviteDeclined, AuditAction.FriendInviteDismissed, AuditAction.FileListViewed,
        AuditAction.FileLinksGiven, AuditAction.FileOpened, AuditAction.FileDownloaded, AuditAction.FileFiguresViewed,
        AuditAction.FileDeleted,
        ];

        Assert.Equal(order, AuditText.KnownActions);
        Assert.All(Enumerable.Range(0, 256).Select(static n => (AuditAction)n), action =>
        {
            Assert.Equal(
                security.Contains(action) ? AuditCategory.Security
                    : access.Contains(action) ? AuditCategory.Access
                    : data.Contains(action) ? AuditCategory.Data
                    : AuditCategory.None,
                AuditText.CategoryOf(action));
            bool inARange = action is (>= AuditAction.OrganizationUnitCreated and <= AuditAction.OrganizationUnitMembersChanged)
                or (>= AuditAction.TagCreated and <= AuditAction.QuickReplyDeleted)
                or (>= AuditAction.FileLinksGiven and <= AuditAction.FileDeleted);
            Assert.Equal(inARange && order.Contains(action), AuditText.UnnamedSentenceKey(action) is not null);
        });
    }

    private static Dictionary<string, string> Texts(string file)
        => XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);
}
