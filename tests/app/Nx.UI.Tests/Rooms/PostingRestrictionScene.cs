// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Tests.Rooms;

/// <summary>A workspace in which a plain member has a group open, and pushes that change the member's right to post.</summary>
internal sealed class PostingRestrictionScene
{
    public const string RestrictedTitle = "Lớp 12A1";

    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    private PostingRestrictionScene(IWorkspaceSession session, WorkspaceViewModel vm, ShowcaseRoomPresence presence, FakeTimeProvider time)
    {
        this.Time = time;
        this.Session = session;
        this.Vm = vm;
        this.Presence = presence;
    }

    public static Guid RoomId => s_room;

    public static Guid OtherRoomId => s_other;

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Vm { get; }

    public ShowcaseRoomPresence Presence { get; }

    /// <summary>The clock of the workspace.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>How often the clipboard was asked for files.</summary>
    public int ClipboardReads { get; private set; }

    public MessageEntryViewModel Row()
        => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == s_message);

    /// <summary>The room as the server would list it for the member.</summary>
    public static ConversationRoomItem Room(Guid roomId, bool maySend, RoomMemberRole role = RoomMemberRole.Member) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = roomId == s_room ? RestrictedTitle : "Tổ Toán",
        MyRole = role,
        MemberPermissions = maySend ? RoomMemberPermissions.All : RoomMemberPermissions.All & ~RoomMemberPermissions.SendMessages,
        LastSeq = 1,
        LastReadSeq = 1,
        LastActivityAtUtc = s_now,
    };

    public void Push(params ConversationRoomItem[] rooms)
        => this.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(new List<ConversationRoomItem>(rooms));

    public static async Task<PostingRestrictionScene> CreateAsync(bool maySend = true, AppLocale locale = AppLocale.Vietnamese)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        ShowcaseRoomPresence presence = new();
        _ = session.Presence.Returns(presence);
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
        IReadOnlyList<ConversationRoomItem> rooms = [Room(s_room, maySend), Room(s_other, maySend: true)];
        ChatMessageItem message = new()
        {
            MessageId = s_message,
            RoomId = s_room,
            RoomSeq = 1,
            SenderId = s_me,
            SenderName = "Tôi",
            IsMine = true,
            Body = "Chào cả lớp",
            CreatedAtUtc = s_now.AddMinutes(-5),
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));

        PostingRestrictionScene? scene = null;
        FakeTimeProvider time = new(s_now);
        WorkspaceViewModel vm = new(
            session,
            new SynchronousUIDispatcher(),
            new LocalizationService { Locale = locale },
            new InMemoryFilePickerService(),
            time,
            clipboardMediaProvider: () =>
            {
                scene!.ClipboardReads++;
                return Task.FromResult<IReadOnlyList<PickedMediaFile>>(
                    [new PickedMediaFile { FileName = "a.txt", ContentType = "text/plain", Data = [1] }]);
            });
        scene = new PostingRestrictionScene(session, vm, presence, time);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        return scene;
    }
}
