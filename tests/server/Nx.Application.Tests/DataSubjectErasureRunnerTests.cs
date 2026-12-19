// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Identity;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class DataSubjectErasureRunnerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Phase1_Rerun_ChangesNothing()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        int scrubs = f.Store.ScrubMemberCalls;
        int batches = f.Store.RelationBatchCalls;
        int audits = f.Store.Audits.Count;

        _ = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, scrubs);
        Assert.Equal(scrubs, f.Store.ScrubMemberCalls);
        Assert.Equal(batches, f.Store.RelationBatchCalls);
        Assert.Equal(audits, f.Store.Audits.Count);
        Assert.Equal(DataSubjectRequestStatus.Completed, (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task Resume_AfterCrashInPhase2_CompletesWithoutRepeatingPhase1()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);
        f.Store.FailNext("relations", new IOException("crash"));

        _ = await Assert.ThrowsAsync<IOException>(() => f.Runner.RunAsync(request, CancellationToken.None)).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        Assert.Equal((short)1, persisted.Phase);
        Assert.Equal(1, f.Store.ScrubMemberCalls);

        DataSubjectRequest done = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        Assert.Equal(1, f.Store.ScrubMemberCalls);
        _ = Assert.Single(f.Store.Audits, static a => a.Action == AuditAction.MemberErased);
    }

    [Fact]
    public async Task LegalHoldAppearsBeforePhase1_BlocksAndWritesNoScrub()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);
        f.Store.SetLegalHold(f.Org, true);

        DataSubjectRequest result = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.Equal(0, f.Store.ScrubMemberCalls);
        Assert.Empty(f.Realtime.Disconnected);
        AuditLogEntry audit = Assert.Single(f.Store.Audits);
        Assert.Equal(AuditAction.DataSubjectRequestBlocked, audit.Action);
    }

    [Fact]
    public async Task ObjectDeleteFailure_KeepsPhase3_AndRetries()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);
        f.Store.FailNext("objects", new IOException("queue unavailable"));

        _ = await Assert.ThrowsAsync<IOException>(() => f.Runner.RunAsync(request, CancellationToken.None)).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        Assert.Equal((short)2, persisted.Phase);
        Assert.Equal(DataSubjectRequestStatus.Running, persisted.Status);

        DataSubjectRequest done = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, done.Status);
        Assert.Equal(1, f.Store.ProfileObjectCalls);
        Assert.Equal(1, f.Store.ScrubMemberCalls);
    }

    [Fact]
    public async Task Completion_WritesExactlyOneMemberErasedAudit_OnRerun()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        AuditLogEntry audit = Assert.Single(f.Store.Audits);
        Assert.Equal(AuditAction.MemberErased, audit.Action);
        Assert.Equal(f.Member, audit.TargetMemberId);
        Assert.Equal(AuditTargetKind.DataSubjectRequest, audit.TargetKind);
        Assert.Equal(request.Id, audit.TargetId);
        Assert.Contains(request.Id.ToString(), audit.DetailJson!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ChatAttachmentsAreNeverDeleted()
    {
        Fixture f = new();
        StorageObjectId chat = StorageObjectId.NewVersion7();
        StorageObjectId avatar = StorageObjectId.NewVersion7();
        StorageObjectId cover = StorageObjectId.NewVersion7();
        f.Store.SeedObject(f.Org, chat, StorageObjectPurpose.ChatAttachment, f.Member);
        f.Store.SeedObject(f.Org, avatar, StorageObjectPurpose.UserAvatar, f.Member);
        f.Store.SeedObject(f.Org, cover, StorageObjectPurpose.UserCover, f.Member);
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(StorageObjectStatus.Committed, f.Store.Objects.Single(o => o.Id == chat).Status);
        Assert.Equal(StorageObjectStatus.PendingDelete, f.Store.Objects.Single(o => o.Id == avatar).Status);
        Assert.Equal(StorageObjectStatus.PendingDelete, f.Store.Objects.Single(o => o.Id == cover).Status);
    }

    [Fact]
    public async Task Phase1_DisconnectsRevokedSessions_OnceAfterScrub()
    {
        Fixture f = new();
        DeviceSessionId s1 = DeviceSessionId.NewVersion7();
        DeviceSessionId s2 = DeviceSessionId.NewVersion7();
        f.Store.SeedActiveSessions(f.Org, f.Member, s1, s2);
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        _ = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, f.Realtime.Disconnected.Count);
        Assert.All(f.Realtime.Disconnected, d => Assert.Equal(SessionRevokeReason.MemberErased, d.Reason));
    }

    [Fact]
    public async Task RelationBatches_RepeatUntilShortBatch()
    {
        Fixture f = new();
        f.Store.SeedRelations(f.Org, f.Member, (DataSubjectErasureRunner.BatchSize * 2) + 5);
        DataSubjectRequest request = await f.InsertMemberRequestAsync().ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(3, f.Store.RelationBatchCalls);
    }

    [Fact]
    public async Task ContactErasure_ScrubsBlanksInBatches_AndAuditsOnce()
    {
        Fixture f = new();
        Guid contact = Guid.CreateVersion7();
        f.Store.AddContact(f.Org, contact);
        f.Store.SeedInboundMessages(f.Org, contact, (DataSubjectErasureRunner.BatchSize * 2) + 1);
        DataSubjectRequest request = await f.InsertContactRequestAsync(contact).ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        _ = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal((DataSubjectErasureRunner.BatchSize * 2) + 1, f.Store.BlankedInboundMessages);
        Assert.Equal(1, f.Store.ScrubContactCalls);
        AuditLogEntry audit = Assert.Single(f.Store.Audits);
        Assert.Equal(AuditAction.ContactErased, audit.Action);
        Assert.Equal(AuditTargetKind.OmniContact, audit.TargetKind);
        Assert.Equal(contact, audit.TargetId);
    }

    [Fact]
    public async Task ContactErasure_UnderLegalHold_IsBlocked()
    {
        Fixture f = new();
        Guid contact = Guid.CreateVersion7();
        f.Store.AddContact(f.Org, contact);
        f.Store.SetLegalHold(f.Org, true);
        DataSubjectRequest request = await f.InsertContactRequestAsync(contact).ConfigureAwait(true);

        DataSubjectRequest result = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Blocked, result.Status);
        Assert.Equal(0, f.Store.ScrubContactCalls);
        Assert.Equal(AuditAction.DataSubjectRequestBlocked, Assert.Single(f.Store.Audits).Action);
    }

    [Fact]
    public async Task ContactErasure_Rerun_IsNoOp()
    {
        Fixture f = new();
        Guid contact = Guid.CreateVersion7();
        f.Store.AddContact(f.Org, contact);
        f.Store.SeedInboundMessages(f.Org, contact, 3);
        DataSubjectRequest request = await f.InsertContactRequestAsync(contact).ConfigureAwait(true);

        _ = await f.Runner.RunAsync(request, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest persisted = (await f.Store.GetAsync(f.Org, request.Id).ConfigureAwait(true))!;
        _ = await f.Runner.RunAsync(persisted, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, f.Store.ScrubContactCalls);
        Assert.Equal(3, f.Store.BlankedInboundMessages);
        _ = Assert.Single(f.Store.Audits);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Org = OrganizationId.NewVersion7();
            this.Member = MemberId.NewVersion7();
            this.Admin = MemberId.NewVersion7();
            this.Store = new InMemoryDataSubjectStore();
            this.Realtime = new RecordingRealtime();
            this.Runner = new DataSubjectErasureRunner(this.Store, this.Realtime, new FakeTimeProvider(s_now));
        }

        public OrganizationId Org { get; }

        public MemberId Member { get; }

        public MemberId Admin { get; }

        public InMemoryDataSubjectStore Store { get; }

        public RecordingRealtime Realtime { get; }

        public DataSubjectErasureRunner Runner { get; }

        public async Task<DataSubjectRequest> InsertMemberRequestAsync()
        {
            DataSubjectRequest request = new()
            {
                OrganizationId = this.Org,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.MemberErasure,
                SubjectMemberId = this.Member,
                Status = DataSubjectRequestStatus.Running,
                RequestedBy = this.Admin,
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
                LockedUntil = s_now.AddMinutes(10),
                Attempts = 1,
            };
            _ = await this.Store.InsertAsync(request, null).ConfigureAwait(false);
            return request;
        }

        public async Task<DataSubjectRequest> InsertContactRequestAsync(Guid contactId)
        {
            DataSubjectRequest request = new()
            {
                OrganizationId = this.Org,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.ContactErasure,
                SubjectContactId = contactId,
                Status = DataSubjectRequestStatus.Running,
                RequestedBy = this.Admin,
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
                LockedUntil = s_now.AddMinutes(10),
                Attempts = 1,
            };
            _ = await this.Store.InsertAsync(request, null).ConfigureAwait(false);
            return request;
        }
    }

    private sealed class RecordingRealtime : ISessionRealtimeControl
    {
        public List<(OrganizationId Org, MemberId Member, DeviceSessionId Session, SessionRevokeReason Reason)> Disconnected { get; } = [];

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
        {
            this.Disconnected.Add((organizationId, memberId, sessionId, reason));
            return Task.CompletedTask;
        }

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
