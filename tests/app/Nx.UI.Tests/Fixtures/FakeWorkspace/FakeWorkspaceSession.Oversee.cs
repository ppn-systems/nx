// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    /// <summary>Grants or revokes the oversee permission on the fake account.</summary>
    public void SetOverseePermission(bool granted)
    {
        HashSet<string> nodes = ["chat.channel.join_public", "chat.channel.create_public", "chat.room.manage_members"];
        if (granted)
        {
            _ = nodes.Add("compliance.oversee.read");
        }

        this.Account = this.Account with { EffectivePermissions = nodes };
    }

    private FakeOversee? _overseeCalls;

    /// <inheritdoc />
    public IOverseeWorkspaceSession Oversee => _overseeCalls ??= new FakeOversee(this);

    private sealed class FakeOversee(FakeWorkspaceSession session) : IOverseeWorkspaceSession
    {
        /// <inheritdoc />
        public void Close()
        {
            // The seeded rooms stand for the server's: a listing opened again reads them again.
        }

        /// <inheritdoc />
        public Task<(OpStatus Status, bool HasMore, IReadOnlyList<ConversationRoomItem> Rooms)> ListRoomsAsync(
            Guid afterRoomId,
            int limit = 50,
            CancellationToken ct = default)
        {
            _ = ct;
            IReadOnlyList<ConversationRoomItem> rooms = [.. session._rooms.Values.Where(static r => r.IsOverseeReadOnly).Take(limit <= 0 ? 50 : limit)];
            return Task.FromResult((OpStatus.Ok, false, rooms));
        }

        /// <inheritdoc />
        public Task<(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)> ReadHistoryAsync(
            Guid roomId,
            long beforeRoomSeq,
            int limit = 50,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
