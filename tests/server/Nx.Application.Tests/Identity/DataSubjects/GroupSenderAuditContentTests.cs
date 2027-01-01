// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class GroupSenderAuditContentTests
{
    private const string ProviderId = "90123456789";
    private const string DisplayName = "Nguyen Van Test";
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateExportAndErase_AuditRowsNeverCarryProviderIdNameOrToken()
    {
        FakeTimeProvider time = new(s_now);
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        InMemoryDataSubjectStore store = new();
        InMemoryIdentityStore identity = new();
        InMemoryStoredObjectWriter writer = new();
        _ = store.SeedGroupMessage(organization, account, true, ProviderId, DisplayName, "group text", s_now);
        DataSubjectService service = new(
            store,
            store,
            identity,
            new MemberPermissionResolver(identity, identity, identity, new NoopRealtime(), time),
            new InMemoryStorageObjectStore(),
            writer,
            identity,
            time, new DataSubjectSettings());
        DataSubjectJobRunner runner = new(
            store,
            store,
            new DataSubjectExportBuilder(store, time),
            new DataSubjectErasureRunner(store, store, store, new NoopRealtime(), time),
            writer,
            time,
            new DataSubjectSettings(),
            NullLogger.Instance);
        RequestContext owner = new(
            organization,
            MemberId.NewVersion7(),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([SystemRoleCatalog.CreateSystemRoles(organization, s_now).Single(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]),
            1,
            1UL,
            CancellationToken.None);

        (OpStatus exportStatus, Guid exportId) = await service.CreateGroupSenderAsync(owner, DataSubjectRequestKind.GroupSenderExport, account, ProviderId, string.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, exportStatus);
        _ = await runner.RunOnceAsync(organization, CancellationToken.None).ConfigureAwait(true);
        (OpStatus eraseStatus, Guid eraseId) = await service.CreateGroupSenderAsync(owner, DataSubjectRequestKind.GroupSenderErasure, account, ProviderId, ProviderId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, eraseStatus);
        _ = await runner.RunOnceAsync(organization, CancellationToken.None).ConfigureAwait(true);

        string token = Assert.Single(store.GroupMessages(organization)).ProviderUserId;
        Assert.StartsWith(GroupSenderPolicy.ErasedPrefix, token, StringComparison.Ordinal);

        IReadOnlyList<AuditLogEntry> audits = store.Audits;
        Assert.Equal(4, audits.Count);
        foreach (AuditLogEntry entry in audits)
        {
            string detail = entry.DetailJson ?? string.Empty;
            Assert.DoesNotContain(ProviderId, detail, StringComparison.Ordinal);
            Assert.DoesNotContain(DisplayName, detail, StringComparison.Ordinal);
            Assert.DoesNotContain(token, detail, StringComparison.Ordinal);
            Assert.DoesNotContain("group text", detail, StringComparison.Ordinal);
            Assert.Null(entry.TargetMemberId);
        }

        AuditLogEntry exportRequested = audits.Single(static a => a.Action == AuditAction.DataSubjectExportRequested);
        AuditLogEntry erasureRequested = audits.Single(static a => a.Action == AuditAction.DataSubjectErasureRequested);
        AuditLogEntry exportGenerated = audits.Single(static a => a.Action == AuditAction.DataSubjectExportGenerated);
        Assert.All<AuditLogEntry>([exportRequested, erasureRequested, exportGenerated], static a => Assert.Equal(AuditTargetKind.DataSubjectRequest, a.TargetKind));
        Assert.Equal(exportId, exportRequested.TargetId);
        Assert.Equal(eraseId, erasureRequested.TargetId);
        Assert.Equal(exportId, exportGenerated.TargetId);

        AuditLogEntry erased = audits.Single(static a => a.Action == AuditAction.GroupSenderErased);
        Assert.Equal(AuditTargetKind.ChannelAccount, erased.TargetKind);
        Assert.Equal(account, erased.TargetId);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{{\"requestId\":\"{eraseId}\"}}"), erased.DetailJson);

        Assert.All(store.Requests, static r =>
        {
            Assert.Equal(DataSubjectRequestStatus.Completed, r.Status);
            // Only the completed erasure still holds the id, for the replay window.
            Assert.Equal(r.Kind == DataSubjectRequestKind.GroupSenderErasure ? ProviderId : null, r.SubjectProviderUserId);
        });
    }

    private sealed class NoopRealtime : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
