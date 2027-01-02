// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeReactions? _reactionsCalls;

    /// <inheritdoc />
    public IReactionWorkspaceSession Reactions => _reactionsCalls ??= new FakeReactions(this);

    private sealed class FakeReactions(FakeWorkspaceSession session) : IReactionWorkspaceSession
    {
        /// <inheritdoc />
        public Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
            Guid roomId,
            Guid messageId,
            string emoji,
            CancellationToken ct = default)
        {
            _ = ct;
            if (!session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
            {
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].MessageId != messageId)
                {
                    continue;
                }

                List<ReactionSummaryItem> updated = [.. list[i].Reactions];
                int idx = updated.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
                if (idx >= 0)
                {
                    ReactionSummaryItem existing = updated[idx];
                    if (existing.ReactedByMe)
                    {
                        if (existing.Count <= 1)
                        {
                            updated.RemoveAt(idx);
                        }
                        else
                        {
                            updated[idx] = existing with { Count = existing.Count - 1, ReactedByMe = false };
                        }
                    }
                    else
                    {
                        updated[idx] = existing with { Count = existing.Count + 1, ReactedByMe = true };
                    }
                }
                else
                {
                    updated.Add(new ReactionSummaryItem(emoji, 1, true));
                }

                list[i] = list[i] with { Reactions = updated };
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, updated));
            }

            return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.NotFound, []));
        }
    }
}
