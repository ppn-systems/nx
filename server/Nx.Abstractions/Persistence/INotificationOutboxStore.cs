// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Segregated persistence port for reading queued privacy-preserving notification outbox entries.
/// </summary>
public interface INotificationOutboxStore
{
    /// <summary>Lists pending privacy-preserving notification outbox rows strictly inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<NotificationOutboxEntry>> ListNotificationOutboxAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default);
}
