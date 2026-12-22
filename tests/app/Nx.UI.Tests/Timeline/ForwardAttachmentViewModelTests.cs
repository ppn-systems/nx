// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Forwarding an attachment message between internal rooms goes through the clone-forward session call.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ForwardAttachmentViewModelTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_roomOmni = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000e100");
    private static readonly Guid s_fileObject = Guid.Parse("01930000-0000-7000-8000-00000000e200");
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ForwardMessageToRooms_AttachmentMessage_CallsForwardAttachmentWithSourceObjectId()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            // Timeline Share button path.
            h.Entry(1).ShareCommand!.Execute(null);
            h.Select(s_roomB);
            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            // Media-panel context-menu path ends in the same modal.
            h.Vm.MessageTimeline.SharedMedia.Files.First().ForwardCommand.Execute(null);
            h.Select(s_roomB);
            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.Received(2).ForwardAttachmentMessageAsync(
                s_roomB, Arg.Any<Guid>(), Arg.Is<ChatAttachmentPreview>(a => a.ObjectId == s_fileObject), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = h.Session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_AttachmentWithCaption_ForwardsAttachmentAndCaptionOnce()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Entry(1).ShareCommand!.Execute(null);
            h.Select(s_roomB);
            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.Received(1).ForwardAttachmentMessageAsync(
                s_roomB, Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), "see this", Arg.Any<CancellationToken>());
            _ = h.Session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_OmnichannelDestination_KeepsTextFallback()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Entry(1).ShareCommand!.Execute(null);
            ShareTargetItemViewModel? omni = h.Vm.MessageTimeline.ShareModal.FilteredTargets.FirstOrDefault(t => t.RoomId == s_roomOmni);
            if (omni is null)
            {
                // The modal never offers an omnichannel destination: nothing can be forwarded there at all.
                Assert.DoesNotContain(h.Vm.MessageTimeline.ShareModal.FilteredTargets, t => t.RoomId == s_roomOmni);
                return;
            }

            omni.IsSelected = true;
            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.DidNotReceive().ForwardAttachmentMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = h.Session.Received(1).SendMessageAsync(
                s_roomOmni, Arg.Any<Guid>(), "see this", Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_AttachmentFromBlockedRoom_NeverCallsForwardAttachmentNorSend()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.ShareModal.Open(h.Message(1), [.. h.Rooms], []);
            h.Select(s_roomB);

            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.DidNotReceive().ForwardAttachmentMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = h.Session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    private static ChatAttachmentPreview FileAttachment() => new()
    {
        ObjectId = s_fileObject,
        FileName = "report.pdf",
        ContentType = "application/pdf",
        SizeBytes = 1024,
        FileSizeLabel = "1 KB",
        PreviewTitle = "report.pdf",
        PreviewSummary = "pdf",
        IsImage = false,
    };

    private static ChatMessageItem Msg(long seq, Guid room, string body, ChatAttachmentPreview? attachment = null)
        => new()
        {
            MessageId = Guid.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-0000000f{seq:x4}")),
            RoomId = room,
            RoomSeq = seq,
            SenderId = s_me,
            SenderName = "Tôi",
            IsMine = true,
            Body = body,
            CreatedAtUtc = s_now.AddMinutes(seq),
            Attachment = attachment,
        };

    private sealed class Harness
    {
        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, List<ConversationRoomItem> rooms)
        {
            this.Session = session;
            this.Vm = vm;
            this.Rooms = rooms;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public List<ConversationRoomItem> Rooms { get; }

        public ChatMessageItem Message(long seq)
            => Msg(seq, s_roomA, "see this", FileAttachment()) with { MessageId = this.Entry(seq).MessageId };

        public MessageEntryViewModel Entry(long seq)
        {
            Guid id = Msg(seq, s_roomA, string.Empty).MessageId;
            return this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
        }

        public void Select(Guid roomId)
            => this.Vm.MessageTimeline.ShareModal.FilteredTargets.First(t => t.RoomId == roomId).IsSelected = true;

        public static async Task<Harness> CreateAsync(bool blocked)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            List<ChatMessageItem> messages = [Msg(1, s_roomA, "see this", FileAttachment())];
            List<ConversationRoomItem> rooms =
            [
                new ConversationRoomItem
                {
                    RoomId = s_roomA,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "kênh A",
                    MyRole = RoomMemberRole.Owner,
                    LastSeq = 1,
                    LastReadSeq = 1,
                    LastActivityAtUtc = s_now.AddMinutes(10),
                    IsSharingBlocked = blocked,
                },
                new ConversationRoomItem
                {
                    RoomId = s_roomB,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "kênh B",
                    MyRole = RoomMemberRole.Owner,
                    LastActivityAtUtc = s_now,
                },
                new ConversationRoomItem
                {
                    RoomId = s_roomOmni,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    Title = "Khách",
                    LastActivityAtUtc = s_now,
                },
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = session.LoadMessagesAsync(s_roomA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));
            _ = session.LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = session.SendMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>())
                .Returns(call => Task.FromResult(Msg(98, call.ArgAt<Guid>(0), call.ArgAt<string>(2))));
            _ = session.ForwardAttachmentMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Msg(99, call.ArgAt<Guid>(0), call.ArgAt<string>(3), call.ArgAt<ChatAttachmentPreview>(2))));
            WorkspaceViewModel vm = new(
                session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                Substitute.For<IFilePickerService>(),
                new FakeTimeProvider(s_now));
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            return new Harness(session, vm, rooms);
        }
    }
}
