// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Nx.Abstractions.Persistence.DataSubjects;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Application.Identity.DataSubjects;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

public sealed class DataSubjectJobRunnerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Tick_ClaimsOneRequestPerOrganization()
    {
        Fixture f = new();
        _ = await f.InsertExportAsync().ConfigureAwait(true);
        _ = await f.InsertExportAsync().ConfigureAwait(true);

        int processed = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, processed);
        _ = Assert.Single(f.Store.Requests, static r => r.Status == DataSubjectRequestStatus.Completed);
        _ = Assert.Single(f.Store.Requests, static r => r.Status == DataSubjectRequestStatus.Queued);
        Assert.Contains(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectExportGenerated);
    }

    // The Sidecar names a download "*.zip" by this key: an export written elsewhere would be saved without a name.
    [Fact]
    public async Task Export_IsWrittenUnderTheExportKeyOfItsObject()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Guid objectId = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.ResultObjectId!.Value.Value;
        Assert.NotNull(f.Writer.Get(StorageDomainPolicy.BuildObjectKey(f.Organization, StorageObjectPurpose.DataExport, new StorageObjectId(objectId))));
    }

    [Fact]
    public async Task ExpiredLease_IsReclaimed()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);
        _ = await f.Store.SaveAsync(request with { Status = DataSubjectRequestStatus.Running, LockedUntil = s_now.AddMinutes(-1), Attempts = 1 }, null).ConfigureAwait(true);

        int processed = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, processed);
        Assert.Equal(DataSubjectRequestStatus.Completed, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task FiveFailures_MarksFailed()
    {
        Fixture f = new();
        f.Writer.PutSucceeds = false;
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);

        for (int i = 0; i < DataSubjectPolicy.MaxAttempts; i++)
        {
            f.Time.Advance(TimeSpan.FromHours(2));
            _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        }

        DataSubjectRequest final = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, final.Status);
        Assert.Equal((byte)DataSubjectFailureCode.AttemptsExhausted, final.FailureCode);
        Assert.Equal(DataSubjectPolicy.MaxAttempts, final.Attempts);
    }

    [Fact]
    public async Task NoWriter_LeavesRequestQueuedWithBackoff()
    {
        Fixture f = new();
        f.Writer.PutSucceeds = false;
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Queued, after.Status);
        Assert.Equal(s_now.AddMinutes(2), after.NextAttemptAt);
        Assert.Null(after.ResultObjectId);
        Assert.Equal(0, await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task TooLargeExport_FailsPermanently()
    {
        Fixture f = new(maxBytes: 1);
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, after.Status);
        Assert.Equal((byte)DataSubjectFailureCode.TooLarge, after.FailureCode);
        Assert.Equal(0, f.Writer.PutCount);
    }

    [Fact]
    public async Task ExpiredExport_IsQueuedForDeletion_AndMarkedExpired()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest done = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(s_now.AddDays(7), done.ExpiresAt);

        f.Time.Advance(TimeSpan.FromDays(8));
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Expired, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.Status);
        Assert.Equal(Nx.Domain.Storage.StorageObjectStatus.PendingDelete, f.Store.Objects.Single(static o => o.Purpose == StorageObjectPurpose.DataExport).Status);
    }

    [Fact]
    public async Task ErasureRequest_RunsThroughTheJobRunner()
    {
        Fixture f = new();
        DataSubjectRequest request = new()
        {
            OrganizationId = f.Organization,
            Id = Guid.CreateVersion7(),
            Kind = DataSubjectRequestKind.MemberErasure,
            SubjectMemberId = f.Member,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = MemberId.NewVersion7(),
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };
        _ = await f.Store.InsertAsync(request, null).ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.Status);
        Assert.Equal(1, f.Store.ScrubMemberCalls);
    }

    [Fact]
    public async Task Export_ForErasedSubject_IsCancelled_AndWritesNothing()
    {
        Fixture f = new();
        f.Store.MarkMemberErased(f.Organization, f.Member);
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, after.Status);
        Assert.Equal((byte)DataSubjectFailureCode.Cancelled, after.FailureCode);
        Assert.Equal(0, f.Writer.PutCount);
        Assert.DoesNotContain(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectExportGenerated);
    }

    [Fact]
    public async Task RunningExport_RacingErasure_NeverCompletes_AndTheZipIsQueuedForDeletion()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);
        f.Writer.BeforeStore = () => f.Store.ScrubMemberAsync(f.Organization, f.Member, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, after.Status);
        Assert.Equal((byte)DataSubjectFailureCode.Cancelled, after.FailureCode);
        Assert.DoesNotContain(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectExportGenerated);
        Assert.Equal(Nx.Domain.Storage.StorageObjectStatus.PendingDelete, f.Store.Objects.Single(static o => o.Purpose == StorageObjectPurpose.DataExport).Status);
    }

    [Fact]
    public async Task FailureAfterPhaseAdvance_DoesNotWriteBackAnOlderPhase()
    {
        Fixture f = new();
        DataSubjectRequest request = new()
        {
            OrganizationId = f.Organization,
            Id = Guid.CreateVersion7(),
            Kind = DataSubjectRequestKind.MemberErasure,
            SubjectMemberId = f.Member,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = MemberId.NewVersion7(),
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };
        _ = await f.Store.InsertAsync(request, null).ConfigureAwait(true);
        f.Store.FailNext("relations", new IOException("crash"));

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest failed = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Queued, failed.Status);
        Assert.Equal((short)1, failed.Phase);

        f.Time.Advance(TimeSpan.FromHours(1));
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(DataSubjectRequestStatus.Completed, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.Status);
        Assert.Equal(1, f.Store.ScrubMemberCalls);
    }

    [Fact]
    public async Task StaleCopy_CannotReviveOrRewriteAFinishedRequest()
    {
        Fixture f = new();
        DataSubjectRequest request = await f.InsertExportAsync().ConfigureAwait(true);
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        bool written = await f.Store.SaveAsync(request with { Status = DataSubjectRequestStatus.Failed, FailureCode = (byte)DataSubjectFailureCode.Unknown }, null).ConfigureAwait(true);

        Assert.False(written);
        Assert.Equal(DataSubjectRequestStatus.Completed, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.Status);
    }

    [Fact]
    public async Task CompletedGroupSenderErasure_KeepsProviderUserId_UntilFortyEightHoursAtMost()
    {
        Fixture f = new();
        Guid account = Guid.CreateVersion7();
        _ = f.Store.SeedGroupMessage(f.Organization, account, true, "90123456789", "Name", "m", s_now);
        DataSubjectRequest request = new()
        {
            OrganizationId = f.Organization,
            Id = Guid.CreateVersion7(),
            Kind = DataSubjectRequestKind.GroupSenderErasure,
            SubjectChannelAccountId = account,
            SubjectProviderUserId = "90123456789",
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = MemberId.NewVersion7(),
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };
        _ = await f.Store.InsertAsync(request, null).ConfigureAwait(true);
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        f.Time.Advance(TimeSpan.FromHours(46));
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        DataSubjectRequest before = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Completed, before.Status);
        Assert.Equal("90123456789", before.SubjectProviderUserId);

        f.Time.Advance(TimeSpan.FromHours(2));
        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);
        Assert.Null((await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.SubjectProviderUserId);
    }

    [Fact]
    public async Task ContactExport_IsBuiltStoredAndCompleted_WithoutNamingAMember()
    {
        Fixture f = new();
        (DataSubjectRequest request, _) = await f.InsertContactExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Completed, after.Status);
        Assert.Equal(2, after.MessageCount);
        Assert.Equal(s_now.AddDays(DataSubjectPolicy.DefaultExportTtlDays), after.ExpiresAt);
        byte[] stored = f.Writer.Get(StorageDomainPolicy.BuildObjectKey(f.Organization, StorageObjectPurpose.DataExport, after.ResultObjectId!.Value))!;
        using ZipArchive zip = new(new MemoryStream(stored), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("messages-0001.json"));
        Assert.NotNull(zip.GetEntry("internal-notes-0001.json"));
        AuditLogEntry audit = Assert.Single(f.Store.Audits, static a => a.Action == AuditAction.DataSubjectExportGenerated);
        Assert.Null(audit.TargetMemberId);
    }

    [Fact]
    public async Task ContactExport_OfAContactErasedSinceTheRequest_IsCancelled_AlsoThroughAMerge()
    {
        Fixture f = new();
        (DataSubjectRequest request, Guid contact) = await f.InsertContactExportAsync().ConfigureAwait(true);
        Guid root = Guid.CreateVersion7();
        f.Store.AddContact(f.Organization, root, erased: true);
        f.Store.MergeContact(f.Organization, contact, root);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest after = (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!;
        Assert.Equal(DataSubjectRequestStatus.Failed, after.Status);
        Assert.Equal((byte)DataSubjectFailureCode.Cancelled, after.FailureCode);
        Assert.Equal(0, f.Writer.PutCount);
    }

    [Fact]
    public async Task ContactExport_OverTheSizeCap_FailsPermanently()
    {
        Fixture f = new(maxBytes: 1);
        (DataSubjectRequest request, _) = await f.InsertContactExportAsync().ConfigureAwait(true);

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal((byte)DataSubjectFailureCode.TooLarge, (await f.Store.GetAsync(f.Organization, request.Id).ConfigureAwait(true))!.FailureCode);
        Assert.Equal(0, f.Writer.PutCount);
    }

    [Fact]
    public async Task ContactExport_MergedAwayDuringTheBuild_IsMadeAgainOfTheWholeCustomer()
    {
        Fixture f = new();
        Guid contact = Guid.CreateVersion7();
        Guid root = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        DataSubjectExportContactConversation direct = new(conversation, contact, 1, s_now, s_now);
        // The first build is the longer one, so that anything of it left behind would break the archive.
        f.Store.SeedContactExport(
            f.Organization,
            contact,
            [new DataSubjectExportContact(contact, null, new string('x', 100_000), null, "Customer", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0)],
            [direct],
            [.. Enumerable.Range(1, 500).Select(n => new DataSubjectExportContactMessage(conversation, n, Guid.CreateVersion7(), 1, s_now, null, Guid.NewGuid().ToString(), 0))]);
        int builds = 0;
        f.Store.BeforeContactExportConversations = () =>
        {
            if (++builds == 1)
            {
                f.Store.MergeContact(f.Organization, contact, root);
                f.Store.SeedContactExport(
                    f.Organization,
                    root,
                    [
                        new DataSubjectExportContact(root, null, "Survivor", null, "Survivor", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0),
                        new DataSubjectExportContact(contact, root, "Customer", null, "Customer", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0),
                    ],
                    [],
                    []);
            }
        };
        using MemoryStream stream = new();
        DataSubjectExportBuilder builder = new(f.Store, TimeProvider.System);

        _ = await builder.BuildAsync(
            new DataSubjectRequest
            {
                OrganizationId = f.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.ContactExport,
                SubjectContactId = contact,
                Status = DataSubjectRequestStatus.Running,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now,
                NextAttemptAt = s_now,
            },
            stream,
            long.MaxValue,
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2, builds);
        stream.Position = 0;
        using ZipArchive zip = new(stream, ZipArchiveMode.Read);
        using Stream entry = await zip.GetEntry("contacts.json")!.OpenAsync().ConfigureAwait(true);
        using JsonDocument contacts = await JsonDocument.ParseAsync(entry).ConfigureAwait(true);
        Assert.Equal([root, contact], [.. contacts.RootElement.EnumerateArray().Select(static c => c.GetProperty("contactId").GetGuid())]);
        _ = Assert.Single(zip.Entries, static e => e.FullName == "manifest.json");
    }

    [Fact]
    public async Task ContactExport_OfACustomerThatKeepsChanging_IsNotCompleted()
    {
        Fixture f = new();
        (DataSubjectRequest request, Guid contact) = await f.InsertContactExportAsync().ConfigureAwait(true);
        List<DataSubjectExportContact> family = [new(contact, null, "Customer", null, "Customer", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0)];
        int builds = 0;
        f.Store.BeforeContactExportConversations = () =>
        {
            builds++;
            family.Add(new(Guid.CreateVersion7(), contact, "Another", null, "Another", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0));
            f.Store.SeedContactExport(f.Organization, contact, [.. family], [], []);
        };

        _ = await f.Runner.RunOnceAsync(f.Organization, CancellationToken.None).ConfigureAwait(true);

        DataSubjectRequest stored = Assert.Single(f.Store.Requests, r => r.Id == request.Id);
        Assert.Equal(3, builds);
        Assert.Equal(DataSubjectRequestStatus.Queued, stored.Status);
        Assert.Equal(0, stored.ResultSizeBytes);
    }

    private sealed class Fixture
    {
        public Fixture(long maxBytes = DataSubjectPolicy.DefaultExportMaxBytes)
        {
            this.Organization = OrganizationId.NewVersion7();
            this.Member = MemberId.NewVersion7();
            this.Time = new FakeTimeProvider(s_now);
            this.Store = new InMemoryDataSubjectStore();
            this.Writer = new InMemoryStoredObjectWriter();
            this.Store.SeedProfile(
                this.Organization,
                new DataSubjectExportProfile(this.Member.Value, "Name", null, string.Empty, string.Empty, 0, 0, 0, 0, 2, [], s_now, null, null, null, null));
            this.Runner = new DataSubjectJobRunner(
                this.Store,
                this.Store,
                new DataSubjectExportBuilder(this.Store, this.Time),
                new DataSubjectErasureRunner(this.Store, this.Store, this.Store, new NoopRealtime(), this.Time),
                this.Writer,
                this.Time,
                new DataSubjectSettings(ExportMaxBytes: maxBytes),
                NullLogger.Instance);
        }

        public OrganizationId Organization { get; }

        public MemberId Member { get; }

        public FakeTimeProvider Time { get; }

        public InMemoryDataSubjectStore Store { get; }

        public InMemoryStoredObjectWriter Writer { get; }

        public DataSubjectJobRunner Runner { get; }

        public async Task<(DataSubjectRequest Request, Guid Contact)> InsertContactExportAsync()
        {
            Guid contact = Guid.CreateVersion7();
            Guid conversation = Guid.CreateVersion7();
            this.Store.AddContact(this.Organization, contact);
            this.Store.SeedContactExport(
                this.Organization,
                contact,
                [new DataSubjectExportContact(contact, null, "Customer", null, "Customer", null, 0, false, s_now, s_now, 0, 0, 0, string.Empty, 0)],
                [new DataSubjectExportContactConversation(conversation, contact, 1, s_now, s_now)],
                [
                    new DataSubjectExportContactMessage(conversation, 1, Guid.CreateVersion7(), 1, s_now, null, "question", 0),
                    new DataSubjectExportContactMessage(conversation, 2, Guid.CreateVersion7(), 2, s_now, null, "answer", 0),
                    new DataSubjectExportContactMessage(conversation, 3, Guid.CreateVersion7(), 3, s_now, null, "note", 0),
                ]);
            DataSubjectRequest request = new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.ContactExport,
                SubjectContactId = contact,
                Status = DataSubjectRequestStatus.Queued,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
            _ = await this.Store.InsertAsync(request, null).ConfigureAwait(false);
            return (request, contact);
        }

        public async Task<DataSubjectRequest> InsertExportAsync()
        {
            DataSubjectRequest request = new()
            {
                OrganizationId = this.Organization,
                Id = Guid.CreateVersion7(),
                Kind = DataSubjectRequestKind.Export,
                SubjectMemberId = this.Member,
                Status = DataSubjectRequestStatus.Queued,
                RequestedBy = MemberId.NewVersion7(),
                RequestedAt = s_now,
                DueAt = s_now.AddDays(15),
                NextAttemptAt = s_now,
            };
            // Distinct subject per request keeps the one-active-request-per-subject rule out of the way.
            DataSubjectRequest toInsert = this.Store.Requests.Count == 0 ? request : request with { SubjectMemberId = MemberId.NewVersion7() };
            _ = await this.Store.InsertAsync(toInsert, null).ConfigureAwait(false);
            return toInsert;
        }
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
