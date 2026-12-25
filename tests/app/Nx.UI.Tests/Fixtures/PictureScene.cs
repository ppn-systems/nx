// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A workspace with one open room over a substitute session with a connection: messages are pushed or loaded as the
/// test says, and every download of an object is counted. For tests marked with <see cref="SingleThreadFactAttribute"/>.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class PictureScene : IAsyncDisposable
{
    public static readonly Guid RoomId = Guid.Parse("01930000-0000-7000-8000-00000000f615");
    public static readonly Guid OtherRoomId = Guid.Parse("01930000-0000-7000-8000-00000000f616");
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private long _seq;

    private PictureScene(FakeTimeProvider time)
    {
        this.Session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        ConversationRoomItem room = new()
        {
            RoomId = RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh",
            LastSeq = 1,
            LastActivityAtUtc = Now,
        };
        IReadOnlyList<ConversationRoomItem> rooms = [room, room with { RoomId = OtherRoomId, Title = "khác", LastActivityAtUtc = Now.AddMinutes(-5) }];
        IWorkspaceSession session = this.Session;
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
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(call.Arg<Guid>() == RoomId ? [.. this.Page] : []));
        _ = session.SyncedChanges(Arg.Any<Guid>()).Returns(_ => this.Changes);
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => this.Members);
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(call => this.Cached.ContainsKey(call.Arg<Guid>()));
        _ = session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(this.Cached.GetValueOrDefault(call.Arg<Guid>())));
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _requested.Enqueue(call.Arg<Guid>());
            return this.Download(call.Arg<Guid>());
        });

        this.Workspace = new WorkspaceViewModel(
            session,
            new SingleThreadUIDispatcher(),
            this.Loc,
            this.Picker,
            time,
            clipboardImageWriter: bytes =>
            {
                this.Copied.Add(bytes);
                return Task.CompletedTask;
            });
    }

    private readonly ConcurrentQueue<Guid> _requested = new();

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Workspace { get; }

    public LocalizationService Loc { get; } = new();

    public InMemoryFilePickerService Picker { get; } = new();

    /// <summary>What a load of the room returns.</summary>
    public List<ChatMessageItem> Page { get; } = [];

    /// <summary>What the last load reports as changed.</summary>
    public IReadOnlyList<ChatMessageItem> Changes { get; set; } = [];

    /// <summary>What a load of the members of a room answers.</summary>
    public Task<IReadOnlyList<ConversationMemberItem>> Members { get; set; } = Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]);

    /// <summary>The objects on the device.</summary>
    public Dictionary<Guid, byte[]> Cached { get; } = [];

    public List<byte[]> Copied { get; } = [];

    /// <summary>What the next download answers.</summary>
    public Func<Guid, Task<byte[]?>> Download { get; set; } = static _ => Task.FromResult<byte[]?>([4, 2]);

    public int Downloads => _requested.Count;

    public int DownloadsOf(ChatMessageItem message) => _requested.Count(id => id == message.Attachment!.ObjectId);

    public static Task<PictureScene> OpenAsync(bool autoPreload = true, params ChatMessageItem[] page)
        => OpenAsync(autoPreload, new FakeTimeProvider(Now), page);

    public static async Task<PictureScene> OpenAsync(bool autoPreload, FakeTimeProvider time, params ChatMessageItem[] page)
    {
        PictureScene scene = new(time);
        scene.Page.AddRange(page);
        scene._seq = page.Length == 0 ? 0 : page.Max(static m => m.RoomSeq);
        scene.Workspace.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = autoPreload });
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(RoomId, scene.Workspace.Room.ActiveRoomId);
        return scene;
    }

    public static ChatAttachmentPreview File(string name) => ChatAttachmentPreview.Create(Guid.CreateVersion7(), name, "application/pdf", 2);

    public static ChatAttachmentPreview Picture(string name = "anh.png") => ChatAttachmentPreview.Create(Guid.CreateVersion7(), name, "image/png", 2);

    public static ChatMessageItem Message(long seq, ChatAttachmentPreview? attachment = null, string body = "")
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = RoomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = Guid.Parse("01930000-0000-7000-8000-000000000003"),
            SenderName = "Đồng nghiệp",
            Body = body,
            Attachment = attachment,
            CreatedAtUtc = Now.AddMinutes(-1),
        };

    public ChatMessageItem Next(ChatAttachmentPreview? attachment = null, string body = "") => Message(++_seq, attachment, body);

    /// <summary>The recalled version of a message, as the mappers build it: no text and no file.</summary>
    /// <summary>The picture ids the open viewer holds.</summary>
    public IReadOnlyList<Guid> Viewed => [.. this.Workspace.MessageTimeline.PhotoViewer.AllPhotos.Select(static p => p.MessageId)];

    public ChatMessageItem Recalled(ChatMessageItem message)
        => message with { IsRecalled = true, Body = string.Empty, Attachment = null, ModSeq = ++_seq };

    public void Push(ChatMessageItem message) => this.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

    public void Reconnect()
    {
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)this.Session;
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
    }

    public MessageEntryViewModel Row(ChatMessageItem message)
        => this.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == message.MessageId);

    /// <summary>Waits for what a background load posts back to the test thread.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token).ConfigureAwait(true);
        }
    }

    public ValueTask DisposeAsync() => this.Workspace.DisposeAsync();
}
