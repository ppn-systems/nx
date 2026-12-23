// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Contracts.Omnichannel.Tags.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class CatalogRealtimeNotifier : ICatalogRealtimeNotifier
{
    private readonly OmnichannelSender _sender;
    private readonly ConnectionRegistry _registry;
    private readonly RealtimeFailureLog _failures;

    public CatalogRealtimeNotifier(OmnichannelSender sender, ConnectionRegistry registry, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(failures);
        _sender = sender;
        _registry = registry;
        _failures = failures;
    }

    public async Task PublishTagsChangedAsync(
        OrganizationId organizationId,
        IReadOnlyList<TagRecord> tags,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tags);

        await _sender.ToReadersAsync<TagsChangedEvent, IReadOnlyList<TagRecord>>(
            RealtimeOperation.TagsChanged,
            organizationId,
            static () => PacketFactory<TagsChangedEvent>.Acquire(),
            tags,
            static (packet, catalog) => packet.Tags = OmnichannelWireMapper.ToWire(catalog),
            ct).ConfigureAwait(false);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListQuickReplies.")]
    public async Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default)
    {
        if (scope == QuickReplyScope.Organization)
        {
            await _sender
                .ToReadersAsync<QuickRepliesChangedEvent, QuickReplyScope>(
                    RealtimeOperation.QuickRepliesChanged,
                    organizationId,
                    static () => PacketFactory<QuickRepliesChangedEvent>.Acquire(),
                    scope,
                    static (packet, value) => packet.Scope = value,
                    ct)
                .ConfigureAwait(false);
            return;
        }

        // Personal quick replies may contain private snippets: only the owner's own connections hear about them.
        if (ownerMemberId is not { } owner)
        {
            return;
        }

        try
        {
            using PacketScope<QuickRepliesChangedEvent> lease = PacketFactory<QuickRepliesChangedEvent>.Acquire();
            lease.Value.Scope = scope;
            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, owner);
            for (int i = 0; i < connections.Count; i++)
            {
                if (connections[i].IsDisposed)
                {
                    continue;
                }

                try
                {
                    await connections[i].SendAsync(lease.Value, true, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    _failures.Report(RealtimeOperation.QuickRepliesChanged, organizationId, ex);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.QuickRepliesChanged, organizationId, ex);
        }
    }
}
