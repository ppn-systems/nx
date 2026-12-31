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
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// The pages of one message search: a newer request replaces the one before, hits that left the member's view while a
/// request was out are dropped, and a further page follows the last hit the server returned.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class MessageSearchRun(int pageSize, Action<bool> searching)
{
    private CancellationTokenSource? _inFlight;

    // What left the member's view while the running request was out: its answer can predate that.
    private List<MessageRemoval>? _missed;

    /// <summary>Where a further page starts: after the last hit the server returned, shown or not.</summary>
    public MessageSearchCursor? Next { get; private set; }

    /// <summary>Records messages that left the member's view.</summary>
    public void Left(MessageRemoval removal) => _missed?.Add(removal);

    /// <summary>Drops the running request: nothing of its answer is shown.</summary>
    public void Cancel()
    {
        CancellationTokenSource? previous = _inFlight;
        _inFlight = null;
        _missed = null;
        previous?.Cancel();
        searching(false);
    }

    /// <summary>
    /// Asks for one page in place of any running request. <paramref name="show"/> gets the answer with the hits that may
    /// still be shown, and whether a further page may exist; it is not called for a request that was replaced.
    /// </summary>
    public async Task RunAsync(Func<CancellationToken, Task<MessageSearchPage>> ask, Action<MessageSearchPage, bool> show)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(show);
        this.Cancel();
        CancellationTokenSource cts = new();
        _inFlight = cts;
        List<MessageRemoval> missed = [];
        _missed = missed;
        searching(true);
        try
        {
            MessageSearchPage page = await ask(cts.Token).ConfigureAwait(true);
            if (!ReferenceEquals(_inFlight, cts))
            {
                return;
            }

            IReadOnlyList<ChatMessageItem> hits = page.Messages;
            if (page.Status == OpStatus.Ok)
            {
                this.Next = hits.Count > 0 ? new MessageSearchCursor(hits[^1].CreatedAtUtc, hits[^1].MessageId) : null;
            }

            ChatMessageItem[] kept = [.. hits.Where(hit => !missed.Exists(r => r.Covers(hit.RoomId, hit.MessageId, hit.RoomSeq)))];
            show(page with { Messages = kept }, hits.Count >= pageSize);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer request or cancelled.
        }
        finally
        {
            if (ReferenceEquals(_inFlight, cts))
            {
                _inFlight = null;
                _missed = null;
                searching(false);
            }

            cts.Dispose();
        }
    }
}
