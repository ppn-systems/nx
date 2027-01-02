// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Contacts;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>Customer contacts.</summary>
internal sealed class ChannelContactSocketClient : IChannelContactSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelContactSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<GetChannelContactOutcome> GetChannelContactAsync(Guid contactId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetContact, GetContactReply, GetChannelContactOutcome>(
            req => PopulateGetContact(req, contactId),
            static reply => new GetChannelContactOutcome(
                reply.Status,
                reply.Status == OpStatus.Ok && reply.Contact is not null ? CopyChannelContact(reply.Contact) : null),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<ListPhoneDuplicatesOutcome> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListPhoneDuplicates, ListPhoneDuplicatesReply, ListPhoneDuplicatesOutcome>(
            req => PopulateListPhoneDuplicates(req, contactId),
            static reply => new ListPhoneDuplicatesOutcome(
                reply.Status,
                reply.Status == OpStatus.Ok ? CopyPhoneDuplicates(reply.Duplicates) : []),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public Task<OpStatus> UpdateChannelContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default)
        => _channel.SendMutationAsync<UpdateContact>(req => PopulateUpdateContact(req, contactId, displayName, phone), ct);

    /// <inheritdoc />
    public Task<OpStatus> MergeChannelContactsAsync(Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
        => _channel.SendMutationAsync<MergeContacts>(req => PopulateMergeContacts(req, targetContactId, sourceContactIds), ct);

    /// <inheritdoc />
    public IDisposable SubscribeChannelContactChanged(Action<ChannelContactSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ContactChangedEvent>(pkt => callback(CopyChannelContact(pkt.Contact)));
    }

    internal static void PopulateGetContact(GetContact req, Guid contactId)
        => req.ContactId = contactId;

    internal static void PopulateListPhoneDuplicates(ListPhoneDuplicates req, Guid contactId)
        => req.ContactId = contactId;

    internal static PhoneDuplicateSnapshot[] CopyPhoneDuplicates(PhoneDuplicateWire[]? duplicates)
        => [.. (duplicates ?? []).Select(static d => new PhoneDuplicateSnapshot(
            d.ContactId,
            d.DisplayName ?? string.Empty,
            d.ConversationId,
            d.ChannelAccountId,
            d.ChannelKind))];

    internal static void PopulateUpdateContact(UpdateContact req, Guid contactId, string? displayName, string? phone)
    {
        req.ContactId = contactId;
        req.DisplayName = displayName ?? string.Empty;
        req.Phone = phone ?? string.Empty;
    }

    internal static void PopulateMergeContacts(MergeContacts req, Guid target, IReadOnlyList<Guid>? sources)
    {
        req.TargetContactId = target;
        req.SourceContactIds = sources is null ? [] : [.. sources];
    }

    internal static ChannelContactSnapshot CopyChannelContact(ContactWire w)
        => new(
            w.ContactId,
            w.DisplayName ?? string.Empty,
            w.Phone ?? string.Empty);
}
