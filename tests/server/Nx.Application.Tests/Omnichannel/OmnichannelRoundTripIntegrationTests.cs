// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel;

/// <summary>
/// Pins the round trips of the customer message paths, measured on a test-local TCP relay, and what the joined and batched
/// statements behind them answer.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class OmnichannelRoundTripIntegrationTests : IAsyncLifetime
{
    private const string Thread = "trip-thread";

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresOmnichannelTestStores _stores = null!;
    private PostgresRoutingSettingsStore _settings = null!;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _agent;
    private Guid _account;
    private Guid _conversation;
    private int _sent;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_relayed);
        _settings = new PostgresRoutingSettingsStore(_relayed);

        (OrganizationId organizationA, List<MemberId> members) = await _harness.SeedOrganizationAsync("trip-a", 2).ConfigureAwait(false);
        (OrganizationId organizationB, _) = await _harness.SeedOrganizationAsync("trip-b", 1).ConfigureAwait(false);
        _organizationA = organizationA;
        _organizationB = organizationB;
        _agent = members[0];

        _account = Guid.CreateVersion7();
        _ = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = _organizationA,
            Id = _account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _agent,
        }).ConfigureAwait(false);

        _conversation = (await this.ReceiveAsync("Lan", "xin chào").ConfigureAwait(false)).ConversationId;
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    // ---- Round trips. ----

    [Fact]
    public async Task InboundMessage_FromAKnownCustomerWithNameAndPhone_CostsEightTurns()
    {
        int turns = await this.MeasureTurnsAsync(() => this.ReceiveAsync($"Lan {_sent}", "gọi 0912 345 678")).ConfigureAwait(true);

        Assert.Equal(8, turns);
    }

    [Fact]
    public async Task DeliveryChange_ReadingTheMessageAndItsAudience_CostsFourTurns()
    {
        AudienceResolver audience = new(_stores.Conversations, _settings);

        int turns = await this.MeasureTurnsAsync(async () =>
        {
            _ = await _stores.Messages.GetMessageBySeqAsync(_organizationA, _conversation, 1).ConfigureAwait(false);
            _ = await audience.ResolveAsync(_organizationA, _conversation).ConfigureAwait(false);
        }).ConfigureAwait(true);

        Assert.Equal(4, turns);
    }

    [Fact]
    public async Task SyncConversation_ByAnAgentWithoutAssign_CostsSixTurns()
    {
        ConversationSyncService sync = new(
            _stores.Conversations,
            _stores.Messages,
            new PostgresGroupParticipantStore(_relayed),
            new CallerAccessGuard(new PostgresMemberDirectory(_relayed), _stores.Conversations));
        RequestContext context = this.Agent();

        int turns = await this.MeasureTurnsAsync(async () =>
            Assert.Equal(OpStatus.Ok, (await sync.SyncConversationAsync(context, _conversation, 0, 10).ConfigureAwait(false)).Status)).ConfigureAwait(true);

        Assert.Equal(6, turns);
    }

    // ---- What the joined read answers. ----

    [Fact]
    public async Task RoutedConversation_WithoutASettingsRow_HasTheDefaultsAndTheSameConversation()
    {
        RoutedConversation routed = (await _stores.Conversations.GetRoutedConversationAsync(_organizationA, _conversation).ConfigureAwait(true))!;

        RoutingSettings defaults = RoutingSettings.CreateDefault(_account);
        Assert.Equal((defaults.Visibility, defaults.Mode, defaults.AutoAssignFirstReplier), (routed.Visibility, routed.Mode, routed.AutoAssignFirstReplier));
        ConversationRecord plain = (await _stores.Conversations.GetConversationAsync(_organizationA, _conversation).ConfigureAwait(true))!;
        Assert.Equivalent(plain, routed.Conversation, strict: true);
    }

    [Fact]
    public async Task RoutedConversation_WithASettingsRow_HasItsValues()
    {
        _ = await _settings.SaveSettingsAsync(
            _organizationA,
            new RoutingSettings { ChannelAccountId = _account, Visibility = VisibilityMode.AssignedOnly, Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = false },
            [],
            false,
            _agent).ConfigureAwait(true);

        RoutedConversation routed = (await _stores.Conversations.GetRoutedConversationAsync(_organizationA, _conversation).ConfigureAwait(true))!;

        Assert.Equal((VisibilityMode.AssignedOnly, RoutingMode.SelfClaim, false), (routed.Visibility, routed.Mode, routed.AutoAssignFirstReplier));
    }

    [Fact]
    public async Task RoutedConversation_OfAnotherOrganizationOrUnknown_IsNull()
    {
        Assert.Null(await _stores.Conversations.GetRoutedConversationAsync(_organizationB, _conversation).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.GetRoutedConversationAsync(_organizationA, Guid.CreateVersion7()).ConfigureAwait(true));
    }

    // ---- What the batched contact writes report and store. ----

    [Theory]
    [InlineData("Lan Anh", "không có số", true, "")]
    [InlineData("Lan", "số 0912 345 678", true, "0912345678")]
    [InlineData("Lan Anh", "số 0912 345 678", true, "0912345678")]
    [InlineData("Lan", "chào shop", false, "")]
    public async Task InboundContactWrites_ReportAChangedNameOrPhone(string name, string body, bool changed, string phone)
    {
        ApplyInboundResult result = await this.ReceiveAsync(name, body).ConfigureAwait(true);

        Assert.Equal(changed, result.ContactChanged);
        Assert.Equal(
            $"{name}|{name}|{phone}",
            await _harness.AdminScalarAsync<string>(
                "SELECT ct.display_name || '|' || i.display_name || '|' || COALESCE(ct.phone, '') FROM omni_contact AS ct JOIN omni_channel_identity AS i ON i.organization_id = ct.organization_id AND i.contact_id = ct.id WHERE ct.organization_id = $1;",
                _organizationA.Value).ConfigureAwait(true));
    }

    private Task<ApplyInboundResult> ReceiveAsync(string name, string body)
    {
        string number = (++_sent).ToString(CultureInfo.InvariantCulture);
        return _stores.InboundMessages.ApplyInboundMessageAsync(_organizationA, new InboundMessageInput
        {
            ChannelAccountId = _account,
            ProviderThreadId = Thread,
            ProviderUserId = "trip-user",
            DisplayName = name,
            ProviderMessageId = "trip-" + number,
            Body = body,
            SentAt = DateTimeOffset.UtcNow,
        });
    }

    private RequestContext Agent()
        => new()
        {
            OrganizationId = _organizationA,
            MemberId = _agent,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = _organizationA,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [Permissions.OmnichannelConversationRead],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    /// <summary>Warms the pooled connection, runs <paramref name="action"/> five times and returns the (equal) client-to-server turn count.</summary>
    private async Task<int> MeasureTurnsAsync(Func<Task> action)
    {
        await action().ConfigureAwait(false);
        int[] counts = new int[5];
        for (int i = 0; i < counts.Length; i++)
        {
            _relay.Reset();
            await action().ConfigureAwait(false);
            counts[i] = _relay.Turns;
        }

        return Assert.Single(counts.Distinct());
    }
}
