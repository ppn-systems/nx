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
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomInChatSearchViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d4a1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public List<(Guid RoomId, Guid MessageId, long RoomSeq)> Jumped { get; } = [];

        public bool HighlightResult { get; set; } = true;

        public RoomInChatSearchViewModel Vm { get; }

        public Harness(bool withRoom = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
                this.Context.ActiveRoom = new ConversationRoomItem
                {
                    RoomId = s_roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
            }

            MessageJumpCoordinator jump = new(
                this.Context,
                _ => Task.CompletedTask,
                id =>
                {
                    this.Jumped.Add((this.Context.ActiveRoomId, id, 0));
                    return this.HighlightResult;
                },
                (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
            this.Vm = new RoomInChatSearchViewModel(this.Session, new LocalizationService(), new FakeTimeProvider(s_now), this.Context, jump, () => []);
        }
    }

    private static ChatMessageItem Hit(string body, long roomSeq = 1, Guid? roomId = null, DateTimeOffset? at = null)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId ?? s_roomId,
            RoomSeq = roomSeq,
            SenderId = Guid.CreateVersion7(),
            SenderName = "An",
            Body = body,
            CreatedAtUtc = at ?? s_now.AddSeconds(-5),
        };

    private static void Returns(Harness h, Guid roomId, string query, params ChatMessageItem[] hits)
        => _ = h.Session.SearchRoomMessagesAsync(roomId, query, null, null, null, Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, hits)));

    [Fact]
    public async Task Execute_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        h.Vm.Query = "abc";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task Execute_SearchesTheActiveRoomAndMapsHits()
    {
        Harness h = new();
        ChatMessageItem hit = Hit("xin chào", roomSeq: 42);
        Returns(h, s_roomId, "chào", hit);
        h.Vm.Query = "chào";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        RoomSearchHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal(hit.MessageId, row.MessageId);
        Assert.Equal(s_roomId, row.RoomId);
        Assert.Equal(42L, row.RoomSeq);
        Assert.Equal("An", row.SenderName);
        Assert.Equal("xin chào", row.Snippet);
        Assert.False(string.IsNullOrEmpty(row.TimestampText));
    }

    [Fact]
    public async Task Execute_QueryShorterThanTwoCharacters_DoesNotSearch()
    {
        Harness h = new();
        h.Vm.Query = " a ";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default).ConfigureAwait(true);
        Assert.True(h.Vm.ShowHint);
    }

    [Fact]
    public async Task Execute_QueryOver200Characters_IsCutBeforeSending()
    {
        Harness h = new();
        Returns(h, s_roomId, new string('a', 200));
        h.Vm.Query = new string('a', 250);

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SearchRoomMessagesAsync(s_roomId, new string('a', 200), null, null, null, RoomInChatSearchViewModel.PageSize, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(h.Vm.HasNoResults);
    }

    [Fact]
    public async Task Execute_AlwaysSearchesTheActiveRoom_NeverTheEmptyRoomId()
    {
        Harness h = new();
        Returns(h, s_roomId, "xx", Hit("xx"));
        h.Vm.Query = "xx";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SearchRoomMessagesAsync(s_roomId, "xx", null, null, null, RoomInChatSearchViewModel.PageSize, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await h.Session.DidNotReceive().SearchRoomMessagesAsync(Guid.Empty, Arg.Any<string>(), null, null, null, Arg.Any<int>(), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(s_roomId, Assert.Single(h.Vm.Results).RoomId);
    }

    [Fact]
    public async Task Execute_WithNoActiveRoom_DoesNotSearch()
    {
        Harness h = new(withRoom: false);
        h.Vm.Query = "xx";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task LoadMore_PassesTheLastHitAsCursor_AndHidesButtonOnShortPage()
    {
        Harness h = new();
        ChatMessageItem[] first = [.. Enumerable.Range(0, RoomInChatSearchViewModel.PageSize).Select(i => Hit($"m{i}", roomSeq: 100 - i, at: s_now.AddMinutes(-i)))];
        Returns(h, s_roomId, "mm", first);
        h.Vm.Query = "mm";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(h.Vm.CanLoadMore);

        ChatMessageItem last = first[^1];
        ChatMessageItem tail = Hit("tail", roomSeq: 1, at: s_now.AddHours(-1));
        MessageSearchCursor expected = new(last.CreatedAtUtc, last.MessageId);
        _ = h.Session.SearchRoomMessagesAsync(s_roomId, "mm", null, null, null, Arg.Any<int>(), expected, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [tail])));

        await h.Vm.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(RoomInChatSearchViewModel.PageSize + 1, h.Vm.Results.Count);
        Assert.Equal(tail.MessageId, h.Vm.Results[^1].MessageId);
        Assert.False(h.Vm.CanLoadMore);
    }

    [Fact]
    public async Task Execute_StaleResponse_DoesNotOverwriteNewerSearch()
    {
        Harness h = new();
        TaskCompletionSource<MessageSearchPage> slow = new();
        _ = h.Session.SearchRoomMessagesAsync(s_roomId, "old", null, null, null, Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(slow.Task);
        Returns(h, s_roomId, "new", Hit("new hit"));
        h.Vm.Query = "old";
        Task first = h.Vm.ExecuteCommand.ExecuteAsync(null);
        h.Vm.Query = "new";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        slow.SetResult(new MessageSearchPage(OpStatus.Ok, [Hit("old hit")]));
        await first.ConfigureAwait(true);

        RoomSearchHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal("new hit", row.Snippet);
        Assert.False(h.Vm.IsSearching);
    }

    [Fact]
    public async Task Hit_Jump_InvokesCoordinatorWithRoomMessageAndSeq()
    {
        Harness h = new();
        ChatMessageItem hit = Hit("xx", roomSeq: 7);
        Returns(h, s_roomId, "xx", hit);
        h.Vm.Query = "xx";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);

        Assert.Equal([(s_roomId, hit.MessageId, 0L)], h.Jumped);
        Assert.Equal(string.Empty, h.Vm.Notice);
    }

    [Fact]
    public async Task Hit_Jump_WhenMessageIsGone_ShowsUnavailableNotice()
    {
        Harness h = new() { HighlightResult = false };
        Returns(h, s_roomId, "xx", Hit("xx", roomSeq: 7));
        h.Vm.Query = "xx";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);

        Assert.Equal(new LocalizationService().Get("SearchMessageUnavailable"), h.Vm.Notice);
    }

    [Fact]
    public async Task Reset_ClearsResultsAndQuery()
    {
        Harness h = new();
        Returns(h, s_roomId, "xx", Hit("xx"));
        h.Vm.Query = "xx";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.Reset();

        Assert.Empty(h.Vm.Results);
        Assert.Equal(string.Empty, h.Vm.Query);
    }
}
