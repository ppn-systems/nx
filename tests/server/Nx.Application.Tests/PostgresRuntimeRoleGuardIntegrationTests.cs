// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using DotNet.Testcontainers.Containers;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresRuntimeRoleGuardIntegrationTests : IAsyncLifetime
{
    private const string RuntimePassword = "nx_runtime_test";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private string _adminConnectionString = string.Empty;
    private NpgsqlDataSource? _adminDataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _adminConnectionString = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(_adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task RoleScript_CreatesRuntimeRoleThatIsNotPrivileged()
    {
        await this.RunRoleScriptAsync().ConfigureAwait(true);
        await this.RunRoleScriptAsync().ConfigureAwait(true);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand count = new("SELECT count(*) FROM pg_roles WHERE rolname = 'nx_runtime';", conn);
            Assert.Equal(1L, await count.ExecuteScalarAsync().ConfigureAwait(true));

            using NpgsqlCommand flags = new(
                "SELECT rolcanlogin, rolsuper, rolbypassrls, pg_has_role('nx_runtime', 'nx_app', 'MEMBER') FROM pg_roles WHERE rolname = 'nx_runtime';",
                conn);
            NpgsqlDataReader reader = await flags.ExecuteReaderAsync().ConfigureAwait(true);
            await using (reader.ConfigureAwait(true))
            {
                Assert.True(await reader.ReadAsync().ConfigureAwait(true));
                Assert.True(reader.GetBoolean(0));
                Assert.False(reader.GetBoolean(1));
                Assert.False(reader.GetBoolean(2));
                Assert.True(reader.GetBoolean(3));
            }
        }

        NpgsqlDataSource runtime = this.CreateDataSource("nx_runtime", RuntimePassword);
        await using (runtime.ConfigureAwait(true))
        {
            NpgsqlConnection runtimeConn = await runtime.OpenConnectionAsync().ConfigureAwait(true);
            await using (runtimeConn.ConfigureAwait(true))
            {
                using NpgsqlCommand who = new("SELECT current_user;", runtimeConn);
                Assert.Equal("nx_runtime", await who.ExecuteScalarAsync().ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task Inspect_Superuser_IsPrivileged_AndRuntimeRole_IsNot()
    {
        await this.RunRoleScriptAsync().ConfigureAwait(true);
        await this.ExecuteAdminAsync("CREATE ROLE nx_bypass LOGIN PASSWORD 'nx_bypass_test' NOSUPERUSER BYPASSRLS IN ROLE nx_app;").ConfigureAwait(true);

        PostgresRuntimeRoleGuard.RuntimeRoleStatus admin =
            await PostgresRuntimeRoleGuard.InspectAsync(_adminDataSource!).ConfigureAwait(true);
        Assert.True(admin.IsSuperuser);
        Assert.True(admin.IsPrivileged);
        Assert.Equal(new NpgsqlConnectionStringBuilder(_adminConnectionString).Username, admin.RoleName);

        NpgsqlDataSource runtime = this.CreateDataSource("nx_runtime", RuntimePassword);
        await using (runtime.ConfigureAwait(true))
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus status =
                await PostgresRuntimeRoleGuard.InspectAsync(runtime).ConfigureAwait(true);
            Assert.Equal("nx_runtime", status.RoleName);
            Assert.False(status.IsSuperuser);
            Assert.False(status.BypassesRowLevelSecurity);
            Assert.False(status.IsPrivileged);
        }

        NpgsqlDataSource bypass = this.CreateDataSource("nx_bypass", "nx_bypass_test");
        await using (bypass.ConfigureAwait(true))
        {
            PostgresRuntimeRoleGuard.RuntimeRoleStatus status =
                await PostgresRuntimeRoleGuard.InspectAsync(bypass).ConfigureAwait(true);
            Assert.False(status.IsSuperuser);
            Assert.True(status.BypassesRowLevelSecurity);
            Assert.True(status.IsPrivileged);
        }

        Assert.True(PostgresRuntimeRoleGuard.IsDevelopment("Development"));
        Assert.True(PostgresRuntimeRoleGuard.IsDevelopment("development"));
        Assert.False(PostgresRuntimeRoleGuard.IsDevelopment("Production"));
        Assert.False(PostgresRuntimeRoleGuard.IsDevelopment("Staging"));
        Assert.False(PostgresRuntimeRoleGuard.IsDevelopment(null));
        Assert.False(PostgresRuntimeRoleGuard.IsDevelopment(string.Empty));
    }

    [Fact]
    public async Task Inspect_ReturnsRoleNameOnly_NoConnectionDetails()
    {
        await this.RunRoleScriptAsync().ConfigureAwait(true);

        NpgsqlDataSource runtime = this.CreateDataSource("nx_runtime", RuntimePassword);
        await using (runtime.ConfigureAwait(true))
        {
            string text = (await PostgresRuntimeRoleGuard.InspectAsync(runtime).ConfigureAwait(true)).ToString();
            Assert.Contains("nx_runtime", text, StringComparison.Ordinal);
            Assert.DoesNotContain(RuntimePassword + "x", text, StringComparison.Ordinal);
            Assert.DoesNotContain(new NpgsqlConnectionStringBuilder(_adminConnectionString).Password!, text, StringComparison.Ordinal);
            Assert.DoesNotContain(_postgres.Hostname, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RowLevelSecurity_FiltersForRuntimeRole_ButNotForSuperuser()
    {
        await this.RunRoleScriptAsync().ConfigureAwait(true);

        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        foreach (OrganizationId organization in new[] { organizationA, organizationB })
        {
            string id = organization.Value.ToString("D");
            await this.ExecuteAdminAsync(
                $"INSERT INTO organization (id, slug, name, status) VALUES ('{id}', 'organization-{id}', 'Organization', 1);" +
                $"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{id}', '{Guid.CreateVersion7():D}', 'M', 0, 1);")
                .ConfigureAwait(true);
        }

        NpgsqlDataSource runtime = this.CreateDataSource("nx_runtime", RuntimePassword);
        await using (runtime.ConfigureAwait(true))
        {
            OrganizationDbSession session = await OrganizationDbSession.OpenAsync(runtime, organizationA).ConfigureAwait(true);
            await using (session.ConfigureAwait(true))
            {
                using NpgsqlCommand count = new("SELECT count(*) FROM member;", session.Connection);
                Assert.Equal(1L, await count.ExecuteScalarAsync().ConfigureAwait(true));

                using NpgsqlCommand ids = new("SELECT DISTINCT organization_id FROM member;", session.Connection);
                Assert.Equal(organizationA.Value, (Guid)(await ids.ExecuteScalarAsync().ConfigureAwait(true))!);
            }

            NpgsqlConnection noContext = await runtime.OpenConnectionAsync().ConfigureAwait(true);
            await using (noContext.ConfigureAwait(true))
            {
                using NpgsqlCommand cmd = new("SELECT count(*) FROM member;", noContext);
                _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
            }
        }

        NpgsqlConnection admin = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM member;", admin);
            Assert.Equal(2L, await cmd.ExecuteScalarAsync().ConfigureAwait(true));
        }
    }

    private NpgsqlDataSource CreateDataSource(string user, string password)
    {
        NpgsqlConnectionStringBuilder builder = new(_adminConnectionString)
        {
            Username = user,
            Password = password,
        };
        return PostgresDataSourceFactory.Create(builder.ConnectionString);
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task RunRoleScriptAsync()
    {
        string script = await File.ReadAllTextAsync(FindRoleScript()).ConfigureAwait(false);
        string prefixed = string.Create(CultureInfo.InvariantCulture, $"\\set pw '{RuntimePassword}'\n{script}");
        ExecResult result = await _postgres.ExecScriptAsync(prefixed).ConfigureAwait(false);
        Assert.True(result.ExitCode == 0, result.Stderr);
    }

    private static string FindRoleScript()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(dir.FullName, "deploy")))
            {
                return Path.Combine(dir.FullName, "deploy", "postgres", "runtime-role.sql");
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Repository root (AGENTS.md + deploy/) not found.");
    }
}
