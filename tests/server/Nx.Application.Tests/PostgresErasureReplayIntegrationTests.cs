// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// The whole restore path with the real <c>deploy/backup/backup.sh</c>, <c>age</c>, <c>pg_dump</c> and <c>pg_restore</c>
/// inside the db-backup image, which also serves PostgreSQL here: dump, erase, journal, restore the older dump, replay,
/// worker run. Only the S3 client is replaced, by a directory. <c>NX_TEST_DB_BACKUP_IMAGE</c> names an already built
/// image for a machine whose Docker build cannot reach the package mirror.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresErasureReplayIntegrationTests : IAsyncLifetime
{
    private const string Password = "nx_it_replay";
    private const string SenderId = "synthetic-sender-1";
    private const string ForgottenSenderId = "synthetic-sender-2";

    /// <summary>Loads backup.sh as the service runs it and stands a directory in for the bucket.</summary>
    private const string BackupShell = """
        export NX_BACKUP_SOURCE_ONLY=1 NX_BACKUP_S3_BUCKET=bucket NX_BACKUP_SPOOL=/tmp/spool
        export NX_BACKUP_AGE_RECIPIENT="$(age-keygen -y /tmp/age.key)"
        . /usr/local/bin/backup.sh
        s3cli() {
          case "$1 $2" in
            "s3 cp") local to="/tmp/s3/${4#s3://}"; mkdir -p "${to%/*}"; cp "$3" "$to" ;;
            "s3 rm") rm -f "/tmp/s3/${3#s3://}" ;;
            "s3api head-object") wc -c < "/tmp/s3/$4/$6" ;;
            "s3api list-objects-v2") (cd "/tmp/s3/$4" && find . -type f -path "./$6*" | sed 's|^\./||') ;;
          esac
        }

        """;

    private const string JournalFiles = "for f in /tmp/s3/bucket/nx/erasure-journal/*.journal.age; do age -d -i /tmp/age.key \"$f\" || exit 1; done";

    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private IFutureDockerImage? _image;
    private IContainer? _container;
    private NpgsqlDataSource? _dataSource;
    private string? _buildContext;

    public async Task InitializeAsync()
    {
        string? image = Environment.GetEnvironmentVariable("NX_TEST_DB_BACKUP_IMAGE");
        ContainerBuilder builder = new();
        if (string.IsNullOrWhiteSpace(image))
        {
            _buildContext = CopyBuildContext();
            _image = new ImageFromDockerfileBuilder()
                .WithDockerfileDirectory(_buildContext)
                .WithDockerfile("deploy/docker/db-backup.Dockerfile")
                .Build();
            await _image.CreateAsync().ConfigureAwait(false);
            builder = builder.WithImage(_image);
        }
        else
        {
            builder = builder.WithImage(image);
        }

        // This container also serves PostgreSQL, so it runs as the base image's `postgres` user: initdb needs a passwd
        // entry and its own data directory. The service user is covered by tests/deploy/identity-volume.test.sh.
        _container = builder
            .WithCreateParameterModifier(parameters => parameters.User = "postgres")
            .WithEntrypoint("docker-entrypoint.sh")
            .WithCommand("postgres")
            .WithEnvironment("POSTGRES_USER", "nx")
            .WithEnvironment("POSTGRES_PASSWORD", Password)
            .WithEnvironment("POSTGRES_DB", "nx")
            .WithExtraHost("postgres", "127.0.0.1")
            .WithPortBinding(5432, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("pg_isready", "-h", "127.0.0.1", "-U", "nx"))
            .Build();
        await _container.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder connection = new()
        {
            Host = _container.Hostname,
            Port = _container.GetMappedPublicPort(5432),
            Database = "nx",
            Username = "nx",
            Password = Password,
            Pooling = false,
        };
        _dataSource = PostgresDataSourceFactory.Create(connection.ConnectionString);
        await SqlMigrationRunner.MigrateAsync(_dataSource).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
        }

        if (_image is not null)
        {
            await _image.DisposeAsync().ConfigureAwait(false);
        }

        if (_buildContext is not null)
        {
            Directory.Delete(_buildContext, recursive: true);
        }
    }

    [Fact]
    public async Task RestoredOlderDump_ReplayedTwice_ErasesThePersonalDataAgain()
    {
        PostgresIdentityStores stores = new(_dataSource!);
        (OrganizationId organization, MemberId admin, MemberId member) = await this.SeedOrganizationAsync(stores, "replay-a").ConfigureAwait(true);
        (OrganizationId other, MemberId otherAdmin, MemberId otherMember) = await this.SeedOrganizationAsync(stores, "replay-b").ConfigureAwait(true);

        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        Guid group = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 1, 'Zalo', 2, @m)", ("o", organization.Value), ("a", account), ("m", admin.Value)).ConfigureAwait(true);
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'Synthetic Contact')", ("o", organization.Value), ("c", contact)).ConfigureAwait(true);
        foreach ((Guid id, string thread, short kind) in new[] { (conversation, "direct", (short)0), (group, "group", (short)1) })
        {
            await this.ExecAsync("INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES (@o, @v, @a, @c, @t, 1, @k)", ("o", organization.Value), ("v", id), ("a", account), ("c", contact), ("t", thread), ("k", kind)).ConfigureAwait(true);
        }

        await this.AddMessageAsync(organization, conversation, 1, "contact-provider-id", "Synthetic Contact", "contact text").ConfigureAwait(true);
        await this.AddMessageAsync(organization, group, 1, SenderId, "Synthetic Sender", "group text").ConfigureAwait(true);
        await this.AddMessageAsync(organization, group, 2, ForgottenSenderId, "Other Sender", "other group text").ConfigureAwait(true);

        // The daily cycle: the dump that will be restored, and a journal that is still empty.
        _ = await this.ShellAsync("age-keygen -o /tmp/age.key 2>/dev/null").ConfigureAwait(true);
        _ = await this.ShellAsync(BackupShell + "run_cycle scheduled scheduled").ConfigureAwait(true);

        // After the dump: a member nobody in the dump knows, then the erasures.
        (_, _, MemberId lateMember) = await this.SeedOrganizationAsync(stores, "replay-late", organization).ConfigureAwait(true);
        MemberId lateRequester = MemberId.NewVersion7();
        List<DataSubjectRequest> requests =
        [
            Request(organization, lateRequester, DataSubjectRequestKind.MemberErasure) with { SubjectMemberId = member },
            Request(organization, admin, DataSubjectRequestKind.ContactErasure) with { SubjectContactId = contact },
            Request(organization, admin, DataSubjectRequestKind.GroupSenderErasure) with { SubjectChannelAccountId = account, SubjectProviderUserId = SenderId },
            Request(organization, admin, DataSubjectRequestKind.GroupSenderErasure) with { SubjectChannelAccountId = account, SubjectProviderUserId = ForgottenSenderId },
            Request(organization, admin, DataSubjectRequestKind.MemberErasure) with { SubjectMemberId = lateMember },
            Request(other, otherAdmin, DataSubjectRequestKind.MemberErasure) with { SubjectMemberId = otherMember },
        ];
        foreach (DataSubjectRequest request in requests)
        {
            _ = await stores.DataSubjects.Requests.InsertAsync(request, null).ConfigureAwait(true);
        }

        await this.RunWorkerAsync(stores, [organization, other]).ConfigureAwait(true);
        await this.AssertErasedAsync(member, otherMember, contact).ConfigureAwait(true);

        // The second sender's id is gone before any journal is written, as after 48 hours without a working upload.
        await this.ExecAsync("UPDATE data_subject_request SET subject_provider_user_id = NULL WHERE id = @i", ("i", requests[3].Id)).ConfigureAwait(true);
        string journalLog = await this.ShellAsync(BackupShell + "journal_upload force").ConfigureAwait(true);
        Assert.Contains("SUCCESS kind=erasure-journal requests=6", journalLog, StringComparison.Ordinal);
        Assert.DoesNotContain(SenderId, journalLog, StringComparison.Ordinal);

        // Restore the older dump, with the commands of docs/deploy/restore.md.
        NpgsqlConnection.ClearAllPools();
        _ = await this.ShellAsync(
            "age -d -i /tmp/age.key -o /tmp/nx.dump /tmp/s3/bucket/nx/db/scheduled/*.dump.age && dropdb -U nx --force nx && createdb -U nx nx && pg_restore -U nx -d nx --exit-on-error --clean --if-exists < /tmp/nx.dump").ConfigureAwait(true);
        Assert.Equal(SenderId, await this.ScalarAsync<string>("SELECT sender_provider_user_id FROM omni_message WHERE conversation_id = @v AND seq = 1", ("v", group)).ConfigureAwait(true));
        Assert.Equal("Synthetic Contact", await this.ScalarAsync<string>("SELECT display_name FROM omni_contact WHERE id = @c", ("c", contact)).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM data_subject_request").ConfigureAwait(true));

        string first = await this.ShellAsync($"({JournalFiles}) | backup.sh replay -").ConfigureAwait(true);
        string second = await this.ShellAsync($"({JournalFiles}) | backup.sh replay -").ConfigureAwait(true);
        Assert.Contains("replay queued=4 known=0 absent=1 unrepeatable=1", first, StringComparison.Ordinal);
        Assert.Contains($"replay unrepeatable request={requests[3].Id}", first, StringComparison.Ordinal);
        Assert.Contains("replay queued=0 known=4 absent=1 unrepeatable=1", second, StringComparison.Ordinal);
        Assert.DoesNotContain(SenderId, first + second, StringComparison.Ordinal);
        Assert.Equal(4L, await this.ScalarAsync<long>("SELECT count(*) FROM data_subject_request").ConfigureAwait(true));

        ExecResult pending = await this.ExecShellAsync("backup.sh check").ConfigureAwait(true);
        Assert.Equal(1L, pending.ExitCode);
        Assert.Contains("check pending=4 failed=0 blocked=0", pending.Stdout, StringComparison.Ordinal);

        await this.RunWorkerAsync(stores, [organization, other]).ConfigureAwait(true);

        Assert.Contains("check pending=0 failed=0 blocked=0", await this.ShellAsync("backup.sh check").ConfigureAwait(true), StringComparison.Ordinal);
        await this.AssertErasedAsync(member, otherMember, contact).ConfigureAwait(true);
        Assert.NotEqual(SenderId, await this.ScalarAsync<string>("SELECT sender_provider_user_id FROM omni_message WHERE conversation_id = @v AND seq = 1", ("v", group)).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>("SELECT sender_display_name IS NULL FROM omni_message WHERE conversation_id = @v AND seq = 1", ("v", group)).ConfigureAwait(true));

        // A third run, after the worker, has no effect either.
        string third = await this.ShellAsync($"({JournalFiles}) | backup.sh replay -").ConfigureAwait(true);
        Assert.Contains("replay queued=0 known=4 absent=1 unrepeatable=1", third, StringComparison.Ordinal);
    }

    private static DataSubjectRequest Request(OrganizationId organization, MemberId requester, DataSubjectRequestKind kind)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = kind,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = requester,
            RequestedAt = s_now,
            DueAt = s_now.AddDays(15),
            NextAttemptAt = s_now,
        };

    private static string CopyBuildContext()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Nx.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        string context = Directory.CreateTempSubdirectory("nx-db-backup-").FullName;
        foreach (string file in new[] { "deploy/docker/db-backup.Dockerfile", "deploy/backup/backup.sh", "deploy/backup/check-config.sh" })
        {
            string target = Path.Combine(context, file);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(root.FullName, file), target);
        }

        return context;
    }

    private async Task<(OrganizationId Organization, MemberId Admin, MemberId Member)> SeedOrganizationAsync(
        PostgresIdentityStores stores, string slug, OrganizationId? existing = null)
    {
        OrganizationId organization = existing ?? OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        if (existing is null)
        {
            await stores.Organizations.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = organization,
                Slug = slug,
                Name = slug,
                Status = OrganizationStatus.Active,
                CreatedAt = s_now,
            }).ConfigureAwait(false);
            await stores.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        }

        Guid role = await this.ScalarAsync<Guid>("SELECT id FROM organization_role WHERE organization_id = @o ORDER BY priority, id LIMIT 1", ("o", organization.Value)).ConfigureAwait(false);
        MemberId[] members = [MemberId.NewVersion7(), MemberId.NewVersion7()];
        for (int i = 0; i < members.Length; i++)
        {
            MemberId member = members[i];
            await stores.Credentials.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = member,
                    DisplayName = "Synthetic Member",
                    EmailNormalized = $"{slug}-{i}@example.invalid",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                [new MemberRoleAssignment(new RoleId(role), null)],
                new AuditLogEntry
                {
                    OrganizationId = organization,
                    Id = Guid.CreateVersion7(s_now),
                    ActorMemberId = member,
                    TargetMemberId = member,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = s_now,
                }).ConfigureAwait(false);
        }

        return (organization, members[0], members[1]);
    }

    private async Task RunWorkerAsync(PostgresIdentityStores stores, OrganizationId[] organizations)
    {
        // Replayed rows are due from the database clock, so the worker's clock is the real one.
        FakeTimeProvider time = new(DateTimeOffset.UtcNow.AddMinutes(1));
        DataSubjectJobRunner runner = new(
            stores.DataSubjects.Requests,
            stores.DataSubjects.State,
            new DataSubjectExportBuilder(stores.DataSubjects.Exports, time),
            new DataSubjectErasureRunner(stores.DataSubjects.Requests, stores.DataSubjects.State, stores.DataSubjects.Erasure, new NoopRealtime(), time),
            new InMemoryStoredObjectWriter(),
            time,
            new DataSubjectSettings(),
            NullLogger.Instance);
        foreach (OrganizationId organization in organizations)
        {
            while (await runner.RunOnceAsync(organization, CancellationToken.None).ConfigureAwait(false) > 0)
            {
            }
        }
    }

    private async Task AssertErasedAsync(MemberId member, MemberId otherMember, Guid contact)
    {
        foreach (MemberId erased in new[] { member, otherMember })
        {
            Assert.True(await this.ScalarAsync<bool>("SELECT display_name = '' AND email_normalized IS NULL AND password_hash IS NULL FROM member WHERE id = @m", ("m", erased.Value)).ConfigureAwait(false));
        }

        Assert.NotEqual("Synthetic Contact", await this.ScalarAsync<string>("SELECT display_name FROM omni_contact WHERE id = @c", ("c", contact)).ConfigureAwait(false));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message WHERE body = 'contact text'").ConfigureAwait(false));
    }

    private Task<ExecResult> ExecShellAsync(string script) => _container!.ExecAsync(["bash", "-c", "set -o pipefail\n" + script.Replace("\r", string.Empty, StringComparison.Ordinal)]);

    private async Task<string> ShellAsync(string script)
    {
        ExecResult result = await this.ExecShellAsync(script).ConfigureAwait(false);
        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}: {result.Stdout}{result.Stderr}");
        return result.Stdout;
    }

    private Task AddMessageAsync(OrganizationId organization, Guid conversation, long seq, string providerUserId, string displayName, string body)
        => this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, created_at, sender_provider_user_id, sender_display_name) VALUES (@o, @v, @s, @i, 1, @b, 2, now(), @p, @n)",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq),
            ("i", Guid.CreateVersion7()),
            ("b", body),
            ("p", providerUserId),
            ("n", displayName));

    private async Task ExecAsync(string sql, params (string Name, object Value)[] args)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        foreach ((string name, object value) in args)
        {
            _ = cmd.Parameters.AddWithValue(name, value);
        }

        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] args)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        foreach ((string name, object value) in args)
        {
            _ = cmd.Parameters.AddWithValue(name, value);
        }

        object? result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return (T)result!;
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
