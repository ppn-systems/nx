// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.StaffRecords;
using Nx.Application.Storage;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Infrastructure.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.StaffRecords;

/// <summary>The files of staff records, over PostgreSQL as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class StaffFileServiceIntegrationTests : IAsyncLifetime
{
    private const string Sentinel = "SENTINELFILE-khám sức khỏe.pdf";
    private const string Pdf = "application/pdf";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryStorageUsageStore _usage = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeLinks _links = new();
    private readonly FakeInspector _inspector = new();
    private readonly CapturingLog _log = new();

    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _runtime = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnectionString = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        _runtime = PostgresDataSourceFactory.Create(new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        }.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync().ConfigureAwait(false);
        await _admin.DisposeAsync().ConfigureAwait(false);
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData("owner", true, true, true)]
    [InlineData("admin", false, false, false)]
    [InlineData("auditor", false, false, false)]
    [InlineData("member", false, false, false)]
    [InlineData("hr:", false, false, false)]
    [InlineData("hr:read", true, false, false)]
    [InlineData("hr:manage", false, false, false)]
    [InlineData("hr:reveal", false, false, false)]
    [InlineData("hr:read,manage", true, true, false)]
    [InlineData("hr:read,reveal", true, false, true)]
    [InlineData("hr:manage,reveal", false, false, false)]
    [InlineData("hr:read,manage,reveal", true, true, true)]
    public async Task EveryOperation_IsDecidedByTheNodes(string who, bool read, bool manage, bool reveal)
    {
        ArgumentNullException.ThrowIfNull(who);
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        Guid file = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        Guid card = await this.AddAsync(organization, record, StaffFileKind.IdCardFront).ConfigureAwait(true);
        RequestContext caller = this.Caller(organization, who);
        StaffFileService service = this.Service();

        static OpStatus Expected(bool allowed) => allowed ? OpStatus.Ok : OpStatus.Forbidden;

        StaffFileListOutcome list = await service.ListAsync(caller, record).ConfigureAwait(true);
        Assert.Equal(Expected(read), list.Status);
        if (read)
        {
            // A name only with manage or reveal; an ID card has none for anybody.
            Assert.Equal(manage || reveal ? Sentinel : string.Empty, list.Files.Single(f => f.File.Id == file).File.Name);
            Assert.Equal(string.Empty, list.Files.Single(f => f.File.Id == card).File.Name);

            // Who added it, by the same rule.
            Assert.All(list.Files, f => Assert.Equal(manage || reveal ? "Actor" : string.Empty, f.UploaderName));
        }

        Assert.Equal(Expected(manage), (await service.RequestUploadAsync(caller, record, Pdf, 10).ConfigureAwait(true)).Status);
        Assert.Equal(
            Expected(manage),
            (await service.CompleteUploadAsync(caller, new StaffFileCompletion(record, Guid.CreateVersion7(), StaffFileKind.Cv, "a", default, default)).ConfigureAwait(true)).Status
                is OpStatus.NotFound ? OpStatus.Ok : OpStatus.Forbidden);
        Assert.Equal(Expected(reveal), (await service.OpenAsync(caller, file).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(reveal), (await service.DownloadAsync(caller, file).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(reveal), (await service.OpenAsync(caller, card).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(manage), await service.ChangeAsync(caller, new StaffFileChangeCommand(file, 1, StaffFileKind.IdCardBack, string.Empty, default, default)).ConfigureAwait(true));

        // The kind decides nothing about who may open.
        Assert.Equal(Expected(reveal), (await service.OpenAsync(caller, file).ConfigureAwait(true)).Status);
        Assert.Equal(Expected(manage), await service.DeleteAsync(caller, file).ConfigureAwait(true));
    }

    [Fact]
    public async Task Upload_TakesTheListedTypesAndSizes_AndNothingElse()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        StaffFileService service = this.Service();

        foreach (string type in StaffFileLimits.ContentTypes)
        {
            Assert.Equal(OpStatus.Ok, (await service.RequestUploadAsync(owner, record, type, 1).ConfigureAwait(true)).Status);
        }

        foreach (string type in new[] { "", "nonsense", "text/html", "image/gif", "application/octet-stream", "image/svg+xml" })
        {
            Assert.Equal(OpStatus.Invalid, (await service.RequestUploadAsync(owner, record, type, 1).ConfigureAwait(true)).Status);
        }

        Assert.Equal(OpStatus.Ok, (await service.RequestUploadAsync(owner, record, Pdf, StaffFileLimits.MaxBytes).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.RequestUploadAsync(owner, record, Pdf, StaffFileLimits.MaxBytes + 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.RequestUploadAsync(owner, record, Pdf, 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.RequestUploadAsync(owner, Guid.CreateVersion7(), Pdf, 1).ConfigureAwait(true)).Status);
        Assert.Equal(
            0L,
            await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE original_file_name <> 'staff-record-file' OR object_key NOT LIKE '%/staff-records/%'").ConfigureAwait(true));

        _usage.Limits[organization.Id] = 5;
        long rows = await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, (await this.Service().RequestUploadAsync(owner, record, Pdf, 10).ConfigureAwait(true)).Status);
        Assert.Equal(rows, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true));
    }

    [Fact]
    public async Task Completion_ChecksNameLinkAndStoredObject()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        StaffFileService service = this.Service();
        Guid contract = await this.ContractAsync(organization, record).ConfigureAwait(true);
        Guid foreignContract = await this.ContractAsync(organization, await this.RecordAsync(organization).ConfigureAwait(true)).ConfigureAwait(true);
        Guid entry = await this.EventAsync(organization, record).ConfigureAwait(true);
        Guid upload = await this.UploadAsync(owner, record).ConfigureAwait(true);

        Task<(OpStatus Status, Guid FileId)> Complete(StaffFileKind kind, string name, Guid contractRow = default, Guid eventRow = default)
            => service.CompleteUploadAsync(owner, new StaffFileCompletion(record, upload, kind, name, contractRow, eventRow));

        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.NotGiven, "a").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete((StaffFileKind)200, "a").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.Degree, "  ").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.Degree, "a", contract, entry).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.Degree, "a", foreignContract).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.Degree, "a", Guid.CreateVersion7()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await Complete(StaffFileKind.Degree, "a", eventRow: contract).ConfigureAwait(true)).Status);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE id = '{upload}' AND status = 1").ConfigureAwait(true));

        // An ID card drops the name that was sent.
        (OpStatus status, Guid file) = await Complete(StaffFileKind.IdCardFront, Sentinel, contract).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(string.Empty, await this.ScalarAsync<string>($"SELECT name FROM staff_record_file WHERE id = '{file}'").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE id = '{upload}' AND status = 2").ConfigureAwait(true));

        // Sent again: the same file, nothing written.
        Assert.Equal((OpStatus.Ok, file), await Complete(StaffFileKind.IdCardFront, Sentinel, contract).ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditCountAsync(AuditAction.StaffFileAdded).ConfigureAwait(true));
        RequestContext second = this.Caller(organization, "hr:read,manage", organization.Member);
        Assert.Equal(
            OpStatus.NotFound,
            (await service.CompleteUploadAsync(second, new StaffFileCompletion(record, upload, StaffFileKind.Degree, "a", default, default)).ConfigureAwait(true)).Status);

        // After its file was deleted.
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, file).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await Complete(StaffFileKind.Degree, "a").ConfigureAwait(true)).Status);

        // Another member's object, an upload older than an hour, a deleted record.
        upload = await this.UploadAsync(owner, record).ConfigureAwait(true);
        Assert.Equal(
            OpStatus.NotFound,
            (await service.CompleteUploadAsync(second, new StaffFileCompletion(record, upload, StaffFileKind.Degree, "a", default, default)).ConfigureAwait(true)).Status);
        _time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(OpStatus.NotFound, (await Complete(StaffFileKind.Degree, "a").ConfigureAwait(true)).Status);
        upload = await this.UploadAsync(owner, record).ConfigureAwait(true);
        await this.DeleteRecordAsync(owner, record).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, (await Complete(StaffFileKind.Degree, "a").ConfigureAwait(true)).Status);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE id = '{upload}' AND status = 1").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(1L, "application/pdf")]
    [InlineData(10L, "image/png")]
    public async Task Completion_StoredObjectThatDiffers_IsInvalidAndDeleted(long storedSize, string storedType)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid upload = await this.UploadAsync(owner, record).ConfigureAwait(true);
        _inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, storedSize, storedType);

        (OpStatus status, Guid _) = await this.Service()
            .CompleteUploadAsync(owner, new StaffFileCompletion(record, upload, StaffFileKind.Cv, "a", default, default)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(1, _inspector.Deleted);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Completion_SilentStore_IsUnavailableInTime_AndCanBeSentAgain(bool silentAtDelete)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid upload = await this.UploadAsync(owner, record).ConfigureAwait(true);
        StaffFileCompletion completion = new(record, upload, StaffFileKind.Cv, "a", default, default);
        if (silentAtDelete)
        {
            _inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 1, Pdf);
        }

        _inspector.Silent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _inspector.SilentAtDelete = silentAtDelete;

        Task<(OpStatus Status, Guid FileId)> pending = this.Service().CompleteUploadAsync(owner, completion);
        await _inspector.Silent.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        _time.Advance(StaffFileTransfer.StaffFileCheckLimit);

        Assert.Equal(OpStatus.Unavailable, (await pending.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true)).Status);
        Assert.True(StaffFileTransfer.StaffFileCheckLimit < TimeSpan.FromSeconds(4));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file").ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(AuditAction.StaffFileAdded).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE id = '{upload}' AND status = 1").ConfigureAwait(true));

        _inspector.Silent = null;
        _inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 10, Pdf);
        Assert.Equal(OpStatus.Ok, (await this.Service().CompleteUploadAsync(owner, completion).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task HundredFirstFile_IsRefused_AlsoWhenTwoCompleteAtOnce()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid first = await this.UploadAsync(owner, record).ConfigureAwait(true);
        Guid second = await this.UploadAsync(owner, record).ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            SELECT '{organization.Id.Value}', ('00000000-0000-0000-0000-' || lpad(g::text, 12, '0'))::uuid, '{organization.Actor}', 8, 'bulk/' || g, 'staff-record-file', '{Pdf}', 1, 2, now(), now()
            FROM generate_series(1, 99) g;
            INSERT INTO staff_record_file (organization_id, id, record_id, object_id, kind, name, uploader_id, created_at)
            SELECT organization_id, gen_random_uuid(), '{record}', id, 8, 'n', uploader_id, now() FROM storage_object WHERE object_key LIKE 'bulk/%';
            """).ConfigureAwait(true);
        StaffFileService service = this.Service();

        (OpStatus Status, Guid FileId)[] answers = await Task.WhenAll(
            new[] { first, second }.Select(upload => Task.Run(() => service.CompleteUploadAsync(owner, new StaffFileCompletion(record, upload, StaffFileKind.Cv, "a", default, default))))).ConfigureAwait(true);

        Assert.Equal([OpStatus.Ok, OpStatus.Invalid], answers.Select(static a => a.Status).Order().ToArray());
        Assert.Equal(100L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, (await service.RequestUploadAsync(owner, record, Pdf, 1).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task StoreThatDoesNotEncrypt_TakesNoUpload_AndDoesEverythingElse()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid file = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        Guid earlier = await this.UploadAsync(owner, record).ConfigureAwait(true);
        StaffFileService off = this.Service(storeEncrypts: false);
        long rows = await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true);
        int asked = _links.Asked.Count;

        Assert.Equal(OpStatus.Unavailable, (await off.RequestUploadAsync(owner, record, Pdf, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await off.RequestUploadAsync(this.Caller(organization, "hr:read"), record, Pdf, 1).ConfigureAwait(true)).Status);
        Assert.Equal(rows, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true));
        Assert.Equal(asked, _links.Asked.Count);

        StaffFileListOutcome list = await off.ListAsync(owner, record).ConfigureAwait(true);
        Assert.False(list.StoreEncrypts);
        Assert.True((await this.Service().ListAsync(owner, record).ConfigureAwait(true)).StoreEncrypts);
        Assert.Equal(OpStatus.Ok, (await off.CompleteUploadAsync(owner, new StaffFileCompletion(record, earlier, StaffFileKind.Cv, "a", default, default)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await off.OpenAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await off.DownloadAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await off.ChangeAsync(owner, new StaffFileChangeCommand(file, 1, StaffFileKind.Other, "b", default, default)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await off.DeleteAsync(owner, file).ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutStorageOrStoreCheck_UploadAndLinksAreUnavailable_AndTheRestWorks()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid file = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        Guid upload = await this.UploadAsync(owner, record).ConfigureAwait(true);
        StaffFileCompletion completion = new(record, upload, StaffFileKind.Cv, "a", default, default);

        StaffFileService noInspector = new(new PostgresStaffFileStore(_runtime), this.Transfer(inspector: false), true, _time);
        Assert.Equal(OpStatus.Unavailable, (await noInspector.CompleteUploadAsync(owner, completion).ConfigureAwait(true)).Status);

        StaffFileService none = new(new PostgresStaffFileStore(_runtime), new UnavailableStaffFileTransfer(), true, _time);
        Assert.Equal(OpStatus.Unavailable, (await none.RequestUploadAsync(owner, record, Pdf, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unavailable, (await none.CompleteUploadAsync(owner, completion).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unavailable, (await none.OpenAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unavailable, (await none.DownloadAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await none.ListAsync(owner, record).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await none.ChangeAsync(owner, new StaffFileChangeCommand(file, 1, StaffFileKind.Other, "b", default, default)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await none.DeleteAsync(owner, file).ConfigureAwait(true));
    }

    [Fact]
    public async Task OpeningAndDownloading_WriteOneRowEach_AndNoRowMeansNoLink()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid file = await this.AddAsync(organization, record, StaffFileKind.HealthCertificate).ConfigureAwait(true);
        StaffFileService service = this.Service();

        StaffFileLinkOutcome opened = await service.OpenAsync(owner, file).ConfigureAwait(true);
        Assert.Equal(FakeLinks.Url, opened.Url);
        Assert.Equal((1L, 0L), (await this.AuditCountAsync(AuditAction.StaffFileOpened).ConfigureAwait(true), await this.AuditCountAsync(AuditAction.StaffFileDownloaded).ConfigureAwait(true)));
        Assert.Equal(OpStatus.Ok, (await service.DownloadAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal((1L, 1L), (await this.AuditCountAsync(AuditAction.StaffFileOpened).ConfigureAwait(true), await this.AuditCountAsync(AuditAction.StaffFileDownloaded).ConfigureAwait(true)));

        _links.Answers = false;
        Assert.Equal(OpStatus.Unavailable, (await service.OpenAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(1L, await this.AuditCountAsync(AuditAction.StaffFileOpened).ConfigureAwait(true));
        _links.Answers = true;

        // The row cannot be written: no link.
        await this.ExecAsync(
            """
            CREATE FUNCTION refuse_opened() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN IF NEW.action = 91 THEN RAISE EXCEPTION ''no''; END IF; RETURN NEW; END';
            CREATE TRIGGER refuse_opened BEFORE INSERT ON audit_log FOR EACH ROW EXECUTE FUNCTION refuse_opened();
            """).ConfigureAwait(true);
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.OpenAsync(owner, file)).ConfigureAwait(true);
        Assert.DoesNotContain(FakeLinks.Url, failure.ToString(), StringComparison.Ordinal);

        // Deleted while the link was being made.
        _links.OnIssue = async () => Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, file).ConfigureAwait(false));
        StaffFileLinkOutcome late = await service.DownloadAsync(owner, file).ConfigureAwait(true);
        Assert.Equal((OpStatus.NotFound, string.Empty), (late.Status, late.Url));
        Assert.Equal(1L, await this.AuditCountAsync(AuditAction.StaffFileDownloaded).ConfigureAwait(true));
    }

    [Fact]
    public async Task GenericStorageRequests_NeverServeAStaffFile()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        Guid file = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        StorageObjectId committed = new(await this.ScalarAsync<Guid>($"SELECT object_id FROM staff_record_file WHERE id = '{file}'").ConfigureAwait(true));
        StorageObjectId pending = new(await this.UploadAsync(this.Caller(organization, "owner"), record).ConfigureAwait(true));
        StorageService storage = this.Storage();
        int asked = _links.Asked.Count;
        long rows = await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true);
        long audit = await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true);

        foreach (RequestContext caller in new[] { this.Caller(organization, "owner"), this.Caller(organization, "member"), this.Caller(organization, "member", organization.Member) })
        {
            RequestObjectUploadCommand command = new()
            {
                Purpose = StorageObjectPurpose.StaffRecordFile,
                OriginalFileName = "a.pdf",
                ContentType = Pdf,
                SizeBytes = 1,
            };
            Assert.Equal(OpStatus.Invalid, (await storage.RequestUploadAsync(caller, command).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Invalid, (await storage.RequestUploadLinkAsync(caller, command).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.NotFound, await storage.CompleteUploadAsync(caller, pending).ConfigureAwait(true));
            foreach (StorageObjectId id in new[] { committed, pending, new StorageObjectId(file) })
            {
                Assert.Equal(OpStatus.NotFound, (await storage.RequestDownloadAsync(caller, id).ConfigureAwait(true)).Status);
                Assert.Equal(OpStatus.NotFound, (await storage.RequestDownloadLinkAsync(caller, id).ConfigureAwait(true)).Status);
            }
        }

        Assert.Equal(asked, _links.Asked.Count);
        Assert.Equal(rows, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object").ConfigureAwait(true));
        Assert.Equal(audit, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log").ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganization_ReachesNothing()
    {
        Organization a = await this.SeedAsync().ConfigureAwait(true);
        Organization b = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(a).ConfigureAwait(true);
        Guid foreign = await this.RecordAsync(b).ConfigureAwait(true);
        Guid file = await this.AddAsync(a, record, StaffFileKind.Degree).ConfigureAwait(true);
        Guid upload = await this.UploadAsync(this.Caller(a, "owner"), record).ConfigureAwait(true);
        RequestContext other = this.Caller(b, "owner");
        StaffFileService service = this.Service();

        Assert.Equal(OpStatus.NotFound, (await service.ListAsync(other, record).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.RequestUploadAsync(other, record, Pdf, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.CompleteUploadAsync(other, new StaffFileCompletion(foreign, upload, StaffFileKind.Cv, "a", default, default)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.OpenAsync(other, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.DownloadAsync(other, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.ChangeAsync(other, new StaffFileChangeCommand(file, 1, StaffFileKind.Cv, "b", default, default)).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.DeleteAsync(other, file).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file WHERE version = 1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Change_TakesTheVersionRead_AndLeavesTheRecordVersionAlone()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        long version = await this.RecordVersionAsync(record).ConfigureAwait(true);
        Guid file = await this.AddAsync(organization, record, StaffFileKind.Cv).ConfigureAwait(true);
        StaffFileService service = this.Service();

        Assert.True(await this.RemovableAsync(record).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await service.OpenAsync(owner, file).ConfigureAwait(true)).Status);
        OpStatus[] answers = await Task.WhenAll(
            Task.Run(() => service.ChangeAsync(owner, new StaffFileChangeCommand(file, 1, StaffFileKind.Degree, "x", default, default))),
            Task.Run(() => service.ChangeAsync(owner, new StaffFileChangeCommand(file, 1, StaffFileKind.Other, "y", default, default)))).ConfigureAwait(true);
        Assert.Equal([OpStatus.Ok, OpStatus.Stale], answers.Order().ToArray());
        Assert.True(await this.RemovableAsync(record).ConfigureAwait(true));

        Guid contract = await this.ContractAsync(organization, record).ConfigureAwait(true);
        await this.ExecAsync("UPDATE staff_record SET removable_as_mistake = true").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 2, StaffFileKind.Contract, "c", contract, default)).ConfigureAwait(true));
        Assert.False(await this.RemovableAsync(record).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 3, StaffFileKind.Contract, "c", Guid.CreateVersion7(), default)).ConfigureAwait(true));

        // Another record's row, and two rows at once.
        Guid foreignContract = await this.ContractAsync(organization, await this.RecordAsync(organization).ConfigureAwait(true)).ConfigureAwait(true);
        Guid entry = await this.EventAsync(organization, record).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 3, StaffFileKind.Contract, "c", foreignContract, default)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 3, StaffFileKind.Contract, "c", contract, entry)).ConfigureAwait(true));
        Assert.Equal(contract, await this.ScalarAsync<Guid>($"SELECT contract_row_id FROM staff_record_file WHERE id = '{file}'").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, file).ConfigureAwait(true));
        Assert.False(await this.RemovableAsync(record).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 3, StaffFileKind.Cv, "c", default, default)).ConfigureAwait(true));
        Assert.Equal(version, await this.RecordVersionAsync(record).ConfigureAwait(true));
        Assert.Equal(2L, await this.AuditCountAsync(AuditAction.StaffFileChanged).ConfigureAwait(true));

        // A decision ends it too, already when it is added.
        Guid other = await this.RecordAsync(organization).ConfigureAwait(true);
        _ = await this.AddAsync(organization, other, StaffFileKind.Decision).ConfigureAwait(true);
        Assert.False(await this.RemovableAsync(other).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeletingRowsFilesAndRecords_FollowsTheLegalHold()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid contract = await this.ContractAsync(organization, record).ConfigureAwait(true);
        Guid annex = await this.ContractAsync(organization, record, contract).ConfigureAwait(true);
        Guid entry = await this.EventAsync(organization, record).ConfigureAwait(true);
        Guid onAnnex = await this.AddAsync(organization, record, StaffFileKind.Other, contractRow: annex).ConfigureAwait(true);
        Guid onEvent = await this.AddAsync(organization, record, StaffFileKind.Other, eventRow: entry).ConfigureAwait(true);
        _ = await this.AddAsync(organization, record, StaffFileKind.Cv).ConfigureAwait(true);

        // The rows go; their files stay and are untied.
        await this.ExecAsync($"DELETE FROM staff_contract WHERE id = '{contract}'; DELETE FROM staff_event WHERE id = '{entry}'").ConfigureAwait(true);
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file WHERE contract_row_id IS NULL AND event_row_id IS NULL").ConfigureAwait(true));

        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        StaffFileService service = this.Service();
        Assert.Equal(OpStatus.Conflict, await service.DeleteAsync(owner, onAnnex).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.ChangeAsync(owner, new StaffFileChangeCommand(onAnnex, 1, StaffFileKind.Degree, "d", default, default)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await this.Records().DeleteAsync(owner, record, await this.RecordVersionAsync(record).ConfigureAwait(true)).ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object o JOIN staff_record_file f ON f.object_id = o.id WHERE o.status = 2").ConfigureAwait(true));
        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.DeleteAsync(owner, onEvent).ConfigureAwait(true));
        await this.DeleteRecordAsync(owner, record).ConfigureAwait(true);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM staff_record_file").ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE status = 3").ConfigureAwait(true));
        Assert.Equal(1L, await this.AuditCountAsync(AuditAction.StaffFileDeleted).ConfigureAwait(true));
        string detail = await this.ScalarAsync<string>($"SELECT detail_json::text FROM audit_log WHERE action = {(int)AuditAction.StaffRecordDeleted}").ConfigureAwait(true);
        Assert.Contains("\"filesCv\": 1", detail, StringComparison.Ordinal);
        Assert.Contains("\"filesDegree\": 1", detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Erasure_TakesTheCvsOnlyWhenALeavingDateIsSet(bool left)
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        _ = await this.AddAsync(organization, record, StaffFileKind.Cv).ConfigureAwait(true);
        _ = await this.AddAsync(organization, record, StaffFileKind.Cv).ConfigureAwait(true);
        _ = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET member_id = '{organization.Member}', leaving_date = {(left ? "current_date" : "NULL")} WHERE id = '{record}'").ConfigureAwait(true);

        // Another organization's leaver with a CV, who is not being erased.
        Organization other = await this.SeedAsync().ConfigureAwait(true);
        Guid foreign = await this.RecordAsync(other).ConfigureAwait(true);
        Guid kept = await this.AddAsync(other, foreign, StaffFileKind.Cv).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET member_id = '{other.Member}', leaving_date = current_date WHERE id = '{foreign}'").ConfigureAwait(true);

        await this.EraseAsync(organization, organization.Member, record).ConfigureAwait(true);
        await this.EraseAsync(organization, organization.Member, record).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE staff_record SET leaving_date = current_date WHERE id = '{record}'").ConfigureAwait(true);
        await this.EraseAsync(organization, organization.Member, record).ConfigureAwait(true);
        // Erasing who uploaded takes nothing.
        await this.EraseAsync(organization, organization.Actor, record).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record_file f JOIN storage_object o ON o.id = f.object_id WHERE f.id = '{kept}' AND o.status = 2").ConfigureAwait(true));
        long gone = left ? 2 : 0;
        Assert.Equal(3 - gone, await this.ScalarAsync<long>($"SELECT count(*) FROM staff_record_file WHERE record_id = '{record}'").ConfigureAwait(true));
        Assert.Equal(gone, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE status = 3").ConfigureAwait(true));
        Assert.Equal(gone, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = 94 AND actor_member_id = '{organization.Actor}' AND target_member_id IS NULL AND target_id = '{record}'").ConfigureAwait(true));
        StaffFileListOutcome list = await this.Service().ListAsync(this.Caller(organization, "owner"), record).ConfigureAwait(true);
        Assert.All(list.Files, static f => Assert.Equal(string.Empty, f.UploaderName));
    }

    [Fact]
    public async Task AbandonedUpload_GoesAfterTheHour_EvenUnderALegalHold_AndAFailedDeletionIsTriedAgain()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid filed = await this.AddAsync(organization, record, StaffFileKind.Degree).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.Service().DeleteAsync(owner, filed).ConfigureAwait(true));
        Guid abandoned = await this.UploadAsync(owner, record).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Id.Value}'").ConfigureAwait(true);
        PostgresStorageObjectDeletionQueue objects = new(_runtime);
        StoragePendingObjectSweeper sweeper = new(objects, new PostgresOrganizationDirectory(_runtime), _inspector, _time, TimeSpan.FromMinutes(1), StorageDomainPolicy.PendingUploadRetention, 100, _log);
        Task<long> Rows() => this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE id = '{abandoned}'");

        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(1L, await Rows().ConfigureAwait(true));

        _time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        _inspector.DeleteFails = true;
        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(1L, await Rows().ConfigureAwait(true));
        Assert.Equal((short)3, await this.ScalarAsync<short>($"SELECT status::smallint FROM storage_object WHERE id = '{abandoned}'").ConfigureAwait(true));

        _inspector.DeleteFails = false;
        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(0L, await Rows().ConfigureAwait(true));

        // The file a manager deleted before the hold still waits.
        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE status = 3").ConfigureAwait(true));
    }

    [Fact]
    public async Task FileName_AppearsNowhereButItsOwnColumn_AndTheExportHoldsNothingOfTheFiles()
    {
        Organization organization = await this.SeedAsync().ConfigureAwait(true);
        Guid record = await this.RecordAsync(organization).ConfigureAwait(true);
        RequestContext owner = this.Caller(organization, "owner");
        Guid file = await this.AddAsync(organization, record, StaffFileKind.HealthCertificate).ConfigureAwait(true);
        StaffFileService service = this.Service();
        Assert.Equal(OpStatus.Ok, (await service.OpenAsync(owner, file).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.ChangeAsync(owner, new StaffFileChangeCommand(file, 1, StaffFileKind.HealthCertificate, Sentinel + "2", default, default)).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE staff_record SET member_id = '{organization.Member}' WHERE id = '{record}'").ConfigureAwait(true);

        // A statement that fails with the name among its values gives away its SQLSTATE only.
        await this.ExecAsync("ALTER TABLE staff_record_file ADD CONSTRAINT refuse_name CHECK (name NOT LIKE '%FAIL%')").ConfigureAwait(true);
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ChangeAsync(owner, new StaffFileChangeCommand(file, 2, StaffFileKind.Other, "SENTINEL-FAIL", default, default))).ConfigureAwait(true);
        Assert.DoesNotContain("SENTINEL", failure.ToString(), StringComparison.Ordinal);

        Assert.DoesNotContain("SENTINEL", _log.Text, StringComparison.Ordinal);
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM audit_log WHERE detail_json::text LIKE '%SENTINEL%'").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM storage_object WHERE original_file_name LIKE '%SENTINEL%' OR object_key LIKE '%SENTINEL%'").ConfigureAwait(true));
        PostgresDataSubjectExportReader export = new(_runtime);
        Assert.Empty(await export.ListExportAttachmentsAsync(organization.Id, new MemberId(organization.Actor)).ConfigureAwait(true));
        Assert.Empty(await export.ListExportAttachmentsAsync(organization.Id, new MemberId(organization.Member)).ConfigureAwait(true));
    }

    [Fact]
    public void ToString_NeverHoldsANameOrALink()
    {
        using Nx.Contracts.Identity.StaffRecords.C2S.CompleteStaffFileUpload completion = new() { Name = Sentinel };
        using Nx.Contracts.Identity.StaffRecords.C2S.ChangeStaffFile change = new() { Name = Sentinel };
        using Nx.Contracts.Identity.StaffRecords.S2C.OpenStaffFileReply reply = new() { Url = Sentinel };
        object[] values =
        [
            new StaffFileCompletion(default, default, StaffFileKind.Cv, Sentinel, default, default),
            new StaffFileChangeCommand(default, 1, StaffFileKind.Cv, Sentinel, default, default),
            new StaffFileDetails(StaffFileKind.Cv, Sentinel, null, null),
            new StaffRecordFile { Id = default, RecordId = default, ObjectId = default, Kind = StaffFileKind.Cv, Name = Sentinel, UploaderId = default, CreatedAt = default },
            new StaffFileLinkOutcome(OpStatus.Ok, Sentinel),
            completion,
            change,
            reply,
        ];

        Assert.All(values, static v => Assert.DoesNotContain("SENTINEL", v.ToString(), StringComparison.Ordinal));
    }

    private StorageService Storage()
    {
        InMemoryChatStore chat = new(_time, _identity, _identity);
        return new StorageService(
            new PostgresStorageObjectStore(_runtime),
            chat,
            chat,
            _identity,
            new HmacKeccakStorageTicketSigner("unit-test-storage-secret-key-2026"),
            _time,
            "http://127.0.0.1:8080",
            TestDependencies.MediaAccess(),
            _inspector,
            new StorageQuota(_usage, _time, ceilingBytes: null),
            _links);
    }

    private StaffFileTransfer Transfer(bool inspector = true)
        => new(new PostgresStorageObjectStore(_runtime), _identity, _time, inspector ? _inspector : null, new StorageQuota(_usage, _time, ceilingBytes: null), _links);

    private StaffFileService Service(bool storeEncrypts = true)
        => new(new PostgresStaffFileStore(_runtime), this.Transfer(), storeEncrypts, _time);

    private StaffRecordService Records()
        => new(new PostgresStaffRecordStore(_runtime), null, new MemberProvisioning(new PostgresMemberDirectory(_runtime), new PostgresOrganizationRoleStore(_runtime), new PostgresOrganizationStore(_runtime), _time), _time, _log.For<StaffRecordService>());

    private async Task<Guid> RecordAsync(Organization organization)
    {
        Guid record = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await this.Records().CreateAsync(this.Caller(organization, "owner"), record, "Nguyễn Văn A", string.Empty).ConfigureAwait(false));
        return record;
    }

    private async Task DeleteRecordAsync(RequestContext owner, Guid record)
        => Assert.Equal(OpStatus.Ok, await this.Records().DeleteAsync(owner, record, await this.RecordVersionAsync(record).ConfigureAwait(false)).ConfigureAwait(false));

    private async Task<Guid> UploadAsync(RequestContext caller, Guid record)
    {
        _inspector.Probe = new StoredObjectProbe(StoredObjectProbeStatus.Found, 10, Pdf);
        RequestObjectUploadLinkOutcome upload = await this.Service().RequestUploadAsync(caller, record, Pdf, 10).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, upload.Status);
        return upload.ObjectId.Value;
    }

    private async Task<Guid> AddAsync(Organization organization, Guid record, StaffFileKind kind, Guid contractRow = default, Guid eventRow = default)
    {
        RequestContext owner = this.Caller(organization, "owner");
        Guid upload = await this.UploadAsync(owner, record).ConfigureAwait(false);
        (OpStatus status, Guid file) = await this.Service()
            .CompleteUploadAsync(owner, new StaffFileCompletion(record, upload, kind, Sentinel, contractRow, eventRow)).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        return file;
    }

    private async Task<Guid> ContractAsync(Organization organization, Guid record, Guid? parent = null)
    {
        Guid row = Guid.CreateVersion7();
        string parentValue = parent is { } p ? $"'{p}'" : "NULL";
        await this.ExecAsync(
            $"INSERT INTO staff_contract (organization_id, record_id, id, contract_type, contract_id, number, signing_date) VALUES ('{organization.Id.Value}', '{record}', '{row}', 2, {parentValue}, 'C', current_date)").ConfigureAwait(false);
        return row;
    }

    private async Task<Guid> EventAsync(Organization organization, Guid record)
    {
        Guid row = Guid.CreateVersion7();
        await this.ExecAsync(
            $"INSERT INTO staff_event (organization_id, record_id, id, kind, event_date, text) VALUES ('{organization.Id.Value}', '{record}', '{row}', 1, current_date, 't')").ConfigureAwait(false);
        return row;
    }

    private async Task EraseAsync(Organization organization, Guid member, Guid record)
    {
        DataSubjectMemberScrub scrub = await new PostgresDataSubjectErasureStore(_runtime)
            .ScrubMemberAsync(
                organization.Id,
                new MemberId(member),
                _time.GetUtcNow(),
                1,
                (recordId, fileId) => AuditLogEntry.Create(
                    organization.Id,
                    new MemberId(organization.Actor),
                    AuditAction.StaffFileDeleted,
                    _time.GetUtcNow(),
                    detailJson: AuditDetail.StaffFile(fileId, StaffFileKind.Cv),
                    targetKind: AuditTargetKind.StaffRecord,
                    targetId: recordId))
            .ConfigureAwait(false);
        Assert.False(scrub.Refused);
        Assert.NotEqual(Guid.Empty, record);
    }

    private RequestContext Caller(Organization organization, string who, Guid? member = null)
    {
        IReadOnlyList<OrganizationRoleDefinition> system = SystemRoleCatalog.CreateSystemRoles(organization.Id, DateTimeOffset.UnixEpoch);
        OrganizationRoleDefinition held = who.StartsWith("hr:", StringComparison.Ordinal)
            ? new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organization.Id,
                Slug = "hr",
                DisplayName = "HR",
                Priority = 100,
                AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
                Permissions = [.. who[3..].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(static n => "staff.record." + n)],
                CreatedAt = DateTimeOffset.UnixEpoch,
            }
            : system.Single(r => r.Slug.Equals(who, StringComparison.OrdinalIgnoreCase));

        return new RequestContext(
            organization.Id,
            new MemberId(member ?? organization.Actor),
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            default,
            EffectivePermissionSet.FromDefinitions([held]),
            0,
            1,
            CancellationToken.None);
    }

    private async Task<Organization> SeedAsync()
    {
        OrganizationId id = OrganizationId.NewVersion7();
        Organization organization = new(id, Guid.CreateVersion7(), Guid.CreateVersion7());
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{id.Value}', 'o-{id.Value:N}', 'Organization', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{id.Value}', '{organization.Actor}', 'Actor', 1, 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{id.Value}', '{organization.Member}', 'Member', 1, 1);
            """).ConfigureAwait(false);
        await _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = id.Value.ToString("N"),
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(false);
        foreach (Guid member in new[] { organization.Actor, organization.Member })
        {
            await _identity.CreateProvisionedMemberAsync(
                id,
                new MemberRecord
                {
                    OrganizationId = id,
                    Id = new MemberId(member),
                    DisplayName = "Member",
                    EmailNormalized = $"{member:N}@example.com",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "test-hash",
                    CreatedAt = _time.GetUtcNow(),
                },
                [new MemberRoleAssignment(RoleId.NewVersion7(), null)],
                AuditLogEntry.Create(id, new MemberId(member), AuditAction.MemberProvisioned, _time.GetUtcNow())).ConfigureAwait(false);
        }

        return organization;
    }

    private Task<long> RecordVersionAsync(Guid record)
        => this.ScalarAsync<long>($"SELECT version FROM staff_record WHERE id = '{record}'");

    private Task<bool> RemovableAsync(Guid record)
        => this.ScalarAsync<bool>($"SELECT removable_as_mistake FROM staff_record WHERE id = '{record}'");

    private Task<long> AuditCountAsync(AuditAction action)
        => this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE action = {(int)action}");

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        using NpgsqlCommand command = _admin.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private sealed record Organization(OrganizationId Id, Guid Actor, Guid Member);

    private sealed class FakeLinks : IStorageLinkIssuer
    {
        public const string Url = "https://store.example.com/bucket/k?X-Amz-Signature=1";

        public bool Answers { get; set; } = true;

        public Func<Task>? OnIssue { get; set; }

        public List<StoragePresignTicket> Asked { get; } = [];

        public async Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct)
        {
            lock (this.Asked)
            {
                this.Asked.Add(ticket);
            }

            if (ticket.Method == StoragePresignMethod.Get && this.OnIssue is { } during)
            {
                this.OnIssue = null;
                await during().ConfigureAwait(false);
            }

            return this.Answers ? new StorageLink(Url, new Dictionary<string, string>(StringComparer.Ordinal)) : null;
        }
    }

    private sealed class FakeInspector : IStoredObjectClient
    {
        public StoredObjectProbe Probe { get; set; } = new(StoredObjectProbeStatus.Found, 10, Pdf);

        public TaskCompletionSource? Silent { get; set; }

        public bool SilentAtDelete { get; set; }

        public bool DeleteFails { get; set; }

        public int Deleted { get; private set; }

        public async Task<StoredObjectProbe> ProbeAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            if (this.Silent is { } reached && !this.SilentAtDelete)
            {
                _ = reached.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            }

            return this.Probe;
        }

        public async Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            if (this.Silent is { } reached && this.SilentAtDelete)
            {
                _ = reached.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            }

            if (this.DeleteFails)
            {
                return false;
            }

            this.Deleted++;
            return true;
        }
    }

    private sealed class CapturingLog : ILogger
    {
        private readonly StringBuilder _text = new();

        public string Text => _text.ToString();

        public ILogger<T> For<T>() => new Typed<T>(this);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_text)
            {
                _ = _text.AppendLine(formatter(state, exception)).Append(exception);
            }
        }

        private sealed class Typed<T>(CapturingLog inner) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => inner.Log(logLevel, eventId, state, exception, formatter);
        }
    }
}
