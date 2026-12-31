// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Fixtures.Scenes;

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

    public static readonly Guid ThirdRoomId = Guid.Parse("01930000-0000-7000-8000-00000000f617");

    private readonly FakeTimeProvider _time;

    private PictureScene(FakeTimeProvider time, PictureBudget? pictures, IUIDispatcher? ui = null)
    {
        _time = time;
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
        List<ConversationRoomItem> rooms = [room, room with { RoomId = OtherRoomId, Title = "khác", LastActivityAtUtc = Now.AddMinutes(-5) }];
        if (pictures is not null)
        {
            rooms.Add(room with { RoomId = ThirdRoomId, Title = "nữa", LastActivityAtUtc = Now.AddMinutes(-10) });
        }
        IWorkspaceSession session = this.Session;
        _ = session.Account.Returns(TestAccounts.Descriptor(Guid.Parse("01930000-0000-7000-8000-000000000002")));
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(call.Arg<Guid>() == RoomId ? [.. this.Page] : [.. this.Elsewhere.GetValueOrDefault(call.Arg<Guid>()) ?? []]));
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
            .Returns(async call =>
            {
                await this.DiskReady.ConfigureAwait(false);
                return this.Read(call.Arg<Guid>());
            });
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _requested.Enqueue(call.Arg<Guid>());
            return this.Download(call.Arg<Guid>());
        });

        this.Workspace = new WorkspaceViewModel(
            session,
            ui ?? new SingleThreadUIDispatcher(),
            this.Loc,
            this.Picker,
            time,
            clipboardImageWriter: bytes =>
            {
                this.Copied.Add(bytes);
                return Task.CompletedTask;
            },
            pictures: pictures);
    }

    private readonly ConcurrentQueue<Guid> _requested = new();
    private readonly ConcurrentQueue<(Guid ObjectId, WeakReference<byte[]> Bytes)> _read = new();

    // Each read is a new array, as from a disk, so that a test can see which of them are still held.
    private byte[]? Read(Guid objectId)
    {
        if (!this.Cached.TryGetValue(objectId, out byte[]? stored))
        {
            return null;
        }

        byte[] bytes = [.. stored];
        _read.Enqueue((objectId, new WeakReference<byte[]>(bytes)));
        return bytes;
    }

    /// <summary>Completes when the disk may answer.</summary>
    public Task DiskReady { get; set; } = Task.CompletedTask;

    /// <summary>The pages of the other rooms.</summary>
    public Dictionary<Guid, List<ChatMessageItem>> Elsewhere { get; } = [];

    public int DiskReadsOf(ChatMessageItem message) => _read.Count(r => r.ObjectId == message.Attachment!.ObjectId);

    /// <summary>The bytes read from the disk cache that something still holds, after a collection.</summary>
    public long HeldBytesOf(params ChatMessageItem[] messages)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long held = 0;
        foreach ((Guid objectId, WeakReference<byte[]> read) in _read)
        {
            if (messages.Any(m => m.Attachment!.ObjectId == objectId) && read.TryGetTarget(out byte[]? bytes))
            {
                held += bytes.Length;
            }
        }

        return held;
    }

    /// <summary>A picture on this device: a PNG header of the given size, padded to <paramref name="length"/> bytes.</summary>
    public ChatMessageItem Stored(long seq, Guid roomId, int length = 1000, int width = 40, int height = 30)
    {
        ChatMessageItem message = Message(seq, Picture()) with { RoomId = roomId };
        byte[] bytes = new byte[length];
        ReadOnlySpan<byte> magic = [0x89, 0x50, 0x4E, 0x47];
        magic.CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        this.Cached[message.Attachment!.ObjectId] = bytes;
        if (roomId == RoomId)
        {
            this.Page.Add(message);
            _seq = Math.Max(_seq, seq);
        }
        else if (this.Elsewhere.TryGetValue(roomId, out List<ChatMessageItem>? page))
        {
            page.Add(message);
        }
        else
        {
            this.Elsewhere[roomId] = [message];
        }

        return message;
    }

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Workspace { get; }

    public LocalizationService Loc { get; } = new();

    public FakeFilePickerService Picker { get; } = new();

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
        PictureScene scene = new(time, pictures: null);
        scene.Page.AddRange(page);
        scene._seq = page.Length == 0 ? 0 : page.Max(static m => m.RoomSeq);
        scene.Workspace.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = autoPreload });
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(RoomId, scene.Workspace.Room.ActiveRoomId);
        return scene;
    }

    /// <summary>
    /// A third room, a limit on the picture bytes and the details panel closed. <paramref name="fill"/> stores the
    /// pictures before the first room is opened.
    /// </summary>
    public static async Task<PictureScene> OpenLimitedAsync(PictureBudget pictures, Action<PictureScene> fill, IUIDispatcher? ui = null)
    {
        PictureScene scene = new(new FakeTimeProvider(Now), pictures, ui);
        fill(scene);
        scene.Workspace.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = true });
        scene.Workspace.Navigation.IsDetailsPaneOpen = false;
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

    /// <summary>The picture ids the open viewer holds.</summary>
    public IReadOnlyList<Guid> Viewed => [.. this.Workspace.MessageTimeline.PhotoViewer.AllPhotos.Select(static p => p.MessageId)];

    /// <summary>The recalled version of a message, as the mappers build it: no text and no file.</summary>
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
    public static async Task UntilAsync(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string? what = null)
    {
        for (long start = Environment.TickCount64; !condition(); await Task.Delay(5).ConfigureAwait(true))
        {
            Assert.True(Environment.TickCount64 - start < 30_000, $"Not within 30 s: {what}");
        }
    }

    /// <summary>
    /// <see cref="UntilAsync"/> while the clock moves on: pictures after the first are shown together when a short
    /// wait of the workspace ends.
    /// </summary>
    public Task ArrivedAsync(Func<bool> condition)
        => UntilAsync(() =>
        {
            if (condition())
            {
                return true;
            }

            _time.Advance(TimeSpan.FromMilliseconds(100));
            return false;
        });

    public ValueTask DisposeAsync() => this.Workspace.DisposeAsync();
}
