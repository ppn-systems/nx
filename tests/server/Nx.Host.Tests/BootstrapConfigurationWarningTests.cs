// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>A skipped first-organization bootstrap warns only while nobody could sign in.</summary>
[Trait("Category", "Integration")]
public sealed class BootstrapConfigurationWarningTests : IAsyncLifetime
{
    private const string Email = "owner@bootstrap-warning.example";
    private const string Password = "Bootstrap-Warning-Passw0rd!";

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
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
    public async Task FreshDatabase_WithoutBootstrapVariables_WarnsWithEveryMissingName()
    {
        string log = await this.BootstrapAsync(new HostOptions()).ConfigureAwait(true);

        Assert.Contains("[Warning]", log, StringComparison.Ordinal);
        Assert.Contains(
            "Missing variables: NX_BOOTSTRAP_ORGANIZATION_SLUG, NX_BOOTSTRAP_OWNER_EMAIL, NX_BOOTSTRAP_OWNER_PASSWORD.",
            log,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FreshDatabase_WithPartialVariables_NamesOnlyTheMissingOne_AndNeverAValue()
    {
        string log = await this.BootstrapAsync(new HostOptions
        {
            BootstrapOrganizationSlug = "warning-organization",
            BootstrapOwnerEmail = Email,
        }).ConfigureAwait(true);

        Assert.Contains("Missing variables: NX_BOOTSTRAP_OWNER_PASSWORD.", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, log, StringComparison.Ordinal);
        Assert.DoesNotContain("warning-organization", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExistingOrganization_WithoutBootstrapVariables_DoesNotWarn()
    {
        string first = await this.BootstrapAsync(new HostOptions
        {
            BootstrapOrganizationSlug = "warning-organization",
            BootstrapOwnerEmail = Email,
            BootstrapOwnerPassword = Password,
        }).ConfigureAwait(true);
        string second = await this.BootstrapAsync(new HostOptions()).ConfigureAwait(true);

        Assert.Equal(string.Empty, first);
        Assert.Equal(string.Empty, second);
    }

    private async Task<string> BootstrapAsync(HostOptions options)
    {
        CapturingLogger logger = new();
        await IdentityComposition.BootstrapAsync(options, PostgresStores.Create(_dataSource!), logger, CancellationToken.None).ConfigureAwait(false);
        return logger.Dump();
    }
}
