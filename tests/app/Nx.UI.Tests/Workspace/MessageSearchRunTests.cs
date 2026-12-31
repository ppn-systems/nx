// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.State;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>The rules both message searches take from the run they share.</summary>
public sealed class MessageSearchRunTests
{
    private const int PageSize = 2;

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f001");

    private readonly List<bool> _searching = [];
    private readonly List<(MessageSearchPage Page, bool More)> _shown = [];
    private readonly MessageSearchRun _run;

    public MessageSearchRunTests() => _run = new MessageSearchRun(PageSize, _searching.Add);

    [Fact]
    public async Task LateAnswerOfAnOlderRequest_IsDropped()
    {
        TaskCompletionSource<MessageSearchPage> older = new();
        TaskCompletionSource<MessageSearchPage> newer = new();
        CancellationToken olderToken = default;
        Task first = this.RunAsync(ct =>
        {
            olderToken = ct;
            return older.Task;
        });
        Task second = this.RunAsync(_ => newer.Task);

        Assert.True(olderToken.IsCancellationRequested);
        older.SetResult(Page(Hit(1)));
        await first.ConfigureAwait(true);

        // Still the newer one's turn: nothing shown, and still searching.
        Assert.Empty(_shown);
        Assert.Null(_run.Next);
        Assert.True(_searching[^1]);

        newer.SetResult(Page(Hit(2)));
        await second.ConfigureAwait(true);

        Assert.Equal([2L], Assert.Single(_shown).Page.Messages.Select(static m => m.RoomSeq));
        Assert.False(_searching[^1]);
    }

    [Fact]
    public async Task Cancelled_ShowsNothing_AlsoWhenTheAnswerStillArrives()
    {
        TaskCompletionSource<MessageSearchPage> answer = new();
        Task run = this.RunAsync(_ => answer.Task);

        _run.Cancel();
        Assert.False(_searching[^1]);
        answer.SetResult(Page(Hit(1)));
        await run.ConfigureAwait(true);

        Assert.Empty(_shown);
    }

    [Fact]
    public async Task MessageThatLeftWhileTheRequestWasOut_IsNotShown_AndTheNextPageStillFollowsIt()
    {
        TaskCompletionSource<MessageSearchPage> answer = new();
        ChatMessageItem stays = Hit(5);
        ChatMessageItem recalled = Hit(4);
        Task run = this.RunAsync(_ => answer.Task);

        _run.Left(new MessageRemoval(Guid.Empty, new HashSet<Guid> { recalled.MessageId }));
        answer.SetResult(Page(stays, recalled));
        await run.ConfigureAwait(true);

        (MessageSearchPage page, bool more) = Assert.Single(_shown);
        Assert.Equal([stays.MessageId], page.Messages.Select(static m => m.MessageId));
        Assert.True(more);
        Assert.Equal(new MessageSearchCursor(recalled.CreatedAtUtc, recalled.MessageId), _run.Next);
    }

    [Fact]
    public async Task FailedRequest_KeepsWhereTheNextPageStarts()
    {
        ChatMessageItem last = Hit(4);
        await this.RunAsync(_ => Task.FromResult(Page(Hit(5), last))).ConfigureAwait(true);

        await this.RunAsync(_ => Task.FromResult(new MessageSearchPage(OpStatus.Fault, []))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, _shown[^1].Page.Status);
        Assert.False(_shown[^1].More);
        Assert.Equal(new MessageSearchCursor(last.CreatedAtUtc, last.MessageId), _run.Next);
    }

    private static MessageSearchPage Page(params ChatMessageItem[] hits) => new(OpStatus.Ok, hits);

    private static ChatMessageItem Hit(long seq) => new()
    {
        MessageId = Guid.CreateVersion7(),
        RoomId = s_room,
        RoomSeq = seq,
        CreatedAtUtc = new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero).AddSeconds(seq),
        SenderId = s_room,
        SenderName = "Mai",
    };

    private Task RunAsync(Func<CancellationToken, Task<MessageSearchPage>> ask)
        => _run.RunAsync(ask, (page, more) => _shown.Add((page, more)));
}
