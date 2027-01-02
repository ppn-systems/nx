// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Tests.Timeline;

/// <summary>
/// An internal room of 450 messages answered as the server answers: the newest 200 first, then pages below a
/// sequence with a flag that older ones exist. The sequences have holes, as real ones do.
/// </summary>
internal sealed class FakeHistoryServer
{
    public const int Count = 450;

    public static readonly Guid Room = Guid.Parse("01930000-0000-7000-8000-00000000d479");
    public static readonly Guid OtherRoom = Guid.Parse("01930000-0000-7000-8000-00000000d480");

    public FakeHistoryServer(
        ConversationKind kind = ConversationKind.Direct,
        bool oversee = false,
        int count = Count,
        Func<ConversationRoomItem, ConversationRoomItem>? shape = null)
    {
        this.All = [.. Enumerable.Range(0, count).Select(static i => Message(Room, i))];
        this.Session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem open = RoomItem(Room, kind) with { IsOverseeReadOnly = oversee, LastSeq = 3L * count, LastReadSeq = 3L * count };
        IReadOnlyList<ConversationRoomItem> rooms = [shape?.Invoke(open) ?? open, RoomItem(OtherRoom, kind)];
        _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = this.Session.LoadMessagesAsync(Room, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. this.All.TakeLast(200)]));
        _ = this.Session.LoadMessagesAsync(OtherRoom, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(OtherRoom, 7)]));
        _ = this.Session.SyncedChanges(Arg.Any<Guid>()).Returns([]);
        _ = this.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = this.Session.Search.LoadRoomHistoryAsync(default, default, default, default)
            .ReturnsForAnyArgs(call => this.Answer((Guid)call[0], (long)call[1], (int)call[2]));
        _ = this.Session.Search.LoadRoomHistoryAroundAsync(default, default, default, default)
            .ReturnsForAnyArgs(call => this.AnswerAround((Guid)call[0], (Guid)call[1], (int)call[2]));
    }

    /// <summary>The messages asked around, in order.</summary>
    public List<Guid> AskedAround { get; } = [];

    /// <summary>Answers the next request around a message instead of the rows.</summary>
    public Queue<Task<RoomHistoryPage>> NextAround { get; } = new();

    public Task<RoomHistoryPage> AnswerAround(Guid roomId, Guid messageId, int limit)
    {
        this.AskedAround.Add(messageId);
        return this.NextAround.Count > 0 ? this.NextAround.Dequeue() : Task.FromResult(this.Around(roomId, messageId, limit));
    }

    /// <summary>The page the server answers around a message.</summary>
    public RoomHistoryPage Around(Guid roomId, Guid messageId, int limit = 40)
    {
        ChatMessageItem? target = roomId == Room ? this.All.Find(m => m.MessageId == messageId) : null;
        if (target is null)
        {
            return new RoomHistoryPage(OpStatus.Ok, false, []);
        }

        long before = target.RoomSeq + (limit / 2);
        List<ChatMessageItem> older = this.All.FindAll(m => m.RoomSeq < before);
        return new RoomHistoryPage(OpStatus.Ok, older.Count > limit, [.. older.TakeLast(limit)]) { BeforeRoomSeq = before };
    }

    public IWorkspaceSession Session { get; }

    public List<ChatMessageItem> All { get; }

    public FakeTimeProvider Time { get; } = new();

    /// <summary>The sequences asked below, in order.</summary>
    public List<long> Asked { get; } = [];

    /// <summary>Answers the next request instead of the rows.</summary>
    public Queue<Task<RoomHistoryPage>> Next { get; } = new();

    public static ChatMessageItem Message(Guid roomId, int index) => new()
    {
        MessageId = Guid.Parse($"01930000-0000-7000-8000-{roomId.ToByteArray()[15]:x2}{index:x10}"),
        RoomId = roomId,
        RoomSeq = 3L * (index + 1),
        SenderId = Guid.Parse("01930000-0000-7000-8000-00000000d481"),
        SenderName = "Anna",
        Body = "m" + index,
        CreatedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(index),
    };

    public static ConversationRoomItem RoomItem(Guid roomId, ConversationKind kind) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = kind,
        Title = "Team",
        LastSeq = 3L * Count,
        LastReadSeq = 3L * Count,
    };

    public Task<RoomHistoryPage> Answer(Guid roomId, long before, int limit)
    {
        this.Asked.Add(before);
        if (this.Next.Count > 0)
        {
            return this.Next.Dequeue();
        }

        List<ChatMessageItem> older = roomId == Room ? this.All.FindAll(m => m.RoomSeq < before) : [];
        return Task.FromResult(new RoomHistoryPage(OpStatus.Ok, older.Count > limit, [.. older.TakeLast(limit)]));
    }

    public async Task<WorkspaceViewModel> OpenAsync()
    {
        WorkspaceViewModel vm = new(this.Session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), this.Time, static () => { });
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(Room).ConfigureAwait(true);
        return vm;
    }

    public static Guid[] Rows(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.MessageId)];

    public Guid[] Ids(int from, int to) => [.. this.All.Skip(from).Take(to - from).Select(static m => m.MessageId)];

    public static async Task ScrollToStartAsync(WorkspaceViewModel vm)
    {
        for (int i = 0; i < 12; i++)
        {
            await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Finds the message of <paramref name="index"/> by search and jumps to it; the result completes when it is shown.</summary>
    public async Task<Task> JumpAsync(WorkspaceViewModel vm, int index)
    {
        _ = this.Session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [this.All[index]])));
        vm.MessageTimeline.InChatSearch.Query = "older";
        await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        TaskCompletionSource shown = new();
        vm.MessageTimeline.ScrollToEntryRequested += _ => shown.TrySetResult();
        vm.MessageTimeline.InChatSearch.Results[0].JumpCommand.Execute(null);
        return shown.Task;
    }
}
