// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class GroupSenderDataSubjectServiceTests
{
    private const string ProviderId = "90123456789";
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Create_WithoutPermission_IsForbidden()
    {
        Fixture f = new();
        f.SeedSender();
        RequestContext plain = f.Context(SystemRoleCatalog.MemberSlug);
        RequestContext auditor = f.Context(SystemRoleCatalog.AuditorSlug);
        Assert.True(auditor.Permissions.HasPermission(Permissions.ComplianceExport));
        Assert.False(auditor.Permissions.HasPermission(Permissions.ComplianceErase));

        (OpStatus exportStatus, _) = await f.Service.CreateGroupSenderAsync(plain, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);
        (OpStatus eraseStatus, _) = await f.Service.CreateGroupSenderAsync(auditor, DataSubjectRequestKind.GroupSenderErasure, f.Account, ProviderId, ProviderId).ConfigureAwait(true);
        (OpStatus auditorExport, _) = await f.Service.CreateGroupSenderAsync(auditor, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, exportStatus);
        Assert.Equal(OpStatus.Forbidden, eraseStatus);
        Assert.Equal(OpStatus.Ok, auditorExport);
        _ = Assert.Single(f.Store.Requests);
    }

    [Fact]
    public async Task Create_UnknownSender_IsNotFound()
    {
        Fixture f = new();
        f.SeedSender();

        (OpStatus unknownId, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, "no-such-sender", string.Empty).ConfigureAwait(true);
        (OpStatus unknownAccount, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, Guid.NewGuid(), ProviderId, string.Empty).ConfigureAwait(true);
        (OpStatus emptyAccount, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, Guid.Empty, ProviderId, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, unknownId);
        Assert.Equal(OpStatus.NotFound, unknownAccount);
        Assert.Equal(OpStatus.NotFound, emptyAccount);
        Assert.Empty(f.Store.Requests);
    }

    [Fact]
    public async Task Create_SenderSeenOnlyInDirectConversation_IsNotFound()
    {
        Fixture f = new();
        _ = f.Store.SeedGroupMessage(f.Owner.OrganizationId, f.Account, isGroup: false, ProviderId, "Name", "hi", s_now);

        (OpStatus status, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
    }

    [Fact]
    public async Task Create_EmptyOrOverlongOrPseudonymId_IsInvalid()
    {
        Fixture f = new();
        f.SeedSender();

        foreach (string bad in new[] { string.Empty, "   ", new string('9', GroupSenderPolicy.MaxProviderUserIdLength + 1), GroupSenderPolicy.ErasedPrefix + "abc" })
        {
            (OpStatus status, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, bad, string.Empty).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, status);
        }

        Assert.Empty(f.Store.Requests);
    }

    [Fact]
    public async Task Create_Erasure_WrongConfirmation_IsInvalid()
    {
        Fixture f = new();
        f.SeedSender();

        (OpStatus wrong, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderErasure, f.Account, ProviderId, "90123456780").ConfigureAwait(true);
        (OpStatus empty, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderErasure, f.Account, ProviderId, string.Empty).ConfigureAwait(true);
        (OpStatus ok, Guid id) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderErasure, f.Account, ProviderId, "  " + ProviderId + " ").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, wrong);
        Assert.Equal(OpStatus.Invalid, empty);
        Assert.Equal(OpStatus.Ok, ok);
        DataSubjectRequest row = Assert.Single(f.Store.Requests);
        Assert.Equal(id, row.Id);
        Assert.Equal(ProviderId, row.SubjectProviderUserId);
        Assert.Equal(f.Account, row.SubjectChannelAccountId);
        Assert.Null(row.SubjectMemberId);
        Assert.Null(row.SubjectContactId);
    }

    [Fact]
    public async Task Create_Erasure_LegalHold_BlockedRowHasNoProviderId_AndAuditsBlocked()
    {
        Fixture f = new();
        f.SeedSender();
        f.Store.SetLegalHold(f.Owner.OrganizationId, true);

        (OpStatus status, Guid id) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderErasure, f.Account, ProviderId, ProviderId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        DataSubjectRequest row = Assert.Single(f.Store.Requests);
        Assert.Equal(id, row.Id);
        Assert.Equal(DataSubjectRequestStatus.Blocked, row.Status);
        Assert.Null(row.SubjectProviderUserId);
        AuditLogEntry audit = Assert.Single(f.Store.Audits);
        Assert.Equal(AuditAction.DataSubjectRequestBlocked, audit.Action);

        // An export is not blocked by the legal hold.
        (OpStatus export, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, export);
    }

    [Fact]
    public async Task Create_SecondActiveRequest_ReturnsExistingId()
    {
        Fixture f = new();
        f.SeedSender();
        _ = f.Store.SeedGroupMessage(f.Owner.OrganizationId, f.Account, isGroup: true, "other-sender", "Other", "hi", s_now);

        (_, Guid first) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);
        (_, Guid again) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, " " + ProviderId + " ", string.Empty).ConfigureAwait(true);
        (_, Guid otherSender) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, "other-sender", string.Empty).ConfigureAwait(true);

        Assert.Equal(first, again);
        Assert.NotEqual(first, otherSender);
        Assert.Equal(2, f.Store.Requests.Count);
    }

    [Fact]
    public async Task Create_OtherOrganizationsSender_IsNotFound()
    {
        Fixture f = new();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        _ = f.Store.SeedGroupMessage(organizationB, f.Account, isGroup: true, ProviderId, "Name", "hi", s_now);

        (OpStatus status, Guid id) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, f.Account, ProviderId, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Equal(Guid.Empty, id);
        Assert.Empty(f.Store.Requests);
    }

    [Fact]
    public async Task CreateAsync_GroupKinds_AreInvalid()
    {
        Fixture f = new();
        f.SeedSender();

        (OpStatus export, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.GroupSenderExport, Guid.NewGuid(), Guid.Empty, string.Empty).ConfigureAwait(true);
        (OpStatus erase, _) = await f.Service.CreateAsync(f.Owner, DataSubjectRequestKind.GroupSenderErasure, Guid.NewGuid(), Guid.Empty, ProviderId).ConfigureAwait(true);
        (OpStatus memberKind, _) = await f.Service.CreateGroupSenderAsync(f.Owner, DataSubjectRequestKind.Export, f.Account, ProviderId, string.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, export);
        Assert.Equal(OpStatus.Invalid, erase);
        Assert.Equal(OpStatus.Invalid, memberKind);
        Assert.Empty(f.Store.Requests);
    }

    [Fact]
    public async Task Download_GroupSenderExport_IsAuditedWithoutATargetMember()
    {
        Fixture f = new();
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        OrganizationId organization = f.Owner.OrganizationId;
        await f.Objects.CreatePendingObjectAsync(
            organization,
            new StorageObjectRecord
            {
                OrganizationId = organization,
                Id = objectId,
                UploaderId = f.Owner.MemberId,
                Purpose = StorageObjectPurpose.DataExport,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.DataExport, objectId),
                OriginalFileName = "group-sender-export.zip",
                ContentType = "application/zip",
                SizeBytes = 100,
                Status = StorageObjectStatus.Committed,
                CreatedAt = s_now,
            }).ConfigureAwait(true);
        Guid requestId = Guid.CreateVersion7();
        _ = await f.Store.InsertAsync(
            new DataSubjectRequest
            {
                OrganizationId = organization,
                Id = requestId,
                Kind = DataSubjectRequestKind.GroupSenderExport,
                SubjectChannelAccountId = f.Account,
                Status = DataSubjectRequestStatus.Completed,
                RequestedBy = f.Owner.MemberId,
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
                CompletedAt = s_now,
                ExpiresAt = s_now.AddDays(7),
                ResultObjectId = objectId,
                ResultSizeBytes = 100,
            },
            audit: null).ConfigureAwait(true);

        (OpStatus status, string url) = await f.Service.IssueExportDownloadAsync(f.Owner, requestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotEmpty(url);
        AuditLogListItem audit = Assert.Single(await f.Identity.ListAuditEntriesAsync(organization, new AuditLogQuery { Actions = [AuditAction.DataSubjectExportDownloaded], Limit = 10 }).ConfigureAwait(true));
        Assert.Equal(AuditAction.DataSubjectExportDownloaded, audit.Entry.Action);
        Assert.Null(audit.Entry.TargetMemberId);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            TestPbkdf2Config.EnsureFastIterations();
            FakeTimeProvider time = new(s_now);
            this.Store = new InMemoryDataSubjectStore();
            this.Objects = new InMemoryStorageObjectStore();
            InMemoryIdentityStore identity = new();
            this.Identity = identity;
            MemberPermissionResolver resolver = new(identity, identity, identity, new NoopRealtime(), time);
            this.Service = new DataSubjectService(this.Store, this.Store, identity, resolver, this.Objects, new InMemoryStoredObjectWriter(), identity, time, new DataSubjectSettings());
            this.Organization = OrganizationId.NewVersion7();
            this.Roles = SystemRoleCatalog.CreateSystemRoles(this.Organization, s_now);
            this.Owner = this.Context(SystemRoleCatalog.OwnerSlug);
        }

        public InMemoryDataSubjectStore Store { get; }

        public InMemoryStorageObjectStore Objects { get; }

        public InMemoryIdentityStore Identity { get; }

        public DataSubjectService Service { get; }

        public OrganizationId Organization { get; }

        public IReadOnlyList<OrganizationRoleDefinition> Roles { get; }

        public RequestContext Owner { get; }

        public Guid Account { get; } = Guid.CreateVersion7();

        public RequestContext Context(string roleSlug)
            => new(
                this.Organization,
                MemberId.NewVersion7(),
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions([this.Roles.Single(r => r.Slug == roleSlug)]),
                1,
                1UL,
                CancellationToken.None);

        public void SeedSender()
            => _ = this.Store.SeedGroupMessage(this.Organization, this.Account, isGroup: true, ProviderId, "Nguyen Van Test", "hello group", s_now);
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
