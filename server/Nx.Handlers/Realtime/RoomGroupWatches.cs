// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

/// <summary>
/// The open <see cref="IRoomGroupWatch"/> instances. One organization lives on one node (D8), so every removal passes
/// through this process. The lock is never held across a send or a query.
/// </summary>
internal sealed class RoomGroupWatches
{
    // Under steady removals a settle stops rejoining and leaves the member out; the next room sync joins again.
    private const int MaxRejoins = 3;

    private readonly ConnectionGroupMembership _membership;
    private readonly Lock _gate = new();
    private readonly Dictionary<(OrganizationId, MemberId), List<Watch>> _open = [];

    public RoomGroupWatches(ConnectionGroupMembership membership) => _membership = membership;

    public IRoomGroupWatch Open(OrganizationId organizationId, MemberId memberId)
    {
        Watch watch = new(this, organizationId, memberId);
        lock (_gate)
        {
            if (!_open.TryGetValue((organizationId, memberId), out List<Watch>? watches))
            {
                watches = [];
                _open.Add((organizationId, memberId), watches);
            }

            watches.Add(watch);
        }

        return watch;
    }

    public void RecordRemoval(OrganizationId organizationId, MemberId memberId, RoomId roomId)
    {
        lock (_gate)
        {
            if (_open.TryGetValue((organizationId, memberId), out List<Watch>? watches))
            {
                for (int i = 0; i < watches.Count; i++)
                {
                    _ = watches[i].Removed.Add(roomId);
                }
            }
        }
    }

    private sealed class Watch(RoomGroupWatches owner, OrganizationId organizationId, MemberId memberId) : IRoomGroupWatch
    {
        // Guarded by the owner's gate.
        public HashSet<RoomId> Removed { get; } = [];

        public async Task SettleAsync(
            Func<CancellationToken, Task<IReadOnlyList<RoomId>>> readMemberRoomIds,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(readMemberRoomIds);

            for (int round = 0; ; round++)
            {
                RoomId[] removed = this.Take();
                if (removed.Length == 0)
                {
                    return;
                }

                // Leave before reading: an add that commits after the read joins after this, so it is not undone.
                await this.LeaveAsync(removed).ConfigureAwait(false);
                if (round == MaxRejoins)
                {
                    return;
                }

                HashSet<RoomId> current = [.. await readMemberRoomIds(ct).ConfigureAwait(false)];
                try
                {
                    for (int i = 0; i < removed.Length; i++)
                    {
                        if (current.Contains(removed[i]))
                        {
                            await owner._membership
                                .AddMemberToRoomGroupAsync(organizationId, memberId, removed[i], ct)
                                .ConfigureAwait(false);
                        }
                    }
                }
                catch
                {
                    // The list may be stale already, and no later round will correct what was added from it.
                    await this.LeaveAsync([.. removed, .. this.Take()]).ConfigureAwait(false);
                    throw;
                }
            }
        }

        // Not a removal of the membership: other watches must not record it.
        private async Task LeaveAsync(RoomId[] rooms)
        {
            for (int i = 0; i < rooms.Length; i++)
            {
                await owner._membership.LeaveRoomGroupAsync(organizationId, memberId, rooms[i]).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (owner._open.TryGetValue((organizationId, memberId), out List<Watch>? watches)
                    && watches.Remove(this)
                    && watches.Count == 0)
                {
                    _ = owner._open.Remove((organizationId, memberId));
                }
            }
        }

        private RoomId[] Take()
        {
            lock (owner._gate)
            {
                RoomId[] taken = [.. this.Removed];
                this.Removed.Clear();
                return taken;
            }
        }
    }
}
