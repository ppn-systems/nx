// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Storage;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Composer.Sending;
using Nx.UI.Tests.Contacts;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>
/// Whoever is mentioned in a message with a file is told: the mentions travel from the composer through the real socket
/// session to the packet, also when the message is sent again after a restart.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class AttachmentMentionSendTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000d012");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000d013");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);

    [Fact]
    public Task ANameWithAFile_ReachesThePacket_AndTheRowKeepsIt() => RunAsync(async h =>
    {
        await h.SendAsync("@Lan xem giúp", "plan.pdf").ConfigureAwait(true);

        Sent sent = Assert.Single(h.Packets);
        Assert.Equal([s_lan], sent.MentionIds!);
        Assert.False(sent.MentionAll);
        ChatMessageItem row = Assert.Single(h.Rows).Message;
        Assert.Equal(MessageDeliveryState.Sent, row.DeliveryState);
        Assert.Equal([s_lan], row.MentionedMemberIds);
        Assert.False(row.MentionAll);
    });

    [Fact]
    public Task EveryoneWithAFile_ReachesThePacket() => RunAsync(async h =>
    {
        await h.SendAsync("@all họp lúc 3 giờ", "plan.pdf").ConfigureAwait(true);

        Sent sent = Assert.Single(h.Packets);
        Assert.Null(sent.MentionIds);
        Assert.True(sent.MentionAll);
        Assert.True(Assert.Single(h.Rows).Message.MentionAll);
    });

    [Fact]
    public Task AGroupReplyWithAFile_TellsTheAuthor() => RunAsync(async h =>
    {
        h.Entries.Single().ReplyCommand.Execute(null);
        await h.SendAsync(h.Vm.MessageComposer.ComposerText + "đây ạ", "plan.pdf").ConfigureAwait(true);

        Sent sent = Assert.Single(h.Packets);
        Assert.Equal([s_lan], sent.MentionIds!);
        Assert.Equal(h.Question.MessageId, sent.QuotedMessageId);
    }, withQuestion: true);

    [Fact]
    public Task OfTwoFiles_OnlyTheFirstCarriesTheMentions() => RunAsync(async h =>
    {
        await h.SendAsync("@Lan @all hai tệp", "a.pdf", "b.pdf").ConfigureAwait(true);

        Assert.Equal(2, h.Packets.Count);
        Assert.Equal([s_lan], h.Packets[0].MentionIds!);
        Assert.True(h.Packets[0].MentionAll);
        Assert.Null(h.Packets[1].MentionIds);
        Assert.False(h.Packets[1].MentionAll);
    });

    [Fact]
    public Task AFileWithoutACaption_MentionsNobody() => RunAsync(async h =>
    {
        await h.SendAsync(string.Empty, "plan.pdf").ConfigureAwait(true);

        Sent sent = Assert.Single(h.Packets);
        Assert.Equal("plan.pdf", sent.Body);
        Assert.Null(sent.MentionIds);
        Assert.False(sent.MentionAll);
    });

    [Fact]
    public async Task SentAgainAfterARestart_TheFileStillCarriesTheMentions()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.LoseTheConnection = true;
            await h.SendAsync("@Lan @all xem giúp", "plan.pdf").ConfigureAwait(true);
            Assert.Equal(MessageDeliveryState.NotConfirmed, Assert.Single(h.Rows).Message.DeliveryState);
        }, disk: disk).ConfigureAwait(true);

        await RunAsync(async h =>
        {
            await Assert.Single(h.Rows).SendAgainCommand!.PressAsync().ConfigureAwait(true);

            Sent sent = Assert.Single(h.Packets);
            Assert.Equal([s_lan], sent.MentionIds!);
            Assert.True(sent.MentionAll);
        }, disk: disk).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Answer.UploadRefused)]
    [InlineData(Answer.SendRejected)]
    [InlineData(Answer.SendRefused)]
    public Task AFailedFile_StillNamesItsMentions(Answer answer) => RunAsync(async h =>
    {
        h.Answer = answer;

        await h.SendAsync("@Lan @all xem giúp", "plan.pdf").ConfigureAwait(true);

        ChatMessageItem row = Assert.Single(h.Rows).Message;
        Assert.Equal(MessageDeliveryState.Failed, row.DeliveryState);
        ChatMessageItem returned = Assert.Single(h.Returned);
        Assert.Equal([s_lan], returned.MentionedMemberIds);
        Assert.True(returned.MentionAll);
    });

    // The demonstration run shows the same row as the real session.
    [Fact]
    public async Task TheOfflineSession_NamesTheMentionsOfAFileToo()
    {
        FakeWorkspaceSession fake = new();
        IReadOnlyList<ConversationRoomItem> rooms = await fake.LoadRoomsAsync().ConfigureAwait(true);

        ChatMessageItem sent = await fake.Attachments.SendAttachmentMessageAsync(
            rooms[0].RoomId, Guid.CreateVersion7(), ContactAndManagementBehaviourTests.File("a.pdf", "application/pdf"), "@Lan @all", null, [s_lan], true).ConfigureAwait(true);

        Assert.Equal([s_lan], sent.MentionedMemberIds);
        Assert.True(sent.MentionAll);
    }

    private static async Task RunAsync(Func<Harness, Task> body, bool withQuestion = false, LocalWorkspaceStore? disk = null)
    {
        using HttpClient http = new(new FakeSidecarHandler());
        SessionHarness real = new([], http);
        await using (real.Session.ConfigureAwait(true))
        {
            Harness harness = new(real, disk ?? MemoryStore.Open(), withQuestion);
            WorkspaceViewModel vm = harness.Vm;
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                await body(harness).ConfigureAwait(true);
            }
        }
    }

    public enum Answer
    {
        Stored,
        UploadRefused,
        SendRejected,
        SendRefused,
    }

    private sealed record Sent(string Body, Guid? QuotedMessageId, Guid[]? MentionIds, bool MentionAll);

    // The view models run over a substitute session; its two file sends are the real socket session's.
    private sealed class Harness
    {
        private readonly FakeFilePickerService _picker = new();

        public Harness(SessionHarness real, LocalWorkspaceStore disk, bool withQuestion)
        {
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Nhóm",
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };
            this.Question = new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = s_room,
                RoomSeq = 1,
                SenderId = s_lan,
                SenderName = "Lan",
                Body = "gửi mình bản kế hoạch",
                CreatedAtUtc = s_now,
            };

            IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            IReadOnlyList<ConversationRoomItem> rooms = [room];
            IReadOnlyList<ConversationMemberItem> members =
            [
                new() { MemberId = s_lan, DisplayName = "Lan" },
                new() { MemberId = s_minh, DisplayName = "Minh" },
            ];
            IReadOnlyList<ChatMessageItem> page = withQuestion ? [this.Question] : [];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(members));
            _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(members));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(page));
            _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(call => disk.LoadKeptMessagesAsync(call.Arg<CancellationToken>()));
            _ = session.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>()).Returns(call => disk.SaveKeptMessageAsync(call.Arg<KeptMessage>()));
            _ = session.RemoveKeptMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => disk.RemoveKeptMessageAsync(call.ArgAt<Guid>(0), call.ArgAt<Guid>(1)));
            _ = session.IsRoomKindKnown(Arg.Any<Guid>()).Returns(true);
            _ = session.Presence.Returns(Substitute.For<IRoomPresenceSource>());

            _ = session.Attachments.SendAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ReturnsForAnyArgs(async call =>
                this.Keep(await real.Session.Attachments.SendAttachmentMessageAsync(
                    call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<PickedMediaFile>(2), call.ArgAt<string>(3),
                    call.ArgAt<QuoteReplyPreview?>(4), call.ArgAt<IReadOnlyList<Guid>>(5), call.ArgAt<bool>(6)).ConfigureAwait(true)));
            _ = session.Attachments.RepeatAttachmentMessageAsync(default, default, default!, default!, default, default!, default).ReturnsForAnyArgs(async call =>
                this.Keep(await real.Session.Attachments.RepeatAttachmentMessageAsync(
                    call.ArgAt<Guid>(0), call.ArgAt<Guid>(1), call.ArgAt<PickedMediaFile>(2), call.ArgAt<string>(3),
                    call.ArgAt<QuoteReplyPreview?>(4), call.ArgAt<IReadOnlyList<Guid>>(5), call.ArgAt<bool>(6)).ConfigureAwait(true)));

            _ = real.Socket.Storage.RequestObjectUploadTicketAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(new ObjectUploadTicketOutcome(
                    this.Answer == Answer.UploadRefused ? OpStatus.Forbidden : OpStatus.Ok, Guid.CreateVersion7(), "https://sidecar.example.test", "ticket")));
            _ = real.Socket.Storage.CompleteObjectUploadAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = real.Socket.Messages.SendMessageAsync(
                    Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                    Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(call => this.Reply(new Sent(call.ArgAt<string>(2), call.ArgAt<Guid?>(3), call.ArgAt<Guid[]?>(4), call.ArgAt<bool>(5))));

            this.Vm = new WorkspaceViewModel(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), _picker, new FakeTimeProvider(s_now));
        }

        public WorkspaceViewModel Vm { get; }

        public ChatMessageItem Question { get; }

        public Answer Answer { get; set; }

        public bool LoseTheConnection { get; set; }

        public List<Sent> Packets { get; } = [];

        public List<ChatMessageItem> Returned { get; } = [];

        /// <summary>The messages this device sent.</summary>
        public IEnumerable<MessageEntryViewModel> Rows => this.Entries.Where(row => row.Message.IsMine);

        public IEnumerable<MessageEntryViewModel> Entries
            => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>();

        public async Task SendAsync(string text, params string[] files)
        {
            foreach (string name in files)
            {
                _picker.NextFiles.Clear();
                _picker.NextFiles.Add(ContactAndManagementBehaviourTests.File(name, "application/pdf"));
                await this.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            this.Vm.MessageComposer.ComposerText = text;
            await this.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        private ChatMessageItem Keep(ChatMessageItem returned)
        {
            this.Returned.Add(returned);
            return returned;
        }

        private Task<SendMessageOutcome> Reply(Sent packet)
        {
            if (this.LoseTheConnection)
            {
                return Task.FromException<SendMessageOutcome>(new TimeoutException());
            }

            if (this.Answer == Answer.SendRejected)
            {
                return Task.FromException<SendMessageOutcome>(new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0));
            }

            this.Packets.Add(packet);
            OpStatus status = this.Answer == Answer.SendRefused ? OpStatus.Invalid : OpStatus.Ok;
            return Task.FromResult(new SendMessageOutcome(status, Guid.CreateVersion7(), 2, s_now.ToUnixTimeMilliseconds()));
        }
    }
}
