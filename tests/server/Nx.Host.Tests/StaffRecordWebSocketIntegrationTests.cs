// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.Security.Hashing;
using Nalix.SDK.Options;
using Npgsql;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Xunit;
using PeopleCursor = Nx.Socket.Identity.PeopleCursor;
using PeoplePage = Nx.Socket.Identity.PeoplePage;

namespace Nx.Host.Tests;

/// <summary>Staff records through the running host: every field of every packet, and the size of the largest detail.</summary>
[Collection("NxHostWebSocket")]
[Trait("Category", "Integration")]
public sealed class StaffRecordWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string Slug = "staff-record-host";

    private readonly PostgresTestDatabase _postgres = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "nx-staff-host-" + Guid.NewGuid().ToString("N"));
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task EveryFieldGoesThereAndBack_AndTheLargestRecordArrives()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(3));
        ushort port = FreeTcpPort();
        byte[] key = new byte[32];
        Array.Fill(key, (byte)7);
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
            StaffRecordKey = Convert.ToBase64String(key),
        };
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            SocketSession owner = await ConnectAsync(new($"ws://127.0.0.1:{port}/ws/"), host, stop.Token).ConfigureAwait(true);
            await using (owner.ConfigureAwait(true))
            {
                (OrganizationId organization, MemberId member) = await this.SeedAsync().ConfigureAwait(true);
                SignInWithPasswordOutcome signIn = await owner.DeviceSessions
                    .SignInWithPasswordAsync(Slug, "owner@sr.vn", Password, Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, signIn.Status);
                await ExerciseAsync(owner.StaffRecords, member.Value, stop.Token).ConfigureAwait(true);
                await this.ReadTheLargestAsync(owner.StaffRecords, organization, stop.Token).ConfigureAwait(true);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }
        }
    }

    // Who is to sign in is given a password; who is not is a record alone, and no password opens it.
    [Fact]
    public async Task SomebodyWithoutASignIn_IsGivenOne_AndSignsInWithItOverTheSocket()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(3));
        ushort port = FreeTcpPort();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
        };
        Uri uri = new($"ws://127.0.0.1:{port}/ws/");
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            SocketSession owner = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
            await using (owner.ConfigureAwait(true))
            {
                (OrganizationId organization, MemberId member) = await this.SeedAsync().ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, (await SignInAsync(owner, "owner@sr.vn", Password).ConfigureAwait(true)).Status);
                long members = await this.CountMembersAsync().ConfigureAwait(true);

                Guid record = Guid.CreateVersion7();
                Assert.Equal(OpStatus.Ok, await owner.StaffRecords.CreateAsync(record, "Trần Thị Thử", "chua.co@sr.vn", stop.Token).ConfigureAwait(true));
                Assert.Equal(members, await this.CountMembersAsync().ConfigureAwait(true));
                foreach (string password in new[] { string.Empty, "x", Password })
                {
                    SocketSession stranger = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
                    await using (stranger.ConfigureAwait(true))
                    {
                        OpStatus unknown = (await SignInAsync(stranger, "khong.ai@sr.vn", password).ConfigureAwait(true)).Status;
                        Assert.NotEqual(OpStatus.Ok, unknown);
                        Assert.Equal(unknown, (await SignInAsync(stranger, "chua.co@sr.vn", password).ConfigureAwait(true)).Status);
                    }
                }

                // Staff nodes and the right to create members, below an administrator's level: a record, but no account.
                _ = await this.GrantHrAsync(organization, member).ConfigureAwait(true);
                SocketSession clerk = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
                await using (clerk.ConfigureAwait(true))
                {
                    Assert.Equal(OpStatus.Ok, (await SignInAsync(clerk, "member@sr.vn", Password).ConfigureAwait(true)).Status);
                    Assert.Equal(OpStatus.Ok, await clerk.StaffRecords.CreateAsync(Guid.CreateVersion7(), "Người Mới", string.Empty, stop.Token).ConfigureAwait(true));
                    SignInGranted refused = await clerk.StaffRecords
                        .GiveSignInAsync(record, 1, new SignInGrant("chua.co@sr.vn", "Thử", Password, false, []), stop.Token)
                        .ConfigureAwait(true);
                    Assert.Equal(OpStatus.Forbidden, refused.Status);
                    Assert.Equal(members, await this.CountMembersAsync().ConfigureAwait(true));
                }

                SignInGranted tooShort = await owner.StaffRecords
                    .GiveSignInAsync(record, 1, new SignInGrant("chua.co@sr.vn", "Thử", "a1", false, []), stop.Token)
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Invalid, tooShort.Status);
                Assert.True(tooShort.MinPasswordLength > 2);
                SignInGranted granted = await owner.StaffRecords
                    .GiveSignInAsync(record, 1, new SignInGrant("chua.co@sr.vn", "Thử", Password, false, []), stop.Token)
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, granted.Status);

                // The account's record and an empty one of the same person become one, and the account still signs in.
                Guid twice = Guid.CreateVersion7();
                Assert.Equal(OpStatus.Ok, await owner.StaffRecords.CreateAsync(twice, "Trần Thị Thử", "rieng@sr.vn", stop.Token).ConfigureAwait(true));
                // Both are empty: the second goes, so the one that has the account is named first.
                Assert.Equal((OpStatus.Ok, record), await owner.StaffRecords.MergeAsync(record, 2, twice, 1, stop.Token).ConfigureAwait(true));
                Assert.Equal((OpStatus.Ok, record), await owner.StaffRecords.EnsureRecordAsync(granted.MemberId, Guid.CreateVersion7(), stop.Token).ConfigureAwait(true));

                (OpStatus listed, Nx.Socket.Identity.PeoplePage? page) = await owner.StaffRecords
                    .ListPeopleAsync(new PeopleQuery(AccountMemberId: granted.MemberId), stop.Token)
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, listed);
                PersonRow person = Assert.Single(page!.People);
                Assert.Equal(
                    (record, granted.MemberId, "chua.co@sr.vn", "Thử"),
                    (person.RecordId, person.AccountMemberId, person.AccountEmail, person.AccountName));
                Assert.Equal(granted.MemberId, person.Account?.MemberId);
                Assert.Null(page.Next);

                SocketSession newcomer = await ConnectAsync(uri, host, stop.Token).ConfigureAwait(true);
                await using (newcomer.ConfigureAwait(true))
                {
                    Assert.Equal(OpStatus.Ok, (await SignInAsync(newcomer, "chua.co@sr.vn", Password).ConfigureAwait(true)).Status);
                }
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }
        }
    }

    private static Task<SignInWithPasswordOutcome> SignInAsync(SocketSession session, string email, string password)
        => session.DeviceSessions.SignInWithPasswordAsync(Slug, email, password, Guid.NewGuid(), "Desktop");

    private async Task<long> CountMembersAsync()
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand("SELECT count(*) FROM member");
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<int> GrantHrAsync(OrganizationId organization, MemberId member)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(
            $"""
            WITH role AS (
                INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, permissions)
                VALUES ('{organization.Value}', gen_random_uuid(), 'clerk', 'Clerk', 120, 1,
                        '{"{"}staff.record.read,staff.record.manage,organization.member.create{"}"}')
                RETURNING id)
            INSERT INTO member_role (organization_id, member_id, role_id)
            SELECT '{organization.Value}', '{member.Value}', id FROM role
            """);
        return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [Fact]
    public void EveryStaffRecordHandler_DemandsEncryption()
    {
        MethodInfo[] handlers = [.. typeof(StaffRecordHandlers)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static m => m.GetCustomAttribute<PacketOpcodeAttribute>() is not null)];

        Assert.Equal(21, handlers.Length);
        Assert.All(handlers, static m => Assert.True(m.GetCustomAttribute<PacketEncryptionAttribute>()?.IsEncrypted, m.Name));
    }

    [Fact]
    public void EveryStaffFileHandler_DemandsEncryption()
    {
        MethodInfo[] handlers = [.. typeof(StaffFileHandlers)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static m => m.GetCustomAttribute<PacketOpcodeAttribute>() is not null)];

        Assert.Equal(7, handlers.Length);
        Assert.All(handlers, static m => Assert.True(m.GetCustomAttribute<PacketEncryptionAttribute>()?.IsEncrypted, m.Name));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData(" TRUE ", true)]
    [InlineData("1", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData(" False", false)]
    [InlineData("0", false)]
    public void StorageEncryptedAtRest_IsYesOnlyForTrueAndOne_AndSaysNothingForAPlainNo(string? value, bool encrypts)
    {
        CapturingLogger log = new();

        Assert.Equal(encrypts, IdentityComposition.ResolveStorageEncryptedAtRest(value, log));
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void StorageEncryptedAtRest_AnyOtherWord_IsNoAndWarnedByNameOnly()
    {
        CapturingLogger log = new();

        Assert.False(IdentityComposition.ResolveStorageEncryptedAtRest("yes-SENTINEL", log));

        string entry = Assert.Single(log.Entries);
        Assert.Contains("[Warning]", entry, StringComparison.Ordinal);
        Assert.Contains("NX_STORAGE_ENCRYPTED_AT_REST", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", entry, StringComparison.Ordinal);
    }

    // Through the running host and the socket client, with a stand-in for the sidecar and its store.
    [Fact]
    public async Task EveryFileFieldGoesThereAndBack()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(3));
        ushort port = FreeTcpPort();
        ushort sidecarPort = FreeTcpPort();
        string sidecar = $"http://127.0.0.1:{sidecarPort}";
        using HttpListener store = new();
        store.Prefixes.Add(sidecar + "/");
        store.Start();
        Task serving = ServeStoreAsync(store, sidecar);
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            PostgresConnectionString = _postgres.GetConnectionString(),
            StorageTicketSecret = "unit-test-storage-secret-key-2026",
            SidecarInternalUrl = sidecar,
            StorageEncryptedAtRest = "true",
        };
        await using HostRuntime unused = Startup.BuildHost(options, NullLogger.Instance);
        Task host = PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, stop);
        try
        {
            SocketSession owner = await ConnectAsync(new($"ws://127.0.0.1:{port}/ws/"), host, stop.Token).ConfigureAwait(true);
            await using (owner.ConfigureAwait(true))
            {
                _ = await this.SeedAsync().ConfigureAwait(true);
                SignInWithPasswordOutcome signIn = await owner.DeviceSessions
                    .SignInWithPasswordAsync(Slug, "owner@sr.vn", Password, Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, signIn.Status);
                await ExerciseFilesAsync(owner.StaffRecords, stop.Token).ConfigureAwait(true);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(true);
            try
            {
                await host.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Stopping is how this test ends the host.
            }

            store.Stop();
            await serving.ConfigureAwait(true);
        }
    }

    private static async Task ExerciseFilesAsync(Nx.Socket.Abstractions.IStaffRecordSocketClient records, CancellationToken ct)
    {
        Guid record = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await records.CreateAsync(record, "Lê Văn A", string.Empty, ct).ConfigureAwait(false));
        StaffContract contract = new(Guid.CreateVersion7(), Guid.Empty, StaffContractType.FixedTerm, "HD-1", 20210405, 20270405);
        Assert.Equal(OpStatus.Ok, await records.SaveContractAsync(record, 1, contract, ct).ConfigureAwait(false));
        StaffEvent training = new(Guid.CreateVersion7(), StaffEventKind.Training, 20220607, "An toàn lao động");
        Assert.Equal(OpStatus.Ok, await records.SaveEventAsync(record, 2, training, ct).ConfigureAwait(false));

        StaffFileUpload upload = await records.RequestFileUploadAsync(record, "Application/PDF", 10, ct).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, upload.Status);
        Assert.NotEqual(Guid.Empty, upload.ObjectId);
        Assert.EndsWith("/object", upload.Url, StringComparison.Ordinal);
        Assert.Equal("application/pdf", upload.ContentType);
        Assert.Equal("*", upload.Headers["If-None-Match"]);

        (OpStatus completed, Guid file) = await records
            .CompleteFileUploadAsync(record, upload.ObjectId, new StaffFileEdit(StaffFileKind.Degree, "bằng.pdf", contract.RowId, Guid.Empty), ct)
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, completed);

        (OpStatus listed, StaffFileList? list) = await records.ListFilesAsync(record, ct).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, listed);
        Assert.True(list!.StoreEncrypts);
        StaffFile row = Assert.Single(list.Files);
        Assert.Equal(
            (file, StaffFileKind.Degree, "bằng.pdf", "application/pdf", 10L, contract.RowId, Guid.Empty, 1L),
            (row.FileId, row.Kind, row.Name, row.ContentType, row.SizeBytes, row.ContractRowId, row.EventRowId, row.Version));
        Assert.Equal("Member", row.UploaderName);
        Assert.InRange(row.CreatedAtUnixMs, DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());

        StaffFileLink opened = await records.OpenFileAsync(file, ct).ConfigureAwait(false);
        StaffFileLink downloaded = await records.DownloadFileAsync(file, ct).ConfigureAwait(false);
        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (opened.Status, downloaded.Status));
        Assert.EndsWith("/object", opened.Url, StringComparison.Ordinal);
        Assert.EndsWith("/object", downloaded.Url, StringComparison.Ordinal);

        StaffFileEdit change = new(StaffFileKind.Other, "khác.pdf", Guid.Empty, training.RowId);
        Assert.Equal(OpStatus.Ok, await records.ChangeFileAsync(file, 1, change, ct).ConfigureAwait(false));
        Assert.Equal(OpStatus.Stale, await records.ChangeFileAsync(file, 1, change, ct).ConfigureAwait(false));
        row = Assert.Single((await records.ListFilesAsync(record, ct).ConfigureAwait(false)).List!.Files);
        Assert.Equal(
            (StaffFileKind.Other, "khác.pdf", Guid.Empty, training.RowId, 2L),
            (row.Kind, row.Name, row.ContractRowId, row.EventRowId, row.Version));

        Assert.Equal(OpStatus.Ok, await records.DeleteFileAsync(file, ct).ConfigureAwait(false));
        Assert.Empty((await records.ListFilesAsync(record, ct).ConfigureAwait(false)).List!.Files);
        Assert.Equal(OpStatus.NotFound, (await records.OpenFileAsync(file, ct).ConfigureAwait(false)).Status);
    }

    // Answers a presign request with a URL of its own, and HEAD on that URL as a 10-byte PDF.
    private static async Task ServeStoreAsync(HttpListener store, string url)
    {
        while (store.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await store.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            if (context.Request.HttpMethod == "POST")
            {
                byte[] body = Encoding.UTF8.GetBytes(
                    $"{{\"url\":\"{url}/object\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"headers\":{{\"If-None-Match\":\"*\"}}}}");
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
            }
            else
            {
                context.Response.ContentType = "application/pdf";
                context.Response.ContentLength64 = 10;
            }

            context.Response.Close();
        }
    }

    [Fact]
    public void TheLargestDetailReply_IsUnderOneMebibyte()
    {
        static string Wide(int length) => new('ệ', length);
        using GetStaffRecordReply reply = new()
        {
            AccountName = Wide(StaffRecordPolicy.MaxName),
            Personal = new()
            {
                Name = Wide(StaffRecordPolicy.MaxName),
                Nationality = Wide(StaffRecordPolicy.MaxText),
                Residence = Wide(StaffRecordPolicy.MaxText),
                Phone = Wide(StaffRecordPolicy.MaxCode),
                EmergencyName = Wide(StaffRecordPolicy.MaxText),
                EmergencyRelation = Wide(StaffRecordPolicy.MaxText),
                EmergencyPhone = Wide(StaffRecordPolicy.MaxCode),
            },
            Papers = new() { IssuePlace = Wide(StaffRecordPolicy.MaxText) },
            Work = new()
            {
                EmployeeCode = Wide(StaffRecordPolicy.MaxCode),
                Position = Wide(StaffRecordPolicy.MaxText),
                Department = Wide(StaffRecordPolicy.MaxText),
                Qualification = Wide(StaffRecordPolicy.MaxText),
                SkillGrade = Wide(StaffRecordPolicy.MaxText),
                ManagerName = Wide(StaffRecordPolicy.MaxName),
            },
            PayInsurance = new() { Bank = Wide(StaffRecordPolicy.MaxText) },
            Leaving = new() { Reason = Wide(StaffRecordPolicy.MaxLongText) },
            Contracts = [.. Enumerable.Range(0, StaffRecordPolicy.MaxContracts).Select(_ => new StaffContractWire { Number = Wide(StaffRecordPolicy.MaxCode) })],
            Pay = [.. Enumerable.Range(0, StaffRecordPolicy.MaxPayRows).Select(_ => new StaffPayWire { PayGrade = Wide(StaffRecordPolicy.MaxText) })],
            Events = [.. Enumerable.Range(0, StaffRecordPolicy.MaxEvents).Select(_ => new StaffEventWire { Text = Wide(StaffRecordPolicy.MaxLongText) })],
            Years = [.. Enumerable.Range(0, StaffRecordPolicy.MaxYears).Select(static _ => new StaffYearWire())],
        };

        Assert.InRange(reply.Serialize().Length, 1, (1024 * 1024) - 1);
    }

    private static async Task ExerciseAsync(Nx.Socket.Abstractions.IStaffRecordSocketClient records, Guid member, CancellationToken ct)
    {
        Guid manager = Guid.CreateVersion7();
        Guid id = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await records.CreateAsync(manager, "Trần Quản Lý", string.Empty, ct).ConfigureAwait(false));
        Assert.Equal(OpStatus.Ok, await records.CreateAsync(id, "Lê Văn A", string.Empty, ct).ConfigureAwait(false));

        long version = 1;
        async Task Saved(Task<OpStatus> write)
        {
            Assert.Equal(OpStatus.Ok, await write.ConfigureAwait(false));
            version++;
        }

        StaffPersonal personal = new("Lê Văn An", MemberGender.Male, 19900203, "Việt Nam", "Huế", "0000001", "Lê Thị B", "Chị", "0000002", "an.rieng@sr.vn");
        await Saved(records.SavePersonalAsync(id, version, personal, ct)).ConfigureAwait(false);
        await Saved(records.SavePapersAsync(id, version, new StaffPapersEdit(StaffPaperKind.Passport, StaffSecretEdit.Set("P000123"), 20200304, "Đà Nẵng", 20300304), ct)).ConfigureAwait(false);
        StaffWork work = new("NV-7", "Kế toán", "Phòng A", 20210405, "Cử nhân", "Bậc 3", manager);
        await Saved(records.SaveWorkAsync(id, version, work, ct)).ConfigureAwait(false);
        await Saved(records.SavePayInsuranceAsync(id, version, new StaffPayInsuranceEdit(StaffSocialInsurance.Yes, 20210506, StaffSecretEdit.Set("T000456"), "Ngân hàng", StaffSecretEdit.Set("A000789")), ct)).ConfigureAwait(false);
        StaffLeaving leaving = new(20260607, "Chuyển nơi ở\ntheo gia đình");
        await Saved(records.SaveLeavingAsync(id, version, leaving, ct)).ConfigureAwait(false);
        await Saved(records.SetAccountAsync(id, version, member, ct)).ConfigureAwait(false);
        StaffContract contract = new(Guid.CreateVersion7(), Guid.Empty, StaffContractType.FixedTerm, "HD-1", 20210405, 20270405);
        StaffContract annex = new(Guid.CreateVersion7(), contract.RowId, StaffContractType.NotGiven, "PL-1", 20220506);
        await Saved(records.SaveContractAsync(id, version, contract, ct)).ConfigureAwait(false);
        await Saved(records.SaveContractAsync(id, version, annex, ct)).ConfigureAwait(false);
        Guid payRow = Guid.CreateVersion7();
        await Saved(records.SavePayAsync(id, version, new StaffPayEdit(payRow, 20210405, StaffValueAction.Set, 12_345_678, "B1"), ct)).ConfigureAwait(false);
        StaffEvent training = new(Guid.CreateVersion7(), StaffEventKind.Training, 20220607, "An toàn lao động");
        await Saved(records.SaveEventAsync(id, version, training, ct)).ConfigureAwait(false);
        StaffYear year = new(Guid.CreateVersion7(), 2025, 125, 405);
        await Saved(records.SaveYearAsync(id, version, year, ct)).ConfigureAwait(false);

        (OpStatus status, StaffRecordSnapshot? read) = await records.GetAsync(id, ct).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
        Assert.NotNull(read);
        Assert.Equal(
            (id, version, StaffProtectionState.Available, member, "Member", false, false),
            (read.RecordId, read.Version, read.Protection, read.AccountMemberId, read.AccountName, read.RemovableAsMistake, read.RetentionOver));
        Assert.Equal(personal, read.Personal);
        Assert.Equal(new StaffPapers(StaffPaperKind.Passport, true, 20200304, "Đà Nẵng", 20300304), read.Papers);
        Assert.Equal(work with { ManagerName = "Trần Quản Lý" }, read.Work);
        Assert.Equal(new StaffPayInsurance(StaffSocialInsurance.Yes, 20210506, true, "Ngân hàng", true), read.PayInsurance);
        Assert.Equal(leaving, read.Leaving);
        Assert.Equal(StaffMissingFields.None, read.Missing);
        (OpStatus found, PeoplePage? named) = await records.ListPeopleAsync(new PeopleQuery(AccountMemberId: member), ct).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, found);
        Assert.Equal(id, Assert.Single(named!.People).RecordId);
        Assert.Equal([contract, annex], read.Contracts);
        Assert.Equal([new StaffPayRow(payRow, 20210405, true, "B1")], read.Pay);
        Assert.Equal([training], read.Events);
        Assert.Equal([year], read.Years);

        (status, PeoplePage? page) = await records.ListPeopleAsync(new PeopleQuery("ke toan", StaffEmploymentFilter.Left), ct).ConfigureAwait(false);
        Assert.Equal((OpStatus.Ok, StaffProtectionState.Available, null), (status, page!.Protection, page.Next));
        PersonRow row = Assert.Single(page.People);
        Assert.Equal(
            (id, member, "Lê Văn An", "NV-7", "Kế toán", "Phòng A", 20260607, 20270405, StaffMissingFields.None),
            (row.RecordId, row.AccountMemberId, row.Name, row.EmployeeCode, row.Position, row.Department, row.LeavingDate, row.ContractExpiry, row.Missing));

        // The accounts without a record are people too; what follows is about the records.
        async Task<IReadOnlyList<PersonRow>> RecordsAsync(PeopleQuery query)
            => [.. (await records.ListPeopleAsync(query, ct).ConfigureAwait(false)).Page!.People.Where(static p => p.RecordId != Guid.Empty)];

        Assert.Empty(await RecordsAsync(new PeopleQuery(RetentionOverOnly: true)).ConfigureAwait(false));
        Assert.Empty(await RecordsAsync(new PeopleQuery(ContractExpiringDays: 1)).ConfigureAwait(false));
        Assert.Equal(manager, Assert.Single(await RecordsAsync(new PeopleQuery(MissingOnly: true)).ConfigureAwait(false)).RecordId);
        Assert.Equal(manager, Assert.Single(await RecordsAsync(new PeopleQuery(After: new PeopleCursor("le van an", id, Guid.Empty))).ConfigureAwait(false)).RecordId);

        Assert.Equal("P000123", (await records.RevealAsync(id, StaffProtectedField.IdNumber, ct).ConfigureAwait(false)).Value);
        Assert.Equal("T000456", (await records.RevealAsync(id, StaffProtectedField.TaxCode, ct).ConfigureAwait(false)).Value);
        Assert.Equal("A000789", (await records.RevealAsync(id, StaffProtectedField.AccountNumber, ct).ConfigureAwait(false)).Value);
        StaffRevealOutcome salaries = await records.RevealAsync(id, StaffProtectedField.Salary, ct).ConfigureAwait(false);
        Assert.Equal([new StaffSalary(payRow, 12_345_678, true)], salaries.Salaries);

        await Saved(records.DeleteRowAsync(id, version, StaffRowKind.Year, year.RowId, ct)).ConfigureAwait(false);
        Assert.Empty((await records.GetAsync(id, ct).ConfigureAwait(false)).Record!.Years);
        Assert.Equal(OpStatus.Stale, await records.DeleteAsync(id, 1, ct).ConfigureAwait(false));
        Assert.Equal(OpStatus.Ok, await records.SetRetentionAsync(24, ct).ConfigureAwait(false));
        Assert.Equal((OpStatus.Ok, 24), await records.GetRetentionAsync(ct).ConfigureAwait(false));
        Assert.Equal(OpStatus.Ok, await records.DeleteAsync(manager, 1, ct).ConfigureAwait(false));
        Assert.Equal(OpStatus.NotFound, (await records.GetAsync(manager, ct).ConfigureAwait(false)).Status);

        // A record with a name only lacks fields, and its detail says which as its row does.
        Guid bare = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await records.CreateAsync(bare, "Chưa đủ", string.Empty, ct).ConfigureAwait(false));
        StaffMissingFields lacking = (await records.GetAsync(bare, ct).ConfigureAwait(false)).Record!.Missing;
        Assert.NotEqual(StaffMissingFields.None, lacking);
        Assert.Equal(lacking, Assert.Single(await RecordsAsync(new PeopleQuery("chua du")).ConfigureAwait(false)).Missing);

        // What is out of bounds is rejected as a packet, before any handler.
        _ = await Assert.ThrowsAsync<RequestRejectedException>(() => records.CreateAsync(Guid.CreateVersion7(), new string('a', 200), string.Empty, ct)).ConfigureAwait(false);
    }

    // Every kind of row at its limit, with text of three bytes a character.
    private async Task ReadTheLargestAsync(Nx.Socket.Abstractions.IStaffRecordSocketClient records, OrganizationId organization, CancellationToken ct)
    {
        Guid id = Guid.CreateVersion7();
        Assert.Equal(OpStatus.Ok, await records.CreateAsync(id, "Lớn", string.Empty, ct).ConfigureAwait(false));
        using NpgsqlCommand command = _dataSource!.CreateCommand(
            $"""
            INSERT INTO staff_event (organization_id, record_id, id, kind, event_date, text)
            SELECT '{organization.Value}', '{id}', gen_random_uuid(), 1, current_date, repeat('ệ', {StaffRecordPolicy.MaxLongText}) FROM generate_series(1, {StaffRecordPolicy.MaxEvents});
            INSERT INTO staff_contract (organization_id, record_id, id, contract_type, number, signing_date)
            SELECT '{organization.Value}', '{id}', gen_random_uuid(), 1, repeat('ệ', {StaffRecordPolicy.MaxCode}), current_date FROM generate_series(1, {StaffRecordPolicy.MaxContracts});
            INSERT INTO staff_pay (organization_id, record_id, id, effective_date, pay_grade)
            SELECT '{organization.Value}', '{id}', gen_random_uuid(), current_date, repeat('ệ', {StaffRecordPolicy.MaxText}) FROM generate_series(1, {StaffRecordPolicy.MaxPayRows});
            INSERT INTO staff_year (organization_id, record_id, id, year)
            SELECT '{organization.Value}', '{id}', gen_random_uuid(), 1900 + g FROM generate_series(1, {StaffRecordPolicy.MaxYears}) g;
            """);
        _ = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        (OpStatus status, StaffRecordSnapshot? read) = await records.GetAsync(id, ct).ConfigureAwait(false);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(
            (StaffRecordPolicy.MaxContracts, StaffRecordPolicy.MaxPayRows, StaffRecordPolicy.MaxEvents, StaffRecordPolicy.MaxYears),
            (read!.Contracts.Count, read.Pay.Count, read.Events.Count, read.Years.Count));
    }

    private async Task<(OrganizationId Organization, MemberId Member)> SeedAsync()
    {
        PostgresIdentityStores store = new(_dataSource!);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId organization = OrganizationId.NewVersion7();
        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = Slug,
            Name = "School",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        _ = await SeedMemberAsync(store, organization, roles, "owner@sr.vn", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
        MemberId member = await SeedMemberAsync(store, organization, roles, "member@sr.vn", OrganizationRole.Member, SystemRoleCatalog.MemberSlug).ConfigureAwait(false);
        return (organization, member);
    }

    private static async Task<MemberId> SeedMemberAsync(
        PostgresIdentityStores store,
        OrganizationId organization,
        IReadOnlyList<OrganizationRoleDefinition> roles,
        string email,
        OrganizationRole summary,
        string slug)
    {
        MemberId member = MemberId.NewVersion7();
        RoleId assigned = default;
        foreach (OrganizationRoleDefinition role in roles)
        {
            if (string.Equals(role.Slug, slug, StringComparison.Ordinal))
            {
                assigned = role.Id;
            }
        }

        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = email,
                Role = summary,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                CreatedAt = DateTimeOffset.UtcNow,
            },
            [new MemberRoleAssignment(assigned, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = DateTimeOffset.UtcNow,
            }).ConfigureAwait(false);
        return member;
    }

    private static async Task<SocketSession> ConnectAsync(Uri uri, Task host, CancellationToken ct)
    {
        while (true)
        {
            if (host.IsCompleted)
            {
                await host.ConfigureAwait(false);
                Assert.Fail("the host stopped before a connection was made");
            }

            ct.ThrowIfCancellationRequested();
            SocketSession? session = null;
            try
            {
                session = new SocketSession(new SocketSessionOptions
                {
                    WebSocketUri = uri,
                    ServerPublicKeyHex = Startup.GetServerPublicKeyHex(),
                    Platform = ClientPlatform.Windows,
                    Build = "test-staff-host",
                });
                if ((await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false)).IsOk)
                {
                    return session;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not listening yet.
            }

            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            await Task.Delay(50, ct).ConfigureAwait(false);
        }
    }

    private static ushort FreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
