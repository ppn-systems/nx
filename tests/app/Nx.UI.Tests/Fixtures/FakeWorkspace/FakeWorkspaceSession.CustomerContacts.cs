// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeCustomerContacts? _customerContactsCalls;

    /// <inheritdoc />
    public ICustomerContactWorkspaceSession CustomerContacts => _customerContactsCalls ??= new FakeCustomerContacts(this);

    private sealed class FakeCustomerContacts(FakeWorkspaceSession session) : ICustomerContactWorkspaceSession
    {
        /// <inheritdoc />
        public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
            Guid roomId,
            string customerName,
            string customerPhone,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
        {
            _ = ct;
            List<ConversationRoomItem> customers =
            [
                .. session._rooms.Values.Where(static r => r.Section == WorkspaceSection.Omnichannel && !r.IsGroup && r.ChannelContactId != Guid.Empty),
            ];
            string phone = customers.Find(r => r.ChannelContactId == contactId)?.CustomerHandle ?? string.Empty;
            return Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>(
            [
                .. customers
                    .Where(r => r.ChannelContactId != contactId && phone.Length > 0 && r.CustomerHandle == phone)
                    .OrderByDescending(static r => r.LastActivityAtUtc)
                    .DistinctBy(static r => r.ChannelContactId)
                    .Select(static r => new PhoneDuplicateItem(r.ChannelContactId, r.Title, r.RoomId, r.ChannelAccountId, r.ExternalChannel!.Value)),
            ]);
        }

        /// <inheritdoc />
        public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<(OpStatus Status, string Phone)> LoadCustomerPhoneAsync(Guid roomId, CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(
                session._rooms.TryGetValue(roomId, out ConversationRoomItem? room)
                    ? (OpStatus.Ok, room.CustomerHandle)
                    : (OpStatus.NotFound, string.Empty));
        }
    }
}
