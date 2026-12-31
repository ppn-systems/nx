// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>The operator's <c>NX_BOOTSTRAP_ADD_OWNER</c> setting.</summary>
[Trait("Category", "Integration")]
public sealed class BootstrapAddOwnerTests : IAsyncLifetime
{
    private const string Slug = "add-owner-organization";
    private const string FirstEmail = "first@add-owner.example";
    private const string NewEmail = "second@add-owner.example";
    private const string Password = "Add-Owner-Passw0rd!";

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        _ = await this.StartHostAsync(Options(Slug, FirstEmail, addOwner: false)).ConfigureAwait(false);
        _ = await this.StartHostAsync(Options("bystander", FirstEmail, addOwner: false)).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task On_AddsAnOwnerWithoutExpiry_AuditsThisWay_AndWarnsWithoutTheEmail()
    {
        CapturingLogger logger = await this.StartHostAsync(Options(Slug, NewEmail, addOwner: true)).ConfigureAwait(true);

        Assert.Equal(1L, await this.CountAsync(
            $"""
            SELECT count(*) FROM member m
            JOIN member_role mr ON mr.organization_id = m.organization_id AND mr.member_id = m.id
            JOIN organization_role ro ON ro.organization_id = mr.organization_id AND ro.id = mr.role_id
            JOIN audit_log a ON a.organization_id = m.organization_id AND a.target_member_id = m.id
            WHERE m.email_normalized = '{NewEmail}' AND m.status = 2 AND ro.slug = 'owner' AND mr.expires_at IS NULL
              AND a.action = 12 AND a.detail_json->>'via' = 'operatorAddOwner'
            """).ConfigureAwait(true));
        Assert.Equal(1L, await this.MemberCountAsync("bystander").ConfigureAwait(true));
        string warning = Assert.Single(logger.Entries, static e => e.Contains("[Warning]", StringComparison.Ordinal));
        Assert.Contains(HostOptions.AddOwnerVariable, warning, StringComparison.Ordinal);
        Assert.DoesNotContain(NewEmail, logger.Dump(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, logger.Dump(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownSlug_IsAnError_AndCreatesNoOrganization()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => this.StartHostAsync(Options("add-owner-typo", NewEmail, addOwner: true))).ConfigureAwait(true);

        Assert.DoesNotContain(NewEmail, error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, error.ToString(), StringComparison.Ordinal);
        Assert.Equal(2L, await this.CountAsync("SELECT count(*) FROM organization").ConfigureAwait(true));
        Assert.Equal(2L, await this.CountAsync("SELECT count(*) FROM member").ConfigureAwait(true));
    }

    [Fact]
    public async Task TakenEmail_IsAnError()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => this.StartHostAsync(Options(Slug, FirstEmail, addOwner: true))).ConfigureAwait(true);

        Assert.DoesNotContain(FirstEmail, error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, error.ToString(), StringComparison.Ordinal);
        Assert.Equal(1L, await this.MemberCountAsync(Slug).ConfigureAwait(true));
    }

    [Fact]
    public async Task Off_ANewEmailAddsNobody()
    {
        _ = await this.StartHostAsync(Options(Slug, NewEmail, addOwner: false)).ConfigureAwait(true);

        Assert.Equal(1L, await this.MemberCountAsync(Slug).ConfigureAwait(true));
    }

    [Fact]
    public async Task On_WithAMissingValue_IsAnError()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => this.StartHostAsync(new HostOptions { BootstrapOrganizationSlug = Slug, BootstrapOwnerEmail = NewEmail, BootstrapAddOwner = true }))
            .ConfigureAwait(true);

        Assert.Contains("NX_BOOTSTRAP_OWNER_PASSWORD", error.Message, StringComparison.Ordinal);
        Assert.Equal(1L, await this.MemberCountAsync(Slug).ConfigureAwait(true));
    }

    [Fact]
    public async Task StartWithoutThePassword_StillSyncsTheSystemRolesOfTheOrganization()
    {
        const string StaleRoles =
            "SELECT count(*) FROM organization_role r JOIN organization o ON o.id = r.organization_id WHERE o.slug = '" + Slug + "' AND cardinality(r.permissions) = 0 AND r.slug = 'owner'";
        using (NpgsqlCommand stale = _dataSource!.CreateCommand(
            "UPDATE organization_role SET permissions = '{}' WHERE slug = 'owner'"))
        {
            _ = await stale.ExecuteNonQueryAsync().ConfigureAwait(true);
        }

        Assert.Equal(1L, await this.CountAsync(StaleRoles).ConfigureAwait(true));

        _ = await this.StartHostAsync(new HostOptions { BootstrapOrganizationSlug = Slug }).ConfigureAwait(true);

        Assert.Equal(0L, await this.CountAsync(StaleRoles).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    public void Setting_IsOffUnlessTrue(string? raw, bool expected)
        => Assert.Equal(expected, HostOptions.ParseAddOwner(raw));

    [Theory]
    [InlineData("1")]
    [InlineData("yes")]
    public void Setting_RefusesAnyOtherValue(string raw)
        => Assert.Throws<InvalidOperationException>(() => HostOptions.ParseAddOwner(raw));

    private static HostOptions Options(string slug, string email, bool addOwner) => new()
    {
        BootstrapOrganizationSlug = slug,
        BootstrapOwnerEmail = email,
        BootstrapOwnerPassword = Password,
        BootstrapAddOwner = addOwner,
    };

    private async Task<CapturingLogger> StartHostAsync(HostOptions options)
    {
        CapturingLogger logger = new();
        await IdentityComposition.BootstrapAsync(options, PostgresStores.Create(_dataSource!), logger, CancellationToken.None).ConfigureAwait(false);
        return logger;
    }

    private Task<long> MemberCountAsync(string slug)
        => this.CountAsync("SELECT count(*) FROM member m JOIN organization o ON o.id = m.organization_id WHERE o.slug = '" + slug + "'");

    private async Task<long> CountAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
