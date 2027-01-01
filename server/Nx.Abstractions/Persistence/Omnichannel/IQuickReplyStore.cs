// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.QuickReplies;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence for quick replies. Every operation is scoped by <see cref="OrganizationId"/>;
/// personal rows are only returned to their owner.
/// </summary>
public interface IQuickReplyStore
{
    /// <summary>Lists organization rows plus the caller's personal rows.</summary>
    Task<IReadOnlyList<QuickReplyRecord>> ListVisibleAsync(OrganizationId organizationId, MemberId caller, CancellationToken ct = default);

    /// <summary>Gets one quick reply, or <see langword="null"/>; personal rows of other members are returned (the service decides).</summary>
    Task<QuickReplyRecord?> GetAsync(OrganizationId organizationId, Guid quickReplyId, CancellationToken ct = default);

    /// <summary>
    /// Creates or updates a quick reply; enforces unique shortcut per scope and the scope limits. <paramref name="audit"/>
    /// is written in the same transaction, targeting the reply, unless an existing reply already had these values.
    /// Files the reply no longer holds are queued for deletion unless something else holds them. When a file of
    /// <paramref name="quickReply"/> was deleted or queued for deletion, nothing is stored and the status is
    /// <see cref="QuickReplyWriteStatus.AttachmentUnavailable"/>.
    /// </summary>
    Task<QuickReplyUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        QuickReplyRecord quickReply,
        MemberId by,
        int maxOrganization,
        int maxPersonal,
        DateTimeOffset now,
        AuditLogEntry? audit = null,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes a quick reply and queues its files that nothing else holds; <paramref name="audit"/> is written in the same
    /// transaction when a row was deleted.
    /// </summary>
    Task<bool> DeleteAsync(OrganizationId organizationId, Guid quickReplyId, AuditLogEntry? audit = null, CancellationToken ct = default);
}
