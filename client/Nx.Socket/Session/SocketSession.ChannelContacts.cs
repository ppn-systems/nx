// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<GetChannelContactOutcome> GetChannelContactAsync(Guid contactId, CancellationToken ct = default)
        => this.RequestPooledAsync<GetContact, GetContactReply, GetChannelContactOutcome>(
            req => PopulateGetContact(req, contactId),
            static reply => new GetChannelContactOutcome(
                reply.Status,
                reply.Status == OpStatus.Ok && reply.Contact is not null ? CopyChannelContact(reply.Contact) : null),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateChannelContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default)
        => this.SendMutationAsync<UpdateContact>(req => PopulateUpdateContact(req, contactId, displayName, phone), ct);

    /// <inheritdoc />
    public Task<OpStatus> MergeChannelContactsAsync(Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
        => this.SendMutationAsync<MergeContacts>(req => PopulateMergeContacts(req, targetContactId, sourceContactIds), ct);

    /// <inheritdoc />
    public IDisposable SubscribeChannelContactChanged(Action<ChannelContactSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ContactChangedEvent>(pkt => callback(CopyChannelContact(pkt.Contact)));
    }

    internal static void PopulateGetContact(GetContact req, Guid contactId)
        => req.ContactId = contactId;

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
            w.ProviderDisplayName ?? string.Empty,
            w.Phone ?? string.Empty,
            w.AvatarObjectId,
            [.. w.ConversationIds ?? []],
            w.UpdatedAtUnixMs);
}
