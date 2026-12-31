// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Connector.Zalo.Inbound;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Inbound;

[Collection(PostgresTestGroup.Name)]
[Trait("Category", "Integration")]
public sealed class ZaloInboundEnqueueIntegrationTests
{
    private readonly PostgresFixture _db;

    public ZaloInboundEnqueueIntegrationTests(PostgresFixture db) => _db = db;

    [Fact]
    public async Task SameEventDeliveredThreeTimes_YieldsOneRow()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync().ConfigureAwait(true);
        ZaloInboundMapper mapper = new(_db.InboundEvents, NullLogger.Instance, TestData.Recalls());
        ZaloMessageEvent message = TestData.Message("replayed");

        InboundOutcome first = await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true);
        InboundOutcome second = await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true);
        InboundOutcome third = await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, first);
        Assert.Equal(InboundOutcome.Duplicate, second);
        Assert.Equal(InboundOutcome.Duplicate, third);
        Assert.Equal(1, await this.CountAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task GroupEvent_YieldsOneRow_KeyedByMessageId()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync().ConfigureAwait(true);
        ZaloInboundMapper mapper = new(_db.InboundEvents, NullLogger.Instance, TestData.Recalls());

        ZaloMessageEvent message = TestData.Message("group-1", ZaloThreadType.Group);

        InboundOutcome first = await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true);
        InboundOutcome replay = await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, first);
        Assert.Equal(InboundOutcome.Duplicate, replay);
        Assert.Equal(1, await this.CountAsync(organization).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Organization, Guid Account)> SeedAccountAsync()
    {
        OrganizationId organization = await _db.SeedOrganizationAsync().ConfigureAwait(false);
        Guid account = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(organization, account)).ConfigureAwait(false);
        return (organization, account);
    }

    private Task<long> CountAsync(OrganizationId organization)
        => _db.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}';");
}
