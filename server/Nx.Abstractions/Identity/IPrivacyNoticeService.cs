// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Abstractions.Identity;

/// <summary>Privacy-notice acknowledgement for the authenticated member (own row only).</summary>
public interface IPrivacyNoticeService
{
    /// <summary>Returns the caller's own latest acknowledgement, or <see langword="null"/> when never acknowledged.</summary>
    Task<(OpStatus Status, PrivacyAckRecord? Latest)> GetStatusAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Records the caller's acknowledgement of <paramref name="version"/>; only the current version is accepted.</summary>
    Task<OpStatus> AcknowledgeAsync(RequestContext context, int version, CancellationToken ct = default);
}
