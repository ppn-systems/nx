// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>A message can lose its file and keep its text: what the member sees of it, for a picture and a document.</summary>
public sealed class RemovedMessageFileTests
{
    private const string Caption = "biên bản tuần này";

    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_object = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly LocalizationService s_loc = new();

    public static TheoryData<string, string, string, RemovedFileKind, string> Files => new()
    {
        { "anh-gia.png", "image/png", "anh-gia.png", RemovedFileKind.Picture, "PictureRemovedByAdministrator" },
        { "tai-lieu-gia.pdf", "application/pdf", "Đã gửi tệp (tai-lieu-gia.pdf)", RemovedFileKind.File, "FileRemovedByAdministrator" },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void Mapper_OfARemovedFile_GivesNoAttachment_AndKeepsTheObjectToForget(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        ChatMessageItem removed = Map(Snapshot(fileName, contentType, body, modSeq: 2, kind));
        ChatMessageItem ordinary = Map(Snapshot(fileName, contentType, body, modSeq: 1, RemovedFileKind.None));

        Assert.NotEmpty(key);
        Assert.Equal((kind, s_object), (removed.RemovedFile, removed.RemovedFileObjectId));
        Assert.Null(removed.Attachment);
        Assert.Equal((RemovedFileKind.None, Guid.Empty), (ordinary.RemovedFile, ordinary.RemovedFileObjectId));
        Assert.Equal(s_object, ordinary.Attachment?.ObjectId);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Row_Quote_AndRoomList_ShowTheNotice_InPlaceOfTheFile(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        NotifyLevelWorkspaceHarness h = await OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Map(Snapshot(fileName, contentType, body, modSeq: 2, RemovedFileKind.None)));
            h.Push(Reply(fileName));
            Assert.False(Row(h, s_message).IsFileRemoved);

            h.Push(Removed(fileName, contentType, kind, body: string.Empty, modSeq: 4));

            string notice = s_loc.Get(key);
            MessageEntryViewModel row = Row(h, s_message);
            Assert.True(row.IsFileRemoved);
            Assert.Equal(notice, row.RemovedFileText);
            Assert.Null(row.Attachment);
            Assert.DoesNotContain(fileName, row.AccessibleSummary, StringComparison.Ordinal);
            Assert.Equal(notice, h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last().QuoteSnippet);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task RoomList_PreviewOfTheRemovedFile_IsTheNotice(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        NotifyLevelWorkspaceHarness h = await OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Map(Snapshot(fileName, contentType, body, modSeq: 2, RemovedFileKind.None)));

            h.Push(Removed(fileName, contentType, kind, body: string.Empty, modSeq: 3));

            ConversationListItemViewModel room = h.Vm.ConversationList.Conversations.Single(r => r.RoomId == NotifyLevelWorkspaceHarness.ActiveRoom);
            Assert.EndsWith(s_loc.Get(key), room.PreviewText, StringComparison.Ordinal);
            Assert.DoesNotContain(fileName, room.PreviewText, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Text_OfAMessageThatLostItsFile_Stays_AndCannotBeEdited(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        NotifyLevelWorkspaceHarness h = await OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = body;
            _ = key;
            h.Push(Map(Snapshot(fileName, contentType, Caption, modSeq: 2, RemovedFileKind.None)));
            h.Push(Removed(fileName, contentType, kind, Caption, modSeq: 3));

            MessageEntryViewModel row = Row(h, s_message);
            Assert.True(row.IsFileRemoved);
            Assert.Contains(Caption, row.AccessibleSummary, StringComparison.Ordinal);
            Assert.False(row.CanEditMessage);

            // My own message of words alone can be edited: the removal is what refuses above.
            Guid words = Guid.CreateVersion7();
            h.Push(NotifyLevelWorkspaceHarness.Incoming(NotifyLevelWorkspaceHarness.ActiveRoom, 3, mine: true) with { MessageId = words });
            Assert.True(Row(h, words).CanEditMessage);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Composer_QuoteOfTheFile_ShowsTheNotice(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        NotifyLevelWorkspaceHarness h = await OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Map(Snapshot(fileName, contentType, body, modSeq: 2, RemovedFileKind.None)));
            Row(h, s_message).ReplyCommand.Execute(null);

            h.Push(Removed(fileName, contentType, kind, body: string.Empty, modSeq: 3));

            Assert.Equal(s_loc.Get(key), h.Vm.MessageComposer.ActiveQuoteReply?.Snippet);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task SearchHits_ThatShowedTheFile_ShowTheNotice_AndTextStays(
        string fileName, string contentType, string body, RemovedFileKind kind, string key)
    {
        NotifyLevelWorkspaceHarness h = await OpenAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            ChatMessageItem file = Map(Snapshot(fileName, contentType, body, modSeq: 2, RemovedFileKind.None));
            ChatMessageItem words = NotifyLevelWorkspaceHarness.Incoming(NotifyLevelWorkspaceHarness.ActiveRoom, 3) with { Body = Caption };
            _ = h.Session.SearchRoomMessagesAsync(Arg.Any<Guid>(), "gia", Arg.Any<Guid?>(), Arg.Any<DateTimeOffset?>(), Arg.Any<DateTimeOffset?>(), Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [file, words])));
            h.Vm.MessageTimeline.InChatSearch.Query = "gia";
            await h.Vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            h.Vm.ConversationList.MessageSearch.SetQuery("gia");
            h.Time.Advance(SidebarMessageSearchViewModel.Debounce);
            await h.Vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);

            h.Push(Removed(fileName, contentType, kind, body: string.Empty, modSeq: 4));

            string notice = s_loc.Get(key);
            Assert.Equal([notice, Caption], h.Vm.MessageTimeline.InChatSearch.Results.Select(r => r.Snippet));
            Assert.Equal(
                [notice, Caption],
                h.Vm.ConversationList.MessageSearch.Results.Select(r => r.SnippetBefore + r.SnippetMatch + r.SnippetAfter));

            // An answer that left the server before the removal still carries the file's name.
            await h.Vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal([notice, Caption], h.Vm.MessageTimeline.InChatSearch.Results.Select(r => r.Snippet));
        }
    }

    private static async Task<NotifyLevelWorkspaceHarness> OpenAsync()
    {
        NotifyLevelWorkspaceHarness h = new(
        [
            NotifyLevelWorkspaceHarness.Room(NotifyLevelWorkspaceHarness.ActiveRoom, ConversationKind.PublicChannel, NotifyLevel.Default),
        ]);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        await h.Vm.SelectRoomAsync(NotifyLevelWorkspaceHarness.ActiveRoom).ConfigureAwait(true);
        return h;
    }

    private static MessageEntryViewModel Row(NotifyLevelWorkspaceHarness h, Guid messageId)
        => h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == messageId);

    private static ChatMessageSnapshot Snapshot(string fileName, string contentType, string body, long modSeq, RemovedFileKind removed)
        => new(
            s_message,
            NotifyLevelWorkspaceHarness.ActiveRoom,
            RoomSeq: 2,
            modSeq,
            SenderId: NotifyLevelWorkspaceHarness.Me,
            ClientMessageId: Guid.Empty,
            MessageKind.User,
            ReplyToMessageId: Guid.Empty,
            body,
            MentionIds: [],
            MentionAll: false,
            CreatedAtUnixMs: NotifyLevelWorkspaceHarness.Now.ToUnixTimeMilliseconds(),
            EditedAtUnixMs: 0,
            IsRecalled: false,
            AttachmentObjectId: s_object,
            AttachmentFileName: removed == RemovedFileKind.None ? fileName : string.Empty,
            AttachmentContentType: removed == RemovedFileKind.None ? contentType : string.Empty,
            AttachmentSizeBytes: removed == RemovedFileKind.None ? 10 : 0,
            RemovedFile: removed);

    private static ChatMessageItem Map(ChatMessageSnapshot snapshot)
        => WorkspaceModelMapper.MapMessage(snapshot, NotifyLevelWorkspaceHarness.Me, "Tôi", s_loc);

    private static ChatMessageItem Removed(string fileName, string contentType, RemovedFileKind kind, string body, long modSeq)
        => Map(Snapshot(fileName, contentType, body, modSeq, kind));

    private static ChatMessageItem Reply(string quoted)
        => NotifyLevelWorkspaceHarness.Incoming(
            NotifyLevelWorkspaceHarness.ActiveRoom,
            3,
            quote: new QuoteReplyPreview(s_message, "Tôi", quoted));
}
