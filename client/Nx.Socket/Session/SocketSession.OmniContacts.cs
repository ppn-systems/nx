// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
    public Task<GetOmniContactOutcome> GetOmniContactAsync(Guid contactId, CancellationToken ct = default)
        => this.RequestPooledAsync<GetContact, GetContactReply, GetOmniContactOutcome>(
            req => PopulateGetContact(req, contactId),
            static reply => new GetOmniContactOutcome(
                reply.Status,
                reply.Status == OpStatus.Ok && reply.Contact is not null ? CopyOmniContact(reply.Contact) : null),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> UpdateOmniContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default)
        => this.SendMutationAsync<UpdateContact>(req => PopulateUpdateContact(req, contactId, displayName, phone), ct);

    /// <inheritdoc />
    public IDisposable SubscribeOmniContactChanged(Action<OmniContactSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ContactChangedEvent>(pkt => callback(CopyOmniContact(pkt.Contact)));
    }

    internal static void PopulateGetContact(GetContact req, Guid contactId)
        => req.ContactId = contactId;

    internal static void PopulateUpdateContact(UpdateContact req, Guid contactId, string? displayName, string? phone)
    {
        req.ContactId = contactId;
        req.DisplayName = displayName ?? string.Empty;
        req.Phone = phone ?? string.Empty;
    }

    internal static OmniContactSnapshot CopyOmniContact(ContactWire w)
        => new(
            w.ContactId,
            w.DisplayName ?? string.Empty,
            w.ProviderDisplayName ?? string.Empty,
            w.Phone ?? string.Empty,
            w.AvatarObjectId,
            [.. w.ConversationIds ?? []],
            w.UpdatedAtUnixMs);
}
