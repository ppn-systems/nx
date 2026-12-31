// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>
/// Persistence port for omnichannel media storage objects and their references.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IMediaObjectStore
{
    /// <summary>
    /// Gets a committed <c>ChatAttachment</c> or <c>OmniMedia</c> storage object of the organization (any uploader, including none),
    /// or <see langword="null"/> when absent, uncommitted or of another purpose.
    /// </summary>
    Task<StorageObjectRecord?> GetMediaObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default);

    /// <summary>Inserts a committed <c>OmniMedia</c> storage object created by a satellite (no human uploader).</summary>
    Task InsertOmniMediaObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default);

    /// <summary>Gets the storage location of the attachment of the message behind an outbound job, or <see langword="null"/>.</summary>
    Task<OutboundAttachment?> GetOutboundAttachmentAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Lists the conversations that reference a media object as a message attachment or as the avatar of their contact.</summary>
    Task<IReadOnlyList<MediaReference>> ListMediaReferencesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default);
}
