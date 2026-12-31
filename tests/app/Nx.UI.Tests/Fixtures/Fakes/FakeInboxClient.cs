// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>A filtered inbox whose answers are in the test's hands, with every request recorded.</summary>
internal sealed class FakeInboxClient : IInboxClient
{
    public event Action<ConversationRoomItem>? RowChanged;

    public List<(InboxFilter Filter, InboxKey? After)> Reads { get; } = [];

    public int TotalReads { get; private set; }

    /// <summary>What a read answers; by default an empty last page.</summary>
    public Func<InboxFilter, InboxKey?, InboxPage> Answer { get; set; } = static (_, _) => Page();

    public InboxTotals Totals { get; set; } = new(OpStatus.Ok, 0, 0, 0);

    /// <summary>Holds the next count until the test lets it go.</summary>
    public TaskCompletionSource? HoldTotals { get; set; }

    public void Change(ConversationRoomItem room) => this.RowChanged?.Invoke(room);

    /// <summary>Holds the next read until the test lets it go; the answer is the one set when it was asked.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public static InboxPage Page(params ConversationRoomItem[] rooms) => new(OpStatus.Ok, rooms, null);

    public static InboxPage Failed() => new(OpStatus.Unavailable, [], null);

    public async Task<InboxPage> LoadAsync(InboxFilter filter, InboxKey? after, CancellationToken ct = default)
    {
        this.Reads.Add((filter, after));
        InboxPage page = this.Answer(filter, after);
        if (this.Hold is { } hold)
        {
            this.Hold = null;
            await hold.Task.ConfigureAwait(true);
        }

        return page;
    }

    public async Task<InboxTotals> LoadTotalsAsync(CancellationToken ct = default)
    {
        this.TotalReads++;
        InboxTotals totals = this.Totals;
        if (this.HoldTotals is { } hold)
        {
            this.HoldTotals = null;
            await hold.Task.ConfigureAwait(true);
        }

        return totals;
    }
}
