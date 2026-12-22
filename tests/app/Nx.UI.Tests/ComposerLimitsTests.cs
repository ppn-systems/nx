// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ComposerLimitsTests
{
    [Fact]
    public void SendMessage_BodyOver8192Bytes_CannotSend_8192Can()
    {
        Assert.True(ComposerLimits.BodyFits(new string('a', 8192), isOmnichannelRoom: false, isInternalNote: false));
        Assert.False(ComposerLimits.BodyFits(new string('a', 8193), isOmnichannelRoom: false, isInternalNote: false));
        Assert.Equal(SendMessage.MaxBodyUtf8Bytes, ComposerLimits.ChatBodyUtf8Bytes);
        Assert.Equal(EditMessage.MaxBodyUtf8Bytes, ComposerLimits.EditBodyUtf8Bytes);
    }

    [Fact]
    public void OmnichannelAndNoteBodies_UseTheServiceCharacterLimit()
    {
        Assert.True(ComposerLimits.BodyFits(new string('a', 4000), isOmnichannelRoom: true, isInternalNote: false));
        Assert.False(ComposerLimits.BodyFits(new string('a', 4001), isOmnichannelRoom: true, isInternalNote: false));
        Assert.True(ComposerLimits.BodyFits(new string('a', 4000), isOmnichannelRoom: true, isInternalNote: true));
        Assert.False(ComposerLimits.BodyFits(new string('a', 4001), isOmnichannelRoom: true, isInternalNote: true));
        Assert.True(ComposerLimits.BodyFits(" " + new string('a', 4000) + " ", isOmnichannelRoom: true, isInternalNote: false));
    }

    [Fact]
    public void ThreeByteCharacters_AreCountedAsBytes()
    {
        string threeByte = new('\u20AC', 2731);

        Assert.Equal(2731, threeByte.Length);
        Assert.Equal(8193, Encoding.UTF8.GetByteCount(threeByte));
        Assert.False(ComposerLimits.BodyFits(threeByte, isOmnichannelRoom: false, isInternalNote: false));
        Assert.True(ComposerLimits.BodyFits(new string('\u20AC', 2730), isOmnichannelRoom: false, isInternalNote: false));
    }

    [Fact]
    public void EmojiExpansion_IsDroppedWhenItWouldOverflowTheBody()
    {
        string original = new('a', 8190);
        string expanded = original + "\U0001F60A";

        Assert.Equal(original, ComposerLimits.PreferIfFits(expanded, original, isOmnichannelRoom: false, isInternalNote: false));
        Assert.Equal("ab", ComposerLimits.PreferIfFits("ab", "a", isOmnichannelRoom: false, isInternalNote: false));
    }

    [Fact]
    public void MentionCap_MirrorsTheContractBound()
        => Assert.Equal(SendMessage.MaxMentionIds, ComposerLimits.MaxMentions);

    [Fact]
    public void BulkSelection_Over100_IsBlocked_OrChunked()
    {
        Assert.Equal(100, ComposerLimits.MaxBulkConversations);
        Assert.True(ComposerLimits.SelectionFits(100, BulkTagConversations.MaxConversationIds));
        Assert.False(ComposerLimits.SelectionFits(101, BulkTagConversations.MaxConversationIds));
        Assert.True(ComposerLimits.SelectionFits(ComposerLimits.MaxMergeSources, MergeContacts.MaxSourceContactIds));
        Assert.False(ComposerLimits.SelectionFits(ComposerLimits.MaxMergeSources + 1, MergeContacts.MaxSourceContactIds));
        Assert.True(ComposerLimits.SelectionFits(ComposerLimits.MaxAssignees, SetConversationAssignees.MaxAssigneeMemberIds));
        Assert.False(ComposerLimits.SelectionFits(ComposerLimits.MaxAssignees + 1, SetConversationAssignees.MaxAssigneeMemberIds));
    }

    [Fact]
    public async Task AddRoomMembersModal_SelectionOverBound_IsBlocked()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        Guid self = Guid.NewGuid();
        List<ConversationMemberItem> directory = [new ConversationMemberItem { MemberId = self, DisplayName = "Me" }];
        for (int i = 0; i < ComposerLimits.MaxMembersPerRequest + 1; i++)
        {
            directory.Add(new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "Member " + i });
        }

        _ = session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(directory);
        AddRoomMembersModalViewModel vm = new(session, new LocalizationService(), () => true, Guid.NewGuid, () => self, () => [], _ => Task.CompletedTask);

        await vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        for (int i = 0; i < ComposerLimits.MaxMembersPerRequest; i++)
        {
            vm.Candidates[i].IsSelected = true;
        }

        Assert.True(vm.CanConfirm);
        Assert.False(vm.IsSelectionOverLimit);

        vm.Candidates[ComposerLimits.MaxMembersPerRequest].IsSelected = true;

        Assert.False(vm.CanConfirm);
        Assert.True(vm.IsSelectionOverLimit);
        await vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = session.DidNotReceive().AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        Assert.True(vm.IsOpen);
    }

    [Fact]
    public async Task CreateGroupModal_SelectionOverBound_IsBlocked()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        Guid self = Guid.NewGuid();
        List<ConversationMemberItem> directory = [new ConversationMemberItem { MemberId = self, DisplayName = "Me" }];
        for (int i = 0; i < ComposerLimits.MaxMembersPerRequest + 1; i++)
        {
            directory.Add(new ConversationMemberItem { MemberId = Guid.NewGuid(), DisplayName = "Member " + i });
        }

        _ = session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(directory);
        CreateGroupModalViewModel vm = new(session, new LocalizationService(), () => self, _ => Task.FromResult<PickedMediaFile?>(null), _ => { }, (_, _) => Task.CompletedTask);

        await vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        vm.Name = "Group";
        for (int i = 0; i < ComposerLimits.MaxMembersPerRequest; i++)
        {
            vm.Candidates[i].IsSelected = true;
        }

        Assert.True(vm.CanConfirm);

        vm.Candidates[ComposerLimits.MaxMembersPerRequest].IsSelected = true;

        Assert.False(vm.CanConfirm);
        Assert.True(vm.IsSelectionOverLimit);
        await vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = session.DidNotReceiveWithAnyArgs().CreateChannelAsync(default!, default!, default, default, default);
    }

    [Fact]
    public void EditDraft_OverBytes_CannotSave()
    {
        MessageActionsViewModel vm = new(Substitute.For<IChatMessageActionWorkspaceSession>(), Substitute.For<IChannelMessageRecallWorkspaceSession>(), new LocalizationService(), Guid.NewGuid, static _ => false)
        {
            EditDraft = new string('a', 8192),
        };
        Assert.True(vm.CanSaveEdit);

        vm.EditDraft = new string('a', 8193);

        Assert.False(vm.CanSaveEdit);
        Assert.False(vm.SaveEditCommand.CanExecute(null));
    }

    [Fact]
    public void TextInputs_MaxLength_EqualsServiceLimit()
    {
        Assert.Equal(CreateChannel.MaxName - WireBounds.TextSlack, ComposerLimits.RoomName);
        Assert.Equal(CreateChannel.MaxTopic - WireBounds.TextSlack, ComposerLimits.RoomTopic);
        Assert.Equal(120, ComposerLimits.RoomName);
        Assert.Equal(500, ComposerLimits.RoomTopic);
        Assert.Equal(80, ComposerLimits.DisplayName);
        Assert.Equal(500, ComposerLimits.BioDescription);
        Assert.Equal(32, ComposerLimits.PhoneNumber);
        Assert.Equal(40, ComposerLimits.LabelName);
        Assert.Equal(120, ComposerLimits.BoardTitle);
        Assert.Equal(2000, ComposerLimits.BoardContent);
        Assert.Equal(200, ComposerLimits.SearchQuery);
        Assert.Equal(300, ComposerLimits.Greeting);
        Assert.Equal(100, ComposerLimits.ContactDisplayName);
        Assert.Equal(32, ComposerLimits.QuickReplyShortcut);
        Assert.Equal(80, ComposerLimits.QuickReplyTitle);
        Assert.Equal(4000, ComposerLimits.QuickReplyBody);
        Assert.Equal(48, ComposerLimits.OrganizationSlug);
        Assert.Equal(254, ComposerLimits.Email);
        Assert.Equal(256, ComposerLimits.Password);

        string views = Path.Combine(FindRepositoryRoot(), "ui", "Nx.UI.Components", "Views");
        (string File, string Binding, string Const)[] bound =
        [
            ("EditRoomProfileModalView.axaml", "Text=\"{Binding Name, Mode=TwoWay}\"", nameof(ComposerLimits.RoomName)),
            ("EditRoomProfileModalView.axaml", "Text=\"{Binding Topic, Mode=TwoWay}\"", nameof(ComposerLimits.RoomTopic)),
            ("ProfileModalView.axaml", "Text=\"{Binding EditDisplayName}\"", nameof(ComposerLimits.DisplayName)),
            ("ProfileModalView.axaml", "Text=\"{Binding EditBioDescription}\"", nameof(ComposerLimits.BioDescription)),
            ("ProfileModalView.axaml", "Text=\"{Binding EditPhoneNumber}\"", nameof(ComposerLimits.PhoneNumber)),
            ("ManageLabelsModalView.axaml", "Text=\"{Binding DraftName, Mode=TwoWay}\"", nameof(ComposerLimits.LabelName)),
            ("ConversationDetailsView.axaml", "Text=\"{Binding Room.Board.NewItemTitle, Mode=TwoWay}\"", nameof(ComposerLimits.BoardTitle)),
            ("ConversationDetailsView.axaml", "Text=\"{Binding Room.Board.NewItemContent, Mode=TwoWay}\"", nameof(ComposerLimits.BoardContent)),
            ("ConversationDetailsView.axaml", "Text=\"{Binding MessageTimeline.InChatSearch.Query, Mode=TwoWay}\"", nameof(ComposerLimits.SearchQuery)),
            ("ConversationDetailsView.axaml", "Text=\"{Binding CustomerInfo.EditCustomerNameInput, Mode=TwoWay}\"", nameof(ComposerLimits.ContactDisplayName)),
            ("ConversationTimelineView.axaml", "Text=\"{Binding MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput, Mode=TwoWay}\"", nameof(ComposerLimits.QuickReplyShortcut)),
            ("ConversationTimelineView.axaml", "Text=\"{Binding MessageComposer.QuickReplyLibrary.QuickReplyTitleInput, Mode=TwoWay}\"", nameof(ComposerLimits.QuickReplyTitle)),
            ("ConversationTimelineView.axaml", "Text=\"{Binding MessageComposer.QuickReplyLibrary.QuickReplyContentInput, Mode=TwoWay}\"", nameof(ComposerLimits.QuickReplyBody)),
            ("ChooseServerView.axaml", "Text=\"{Binding OrganizationSlugInput, Mode=TwoWay}\"", nameof(ComposerLimits.OrganizationSlug)),
            ("ChooseServerView.axaml", "Text=\"{Binding EmailInput, Mode=TwoWay}\"", nameof(ComposerLimits.Email)),
            ("ChooseServerView.axaml", "Text=\"{Binding PasswordInput, Mode=TwoWay}\"", nameof(ComposerLimits.Password)),
            ("WorkspaceView.axaml", "<TextBox Text=\"{Binding Name, Mode=TwoWay}\"", nameof(ComposerLimits.RoomName)),
            ("WorkspaceView.axaml", "<TextBox Text=\"{Binding Topic, Mode=TwoWay}\"", nameof(ComposerLimits.RoomTopic)),
            ("WorkspaceView.axaml", "<TextBox Text=\"{Binding Greeting, Mode=TwoWay}\"", nameof(ComposerLimits.Greeting)),
        ];

        foreach ((string file, string binding, string constant) in bound)
        {
            string text = File.ReadAllText(Path.Combine(views, file));
            Assert.Contains($"{binding} MaxLength=\"{{x:Static composer:ComposerLimits.{constant}}}\"", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task LabelManager_SaveWithOver1000Rooms_IsBlockedBeforeAnyPacket_1000Passes()
    {
        IConversationLabelWorkspaceSession session = Substitute.For<IConversationLabelWorkspaceSession>();
        ConversationLabelManagerViewModel vm = new(session, new LocalizationService(), () => [], () => { })
        {
            DraftName = "Tag",
        };

        for (int i = 0; i < ComposerLimits.MaxRoomsPerLabel + 1; i++)
        {
            vm.AssignableRooms.Add(new LabelRoomOptionViewModel(Guid.NewGuid(), "r" + i, isAssigned: true));
        }

        await vm.SaveLabelCommand.ExecuteAsync(null);

        Assert.True(vm.HasValidationError);
        _ = await session.DidNotReceiveWithAnyArgs().UpsertLabelAsync(default, default!, default, default, default!, default);

        vm.AssignableRooms[0].IsAssigned = false;
        await vm.SaveLabelCommand.ExecuteAsync(null);

        _ = await session.ReceivedWithAnyArgs(1).UpsertLabelAsync(default, default!, default, default, default!, default);
    }

    [Fact]
    public void LabelLimits_MatchContracts()
    {
        Assert.Equal(32, ComposerLimits.MaxLabelsPerRoom);
        Assert.Equal(1000, ComposerLimits.MaxRoomsPerLabel);
        Assert.True(ComposerLimits.SelectionFits(32, ComposerLimits.MaxLabelsPerRoom));
        Assert.False(ComposerLimits.SelectionFits(33, ComposerLimits.MaxLabelsPerRoom));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "ui", "Nx.UI.Components", "Views")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    [Fact]
    public void MentionLimitExceededFormat_ExistsInBothLocales_WithOnePlaceholder()
    {
        foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
        {
            LocalizationService loc = new() { Locale = locale };
            string raw = loc.Get("MentionLimitExceededFormat");
            Assert.False(string.IsNullOrWhiteSpace(raw));
            Assert.Contains("{0}", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("{1}", raw, StringComparison.Ordinal);
            Assert.Contains("50", loc.Format("MentionLimitExceededFormat", ComposerLimits.MaxMentions), StringComparison.Ordinal);
        }
    }
}
