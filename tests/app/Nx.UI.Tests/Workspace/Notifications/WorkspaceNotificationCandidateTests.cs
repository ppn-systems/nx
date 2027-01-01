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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notifications;

/// <summary>Builds a <see cref="WorkspaceViewModel"/> over a stubbed session for per-room notification level tests.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class NotifyLevelWorkspaceHarness
{
    public static readonly Guid ActiveRoom = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    public static readonly Guid OtherRoom = Guid.Parse("01930000-0000-7000-8000-00000000f002");
    public static readonly Guid Me = Guid.Parse("01930000-0000-7000-8000-00000000f0aa");
    public static readonly DateTimeOffset Now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    public NotifyLevelWorkspaceHarness(IReadOnlyList<ConversationRoomItem> rooms, IUIDispatcher? dispatcher = null, IWorkspaceSession? session = null, FakeTimeProvider? time = null)
    {
        this.Time = time ?? new FakeTimeProvider(Now);
        this.Session = CreateSession(rooms, session);
        this.Vm = new WorkspaceViewModel(
            this.Session,
            dispatcher ?? new FakeSynchronousUIDispatcher(),
            new LocalizationService(),
            new FakeFilePickerService(),
            this.Time,
            onIncomingNotificationCandidate: message => this.Candidates.Add(message.RoomId),
            onDueReminderCandidate: (room, _) => this.DueCandidates.Add(room));
    }

    public FakeTimeProvider Time { get; }

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Vm { get; }

    public List<Guid> Candidates { get; } = [];

    public List<Guid> DueCandidates { get; } = [];

    public static ConversationRoomItem Room(Guid id, ConversationKind kind, NotifyLevel level, int unread = 0, int mentions = 0) => new()
    {
        RoomId = id,
        Section = WorkspaceSection.InternalChat,
        Kind = kind,
        Title = "phong-" + id.ToString("N")[^4..],
        NotifyLevel = level,
        UnreadCount = unread,
        MentionCount = mentions,
        LastSeq = 1,
        LastActivityAtUtc = Now,
    };

    public static ChatMessageItem Incoming(
        Guid roomId,
        long seq,
        bool mentionsMe = false,
        bool direct = false,
        bool mine = false,
        QuoteReplyPreview? quote = null)
    {
        return new ChatMessageItem
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = mine ? Me : Guid.NewGuid(),
            SenderName = "Đồng nghiệp",
            IsMine = mine,
            Body = "noi dung",
            MentionsMe = mentionsMe,
            MentionsMeDirectly = direct,
            QuoteReply = quote,
            CreatedAtUtc = Now,
        };
    }

    public void Push(ChatMessageItem message) => this.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

    internal static IWorkspaceSession CreateSession(IReadOnlyList<ConversationRoomItem> rooms, IWorkspaceSession? substitute = null)
    {
        IWorkspaceSession session = substitute ?? Substitute.For<IWorkspaceSession>();
        if (session is ISessionConnectionWorkspaceSession connection)
        {
            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        }

        SessionStub.SignIn(session, Me);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        return session;
    }
}

public sealed class WorkspaceNotificationCandidateTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;
    private static readonly Guid s_other = NotifyLevelWorkspaceHarness.OtherRoom;

    [Fact]
    public async Task IncomingMessage_PublicChannelDefaultLevel_Mention_RaisesCandidate()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PublicChannel, NotifyLevel.Default).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2, mentionsMe: true, direct: true));
            Assert.Equal([s_other], h.Candidates);
        }
    }

    [Fact]
    public async Task IncomingMessage_PublicChannelAllLevel_Plain_RaisesCandidate()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PublicChannel, NotifyLevel.All).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2));
            Assert.Equal([s_other], h.Candidates);
        }
    }

    [Fact]
    public async Task IncomingMessage_MentionsLevel_ReplyToMyMessageThatIsNotHeld_RaisesCandidateOnce()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PrivateChannel, NotifyLevel.Mentions).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            ChatMessageItem reply = Reply(3, toMe: true);
            h.Push(reply);
            h.Push(reply);

            Assert.Equal([s_other], h.Candidates);
        }
    }

    [Fact]
    public async Task IncomingMessage_MentionsLevel_ReplyToSomebodyElse_RaisesNothing()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PrivateChannel, NotifyLevel.Mentions).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(Reply(3, toMe: false));

            Assert.Empty(h.Candidates);
        }
    }

    [Theory]
    [InlineData(NotifyLevel.None, false)]
    [InlineData(NotifyLevel.Mentions, true)]
    public async Task IncomingMessage_ReplyToMe_InAMutedRoomOrAtLevelNone_RaisesNothing(NotifyLevel level, bool muted)
    {
        ConversationRoomItem quiet = NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PrivateChannel, level) with { IsMuted = muted };
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default), quiet]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);

            h.Push(Reply(3, toMe: true));

            Assert.Empty(h.Candidates);
        }
    }

    private static ChatMessageItem Reply(long seq, bool toMe)
        => NotifyLevelWorkspaceHarness.Incoming(s_other, seq, quote: new QuoteReplyPreview(Guid.NewGuid(), "Ai đó", "x")) with { RepliesToMe = toMe };

    [Fact]
    public async Task IncomingMessage_MentionsLevelChannel_StillIncrementsUnreadCount()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PublicChannel, NotifyLevel.Mentions).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2));

            Assert.Empty(h.Candidates);
            ConversationListItemViewModel row = h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_other);
            Assert.Equal(1, row.UnreadCount);
            Assert.Contains("noi dung", row.PreviewText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task IncomingMessage_OwnMessage_NeverRaisesCandidate()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(ConversationKind.PublicChannel, NotifyLevel.All).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_other, 2, mine: true));
            Assert.Empty(h.Candidates);
        }
    }

    [Fact]
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell owns the attached session.")]
    public async Task IncomingMessage_InBackgroundRoom_ToastNeverCarriesTheMessageText()
    {
        const string Body = "so dien thoai bi mat 0900000000";
        Guid directRoom = Guid.Parse("01930000-0000-7000-8000-000000001002");
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            FakeWorkspaceSession session = new(null);
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            shell.Settings.EnableNotifications = true;
            await shell.ActiveWorkspace!.SelectRoomAsync(Guid.Parse("01930000-0000-7000-8000-000000001001")).ConfigureAwait(true);

            _ = session.SimulateIncomingMessage(directRoom, "Minh Anh", Body);

            Assert.True(shell.Toast.IsVisible);
            Assert.Equal("Tin nhắn mới từ Minh Anh", shell.Toast.Title);
            Assert.Equal("Trong hội thoại Nguyễn Minh Anh", shell.Toast.Subtitle);
        }
    }

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(ConversationKind kind, NotifyLevel level)
    {
        NotifyLevelWorkspaceHarness h = new(
        [
            NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default),
            NotifyLevelWorkspaceHarness.Room(s_other, kind, level),
        ]);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        return h;
    }
}
