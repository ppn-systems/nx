// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

/// <summary>Who accepted the warning before a sign-in, and which version, as PostgreSQL keeps it under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class ChannelWarningAcceptanceIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));
    private readonly PostgresTestDatabase _postgres = new();
    private readonly InMemoryIdentityStore _members = new();
    private readonly InMemoryOmnichannelStore _accounts = new();

    private NpgsqlDataSource? _runtime;
    private PostgresConnectorCommandStore? _commands;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        NpgsqlConnectionStringBuilder runtime = new(_postgres.GetConnectionString())
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        NpgsqlDataSource admin = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await using (admin.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = admin.CreateCommand(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _commands = new PostgresConnectorCommandStore(_runtime, _time);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Acceptance_OutlivesTheResultOfTheConnectorAndTheRetentionOfTheCommand()
    {
        RequestContext admin = await this.SeedAdminAsync("warning-kept").ConfigureAwait(true);
        DateTimeOffset acceptedAt = _time.GetUtcNow();
        Guid login = await this.StartAsync(admin).ConfigureAwait(true);

        await _commands!.UpdateConnectorCommandAsync(admin.OrganizationId, login, ConnectorCommandState.Succeeded, "{\"status\":\"connected\"}").ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(40));
        Assert.Equal(1, await new PostgresRetentionStore(_runtime!).PurgeConnectorCommandsAsync(admin.OrganizationId, _time.GetUtcNow().AddDays(-30), 10).ConfigureAwait(true));
        Assert.Null(await _commands.GetConnectorCommandAsync(admin.OrganizationId, login).ConfigureAwait(true));

        AuditLogEntry row = Assert.Single(await this.AcceptancesAsync(admin.OrganizationId).ConfigureAwait(true));
        Assert.Equal(admin.MemberId, row.ActorMemberId);
        Assert.Equal(acceptedAt, row.CreatedAt);
        using JsonDocument detail = JsonDocument.Parse(row.DetailJson!);
        Assert.Equal(ChannelAccountService.QrLoginWarningVersion, detail.RootElement.GetProperty("warningVersion").GetInt32());
        Assert.Equal((int)ChannelKind.ZaloPersonal, detail.RootElement.GetProperty("channelKind").GetInt32());
    }

    [Fact]
    public async Task Acceptance_OfOneOrganization_IsNotSeenByAnother()
    {
        RequestContext a = await this.SeedAdminAsync("warning-a").ConfigureAwait(true);
        RequestContext b = await this.SeedAdminAsync("warning-b").ConfigureAwait(true);

        _ = await this.StartAsync(a).ConfigureAwait(true);
        _ = await this.StartAsync(b).ConfigureAwait(true);

        Assert.Equal(a.MemberId, Assert.Single(await this.AcceptancesAsync(a.OrganizationId).ConfigureAwait(true)).ActorMemberId);
        Assert.Equal(b.MemberId, Assert.Single(await this.AcceptancesAsync(b.OrganizationId).ConfigureAwait(true)).ActorMemberId);
    }

    // Each insert is made to fail in turn, by an id that is already taken.
    [Fact]
    public async Task CommandAndAcceptance_AreStoredTogetherOrNotAtAll()
    {
        RequestContext admin = await this.SeedAdminAsync("warning-atomic").ConfigureAwait(true);
        OrganizationId organization = admin.OrganizationId;
        ConnectorCommandRecord first = this.Command(admin);
        AuditLogEntry audit = AuditLogEntry.Create(organization, admin.MemberId, AuditAction.ChannelAccountWarningAccepted, _time.GetUtcNow());
        _ = await _commands!.CreateAuditedConnectorCommandAsync(first, audit).ConfigureAwait(true);

        ConnectorCommandRecord second = this.Command(admin);
        _ = await Assert.ThrowsAsync<PostgresException>(() => _commands.CreateAuditedConnectorCommandAsync(second, audit)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<PostgresException>(() => _commands.CreateAuditedConnectorCommandAsync(
            first,
            AuditLogEntry.Create(organization, admin.MemberId, AuditAction.ChannelAccountWarningAccepted, _time.GetUtcNow()))).ConfigureAwait(true);

        Assert.Null(await _commands.GetConnectorCommandAsync(organization, second.Id).ConfigureAwait(true));
        Assert.Equal(audit.Id, Assert.Single(await this.AcceptancesAsync(organization).ConfigureAwait(true)).Id);
    }

    private ConnectorCommandRecord Command(RequestContext admin)
        => new()
        {
            OrganizationId = admin.OrganizationId,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = admin.MemberId,
            ExpiresAt = _time.GetUtcNow().AddMinutes(3),
        };

    private async Task<Guid> StartAsync(RequestContext admin)
    {
        ChannelAccountService service = new(
            _accounts,
            _commands!,
            new CallerAccessGuard(_members, _accounts),
            _time,
            NullLogger.Instance,
            _accounts,
            _accounts);
        StartQrLoginResult result = await service.StartQrLoginAsync(admin, ChannelKind.ZaloPersonal, Guid.Empty, Guid.Empty).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, result.Status);
        return result.LoginId;
    }

    private async Task<AuditLogEntry[]> AcceptancesAsync(OrganizationId organization)
    {
        AuditLogPage page = await new PostgresAuditLogReader(_runtime!)
            .ListAuditLogAsync(organization, new AuditLogQuery { Actions = [AuditAction.ChannelAccountWarningAccepted], Limit = 10, CountCap = 10 })
            .ConfigureAwait(false);
        return [.. page.Items.Select(static item => item.Entry)];
    }

    // The member exists in PostgreSQL, which the rows refer to, and in the directory the permission gate asks.
    private async Task<RequestContext> SeedAdminAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        PostgresIdentityStores identity = new(_runtime!);
        await identity.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(false);

        MemberRecord record = new()
        {
            OrganizationId = organization,
            Id = member,
            DisplayName = "Admin",
            EmailNormalized = $"{slug}@example.test",
            PasswordHash = "unused",
            Role = OrganizationRole.Member,
            Status = MemberStatus.Active,
            CreatedAt = _time.GetUtcNow(),
        };
        AuditLogEntry provisioned = AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, _time.GetUtcNow(), targetMemberId: member);
        await identity.Credentials.CreateProvisionedMemberAsync(organization, record, [], provisioned).ConfigureAwait(false);
        await _members.CreateProvisionedMemberAsync(organization, record, [], provisioned).ConfigureAwait(false);

        return new RequestContext
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [Permissions.OmnichannelChannelAccountManage],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
    }
}
