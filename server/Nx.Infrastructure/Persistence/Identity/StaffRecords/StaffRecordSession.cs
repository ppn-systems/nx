// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Identity.Members;

namespace Nx.Infrastructure.Persistence.Identity.StaffRecords;

/// <summary>
/// The tenant session of the staff record stores and what a database error of theirs means. A <see cref="PostgresException"/> of their statements
/// quotes row values, so only its SQLSTATE leaves here.
/// </summary>
internal static class StaffRecordSession
{
    // A code, account or year that is taken, or a manager that is not there.
    public static OpStatus? TakenOrMissing(PostgresException ex)
        => ex.SqlState switch
        {
            PostgresErrorCodes.UniqueViolation => OpStatus.Conflict,
            PostgresErrorCodes.ForeignKeyViolation => OpStatus.NotFound,
            _ => null,
        };

    // The e-mail of a new account is somebody else's.
    public static OpStatus? TakenEmail(PostgresException ex)
        => PostgresMemberCredentialStore.IsTakenEmail(ex) ? OpStatus.Conflict : null;

    // onError says what a database error means to this caller; null, or no function, is a failure.
    // deferred: the work sends the first command itself, together with the tenant pin.
    public static async Task<T> RunAsync<T>(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        Func<OrganizationDbSession, Task<T>> work,
        CancellationToken ct,
        Func<PostgresException, T?>? onError = null,
        bool deferred = false)
    {
        try
        {
            OrganizationDbSession db = deferred
                ? await OrganizationDbSession.OpenDeferredAsync(dataSource, organizationId, ct).ConfigureAwait(false)
                : await OrganizationDbSession.OpenAsync(dataSource, organizationId, ct).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                return await work(db).ConfigureAwait(false);
            }
        }
        catch (PostgresException ex)
        {
            if (onError is not null && onError(ex) is { } answer)
            {
                return answer;
            }

            throw new InvalidOperationException($"A staff record statement failed with SQLSTATE {ex.SqlState}.");
        }
    }

    // For work that always answers a status; the function can then say nothing and mean it.
    public static async Task<OpStatus> RunStatusAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        Func<OrganizationDbSession, Task<OpStatus>> work,
        CancellationToken ct,
        Func<PostgresException, OpStatus?> onError)
    {
        OpStatus? status = await RunAsync<OpStatus?>(
            dataSource,
            organizationId,
            async db => await work(db).ConfigureAwait(false),
            ct,
            onError).ConfigureAwait(false);
        return status!.Value;
    }
}
