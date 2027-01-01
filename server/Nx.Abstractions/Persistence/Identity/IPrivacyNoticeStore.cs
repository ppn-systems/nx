// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Organization-scoped, append-only persistence port for privacy-notice acknowledgements.</summary>
public interface IPrivacyNoticeStore
{
    /// <summary>Returns the member's highest acknowledged notice version, or <see langword="null"/> when none.</summary>
    Task<PrivacyAckRecord?> GetLatestAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Records an acknowledgement; returns <see langword="true"/> when a new row was inserted (the first timestamp is kept).</summary>
    Task<bool> AcknowledgeAsync(OrganizationId organizationId, MemberId memberId, int version, DateTimeOffset at, CancellationToken ct = default);
}
