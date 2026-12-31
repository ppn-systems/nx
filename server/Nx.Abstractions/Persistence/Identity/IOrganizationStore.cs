// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Sessions;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Outcome of <see cref="IOrganizationStore.SetSignInRulesAsync"/>.</summary>
public enum SignInRulesWrite
{
    /// <summary>The rules are stored, or already were these.</summary>
    Saved,

    /// <summary>The rules changed since the caller read them.</summary>
    Stale,

    /// <summary>The organization does not exist.</summary>
    NotFound,
}

/// <summary>
/// Segregated persistence port for organization tenant lookup and registration.
/// </summary>
public interface IOrganizationStore
{
    /// <summary>Gets an organization by identifier.</summary>
    Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Gets an organization by unique lowercase slug.</summary>
    Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default);

    /// <summary>
    /// Creates or updates an organization tenant record. A record whose slug another organization holds is not written,
    /// so a caller that creates by slug reads the slug back to learn which record it got.
    /// </summary>
    Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default);

    /// <summary>
    /// Reads the device session, its organization, its member and the member's role assignments and catalog in one
    /// tenant-scoped read-only transaction. Returns <see langword="null"/> when the session row does not exist inside
    /// <paramref name="organizationId"/> (fail-closed: a session id of another organization yields <see langword="null"/>).
    /// </summary>
    Task<SessionResumeSnapshot?> LoadSessionResumeSnapshotAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default);

    /// <summary>
    /// Stores <paramref name="rules"/> when the stored version still is <paramref name="expectedVersion"/>, and in the
    /// same transaction moves the stored end times of the organization's sessions forward to what the rules allow and
    /// writes <paramref name="audit"/> with the replaced and the new rules. A later, longer rule moves nothing back.
    /// Returns <see cref="SignInRulesWrite.Stale"/> when the version differs and writes nothing.
    /// </summary>
    Task<SignInRulesWrite> SetSignInRulesAsync(
        OrganizationId organizationId,
        SignInRules rules,
        int expectedVersion,
        Func<SignInRules, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// Sets the organization's typing-indicator and read-receipt switch. Returns <see cref="OpStatus.Ok"/> when the stored value
    /// now equals <paramref name="enabled"/> (changed or already equal) and <see cref="OpStatus.NotFound"/> when the organization
    /// row does not exist. Writes one audit row (in the same transaction as the update) only when the value changed.
    /// </summary>
    Task<OpStatus> SetChatReceiptsEnabledAsync(
        OrganizationId organizationId,
        MemberId actorId,
        bool enabled,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Renames the organization and appends the audit row in one transaction. The profile is <see langword="null"/>
    /// when nothing changed (same name, or <see cref="OpStatus.NotFound"/>).
    /// </summary>
    Task<(OpStatus Status, OrganizationProfile? Changed)> RenameOrganizationAsync(
        OrganizationId organizationId,
        MemberId actorId,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Sets or removes the logo, queues the replaced object for deletion and appends the audit row, in one transaction.
    /// A new object must be a committed logo object of this organization, else <see cref="OpStatus.Invalid"/>.
    /// The profile is <see langword="null"/> when nothing changed.
    /// </summary>
    Task<(OpStatus Status, OrganizationProfile? Changed)> SetOrganizationLogoAsync(
        OrganizationId organizationId,
        MemberId actorId,
        StorageObjectId? logoObjectId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
