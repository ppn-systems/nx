// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Authorizes reads of omnichannel media: a caller needs <c>omnichannel.conversation.read</c> and must be able to see a conversation that
/// references the object (as a message attachment or as the avatar of its contact). Fails closed.
/// </summary>
public sealed class OmniMediaAccess
{
    private readonly IMediaObjectStore _media;
    private readonly IOmniRoutingStore? _routing;

    /// <summary>Initializes a new <see cref="OmniMediaAccess"/>.</summary>
    public OmniMediaAccess(IMediaObjectStore media, IOmniRoutingStore? routing = null)
    {
        ArgumentNullException.ThrowIfNull(media);
        _media = media;
        _routing = routing;
    }

    /// <summary>Finds a committed <c>ChatAttachment</c> or <c>OmniMedia</c> object of the caller's organization (null-uploader safe).</summary>
    public Task<StorageObjectRecord?> FindAsync(RequestContext context, StorageObjectId objectId, CancellationToken ct = default)
        => _media.GetMediaObjectAsync(context.OrganizationId, objectId.Value, ct);

    /// <summary>Returns whether the caller may read the object through an omnichannel conversation they can see.</summary>
    public async Task<bool> CanReadAsync(RequestContext context, StorageObjectId objectId, CancellationToken ct = default)
    {
        if (!context.Permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            return false;
        }

        IReadOnlyList<OmniMediaReference> references = await _media
            .ListMediaReferencesAsync(context.OrganizationId, objectId.Value, ct)
            .ConfigureAwait(false);
        bool canSeeAll = context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);
        for (int i = 0; i < references.Count; i++)
        {
            if (canSeeAll || _routing is null)
            {
                return true;
            }

            RoutingSettings settings = await _routing
                .GetSettingsAsync(context.OrganizationId, references[i].ChannelAccountId, ct)
                .ConfigureAwait(false);
            if (OmniVisibilityPolicy.CanSee(settings.Visibility, false, references[i].AssigneeMemberIds, context.MemberId.Value))
            {
                return true;
            }
        }

        return false;
    }
}
