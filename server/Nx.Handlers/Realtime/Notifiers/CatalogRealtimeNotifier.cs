// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Contracts.Omnichannel.Tags.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class CatalogRealtimeNotifier : ICatalogRealtimeNotifier
{
    private readonly RealtimeSender _sender;

    public CatalogRealtimeNotifier(RealtimeSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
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

        await _sender
            .ToMemberAsync<QuickRepliesChangedEvent, QuickReplyScope>(
                RealtimeOperation.QuickRepliesChanged,
                organizationId,
                owner,
                static () => PacketFactory<QuickRepliesChangedEvent>.Acquire(),
                scope,
                static (packet, value) => packet.Scope = value,
                null,
                ct)
            .ConfigureAwait(false);
    }
}
