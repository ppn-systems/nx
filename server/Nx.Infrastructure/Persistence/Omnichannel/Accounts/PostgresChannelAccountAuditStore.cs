// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelAccountAuditStore"/>: one audit row per call, written through
/// <see cref="OrganizationDbSession"/> so the tenant is set and row-level security is forced.
/// </summary>
public sealed class PostgresChannelAccountAuditStore : IChannelAccountAuditStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelAccountAuditStore"/>.</summary>
    public PostgresChannelAccountAuditStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task RecordChannelAccountEventAsync(
        OrganizationId organizationId,
        MemberId? actorMemberId,
        AuditAction action,
        Guid channelAccountId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        if (action is not (AuditAction.ChannelAccountConnected
            or AuditAction.ChannelAccountDisconnected
            or AuditAction.ChannelAccountRelogin
            or AuditAction.ChannelAccountTokenUpdated))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "Only channel account lifecycle actions may be recorded here.");
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            AuditLogEntry entry = AuditLogEntry.Create(
                organizationId,
                actorMemberId,
                action,
                nowUtc,
                detailJson: string.Concat("{\"channelAccountId\":\"", channelAccountId.ToString("D"), "\"}"),
                targetKind: AuditTargetKind.ChannelAccount,
                targetId: channelAccountId);
            await AuditLogWriter.InsertAuditLogAsync(session, organizationId, entry, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }
}
