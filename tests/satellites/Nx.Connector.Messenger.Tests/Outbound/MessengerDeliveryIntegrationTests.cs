// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>The Messenger sender over the real outbound queue and account stores, as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class MessengerDeliveryIntegrationTests : IAsyncLifetime, IDisposable
{
    private static readonly DateTimeOffset s_connected = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeGraphHandler _graph = new();
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresChannelAccountStore _accounts = null!;
    private PostgresAccessTokenAccountStore _tokenAccounts = null!;
    private PostgresOutboundJobStore _jobs = null!;
    private OrganizationId _organization;
    private MemberId _owner;
    private readonly Guid _account = Guid.CreateVersion7();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
        await this.ExecuteAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _accounts = new PostgresChannelAccountStore(_runtimeDataSource);
        _tokenAccounts = new PostgresAccessTokenAccountStore(_runtimeDataSource);
        _jobs = new PostgresOutboundJobStore(_runtimeDataSource);
        await this.SeedOrganizationAsync().ConfigureAwait(false);
        await this.ConnectAsync("first-token", s_connected, replaces: false).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _graph.Dispose();
        _protector.Dispose();
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ReplyThatNeverLeft_IsTriedAgainBehindTheSendFence_AndSentExactlyOnce()
    {
        Guid job = await this.QueueReplyAsync("7001").ConfigureAwait(true);
        _graph.EnqueueThrow(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        await this.DeliverAsync().ConfigureAwait(true);

        Assert.Equal("1|1|transport_error|unfenced", await this.DescribeAsync(job).ConfigureAwait(true));
        string fenced = string.Empty;
        _graph.Enqueue(async (_, _) =>
        {
            fenced = await this.DescribeAsync(job).ConfigureAwait(false);
            return Delivered();
        });
        await this.ExecuteAsync("UPDATE omni_outbound_job SET due_at = now()").ConfigureAwait(true);
        await this.DeliverAsync().ConfigureAwait(true);
        await this.DeliverAsync().ConfigureAwait(true);

        Assert.EndsWith("|fenced", fenced, StringComparison.Ordinal);
        Assert.Equal("3|2||fenced", await this.DescribeAsync(job).ConfigureAwait(true));
        Assert.Equal(2, _graph.Requests.Count);
    }

    [Fact]
    public async Task OldTokenRejectedAfterAReconnect_LeavesTheAccountActive_AndSendsTheRestWithTheNewToken()
    {
        Guid first = await this.QueueReplyAsync("7001").ConfigureAwait(true);
        Guid second = await this.QueueReplyAsync("7002").ConfigureAwait(true);
        _graph.Enqueue(async (_, _) =>
        {
            await this.ConnectAsync("second-token", s_connected.AddMinutes(1), replaces: true).ConfigureAwait(false);
            return Rejected();
        });
        _graph.Enqueue((_, _) => Task.FromResult(Delivered()));

        await this.DeliverAsync().ConfigureAwait(true);

        Assert.Equal(["Bearer first-token", "Bearer second-token"], _graph.Requests.Select(static r => r.Authorization));
        Assert.Equal(ChannelAccountState.Active, await this.StateAsync().ConfigureAwait(true));
        Assert.Equal("4|1|auth_expired|unfenced", await this.DescribeAsync(first).ConfigureAwait(true));
        Assert.Equal("3|1||fenced", await this.DescribeAsync(second).ConfigureAwait(true));
    }

    [Fact]
    public async Task OldTokenRejectedAfterADisconnect_LeavesTheAccountDisabled()
    {
        _ = await this.QueueReplyAsync("7001").ConfigureAwait(true);
        Guid second = await this.QueueReplyAsync("7002").ConfigureAwait(true);
        _graph.Enqueue(async (_, _) =>
        {
            _ = await _tokenAccounts.DisconnectAccessTokenAccountAsync(_organization, ChannelKind.FacebookPage, _account, _owner, s_connected.AddMinutes(1), CancellationToken.None).ConfigureAwait(false);
            return Rejected();
        });

        await this.DeliverAsync().ConfigureAwait(true);

        _ = Assert.Single(_graph.Requests);
        Assert.Equal(ChannelAccountState.Disabled, await this.StateAsync().ConfigureAwait(true));
        Assert.Equal("4|1|account_not_active|unfenced", await this.DescribeAsync(second).ConfigureAwait(true));
    }

    [Fact]
    public async Task RejectedTokenOfAnUnchangedAccount_AsksForANewLogin()
    {
        _ = await this.QueueReplyAsync("7001").ConfigureAwait(true);
        _graph.Enqueue((_, _) => Task.FromResult(Rejected()));

        await this.DeliverAsync().ConfigureAwait(true);

        ChannelAccountRecord account = (await _accounts.GetChannelAccountAsync(_organization, _account).ConfigureAwait(true))!;
        Assert.Equal(ChannelAccountState.NeedsRelogin, account.State);
        Assert.Equal("auth_expired", account.StateReason);
        _ = Assert.NotNull(account.DownSince);
    }

    [Fact]
    public async Task ExpireWrite_IsOfTheOwningOrganizationAndOfTheSameConnectionOnly()
    {
        DateTimeOffset? connectedAt = (await _accounts.GetChannelAccountAsync(_organization, _account).ConfigureAwait(true))!.LastConnectedAt;

        Assert.False(await _accounts.TryExpireChannelAccountAsync(OrganizationId.NewVersion7(), _account, connectedAt, "auth_expired").ConfigureAwait(true));
        Assert.False(await _accounts.TryExpireChannelAccountAsync(_organization, _account, connectedAt!.Value.AddSeconds(-1), "auth_expired").ConfigureAwait(true));
        Assert.False(await _accounts.TryExpireChannelAccountAsync(_organization, _account, null, "auth_expired").ConfigureAwait(true));
        Assert.Equal(ChannelAccountState.Active, await this.StateAsync().ConfigureAwait(true));
        Assert.True(await _accounts.TryExpireChannelAccountAsync(_organization, _account, connectedAt, "auth_expired").ConfigureAwait(true));
        Assert.Equal(ChannelAccountState.NeedsRelogin, await this.StateAsync().ConfigureAwait(true));
    }

    private static HttpResponseMessage Delivered()
        => new(HttpStatusCode.OK) { Content = new StringContent("{\"message_id\":\"m_" + Guid.CreateVersion7().ToString("N") + "\"}", Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Rejected()
        => new(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"code\":190}}", Encoding.UTF8, "application/json") };

    private async Task DeliverAsync()
    {
        using HttpClient http = TestData.Http(_graph);
        MessengerGraphClient client = new(http, "v21.0", NullLogger.Instance);
        MessengerOutboundDelivery sender = new(_jobs, _accounts, client, TestData.Options(), TimeProvider.System, NullLogger.Instance, TestData.MediaGate, _protector);
        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(false);
    }

    private async Task<ChannelAccountState> StateAsync()
        => (await _accounts.GetChannelAccountAsync(_organization, _account).ConfigureAwait(false))!.State;

    // state|attempts|last_error|fence of one job.
    private async Task<string> DescribeAsync(Guid jobId)
    {
        NpgsqlConnection connection = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(
                "SELECT concat_ws('|', state, attempts, last_error, CASE WHEN send_started_at IS NULL THEN 'unfenced' ELSE 'fenced' END) FROM omni_outbound_job WHERE id = $1",
                connection);
            _ = command.Parameters.AddWithValue(jobId);
            return (string)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        NpgsqlConnection connection = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private Task ConnectAsync(string token, DateTimeOffset at, bool replaces)
        => _tokenAccounts.ConnectAccessTokenAccountAsync(
            new ChannelAccountRecord
            {
                OrganizationId = _organization,
                Id = _account,
                Kind = ChannelKind.FacebookPage,
                DisplayName = "Shop Page",
                ExternalAccountUid = TestData.PageId,
                State = ChannelAccountState.Active,
                CreatedByMemberId = _owner,
            },
            _protector.Protect(_organization, _account, token),
            _owner,
            at,
            replaces);

    // A customer writes, so there is a conversation, and an agent's reply is queued in it.
    private async Task<Guid> QueueReplyAsync(string psid)
    {
        ApplyInboundResult inbound = await new PostgresInboundMessageStore(_runtimeDataSource!).ApplyInboundMessageAsync(
            _organization,
            new InboundMessageInput
            {
                ChannelAccountId = _account,
                ProviderThreadId = psid,
                ProviderUserId = psid,
                DisplayName = "Customer",
                ProviderMessageId = "mid-" + psid,
                Body = "hi",
                SentAt = DateTimeOffset.UtcNow,
            }).ConfigureAwait(false);
        AppendOutboundResult? reply = await new PostgresOutboundMessageStore(_runtimeDataSource!)
            .AppendOutboundMessageAsync(_organization, inbound.ConversationId, Guid.CreateVersion7(), _owner, "reply", null, null, false, [])
            .ConfigureAwait(false);
        return reply!.Value.JobId!.Value;
    }

    private async Task SeedOrganizationAsync()
    {
        PostgresIdentityStores identity = new(_runtimeDataSource!);
        _organization = OrganizationId.NewVersion7();
        _owner = MemberId.NewVersion7();
        await identity.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = "fb-delivery",
            Name = "fb-delivery",
            Status = OrganizationStatus.Active,
            CreatedAt = s_connected,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, s_connected);
        await identity.Roles.EnsureSystemRolesSeededAsync(_organization, roles).ConfigureAwait(false);
        await identity.Credentials.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = _owner,
                DisplayName = "Owner",
                EmailNormalized = "owner@example.com",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_connected,
            },
            [new MemberRoleAssignment(new RoleId(roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id.Value), null)],
            AuditLogEntry.Create(_organization, null, AuditAction.MemberProvisioned, s_connected, targetMemberId: _owner)).ConfigureAwait(false);
    }
}
