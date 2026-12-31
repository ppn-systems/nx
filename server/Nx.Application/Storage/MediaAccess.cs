// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Authorizes reads of omnichannel media: a caller needs <c>omnichannel.conversation.read</c> and must be able to see a conversation that
/// references the object (as a message attachment or as the avatar of its contact). Fails closed.
/// </summary>
public sealed class MediaAccess
{
    private readonly IMediaObjectStore _media;
    private readonly IRoutingSettingsStore _routing;

    /// <summary>Initializes a new <see cref="MediaAccess"/>.</summary>
    public MediaAccess(IMediaObjectStore media, IRoutingSettingsStore routing)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(routing);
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

        IReadOnlyList<MediaReference> references = await _media
            .ListMediaReferencesAsync(context.OrganizationId, objectId.Value, ct)
            .ConfigureAwait(false);
        if (references.Count == 0)
        {
            return false;
        }

        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        // One settings read per channel account for this call only (local cache; never outlives the call).
        Dictionary<Guid, VisibilityMode> modes = [];
        for (int i = 0; i < references.Count; i++)
        {
            MediaReference reference = references[i];
            if (!modes.TryGetValue(reference.ChannelAccountId, out VisibilityMode mode))
            {
                RoutingSettings settings = await _routing
                    .GetSettingsAsync(context.OrganizationId, reference.ChannelAccountId, ct)
                    .ConfigureAwait(false);
                mode = settings.Visibility;
                modes[reference.ChannelAccountId] = mode;
            }

            if (VisibilityPolicy.CanSee(mode, false, reference.AssigneeMemberIds, context.MemberId.Value))
            {
                return true;
            }
        }

        return false;
    }
}
