// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Connector.Zalo.Inbound;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

[Collection(PostgresTestGroup.Name)]
[Trait("Category", "Integration")]
public sealed class ZaloInboundEnqueueIntegrationTests
{
    private readonly PostgresFixture _db;

    public ZaloInboundEnqueueIntegrationTests(PostgresFixture db) => _db = db;

    [Fact]
    public async Task SameEventDeliveredThreeTimes_YieldsOneRow()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync().ConfigureAwait(true);
        ZaloInboundMapper mapper = new(_db.InboundEvents, NullLogger.Instance);
        ZaloMessageEvent message = TestData.Message("replayed");

        InboundOutcome first = await mapper.HandleAsync(org, account, message, default).ConfigureAwait(true);
        InboundOutcome second = await mapper.HandleAsync(org, account, message, default).ConfigureAwait(true);
        InboundOutcome third = await mapper.HandleAsync(org, account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, first);
        Assert.Equal(InboundOutcome.Duplicate, second);
        Assert.Equal(InboundOutcome.Duplicate, third);
        Assert.Equal(1, await this.CountAsync(org).ConfigureAwait(true));
        Assert.Equal(2, mapper.Duplicates);
    }

    [Fact]
    public async Task GroupEvent_YieldsNoRow()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync().ConfigureAwait(true);
        ZaloInboundMapper mapper = new(_db.InboundEvents, NullLogger.Instance);

        InboundOutcome outcome = await mapper
            .HandleAsync(org, account, TestData.Message("group-1", ZaloThreadType.Group), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.DroppedGroup, outcome);
        Assert.Equal(0, await this.CountAsync(org).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Org, Guid Account)> SeedAccountAsync()
    {
        OrganizationId org = await _db.SeedOrganizationAsync().ConfigureAwait(false);
        Guid account = Guid.CreateVersion7();
        _ = await _db.Accounts.UpsertChannelAccountAsync(TestData.Account(org, account)).ConfigureAwait(false);
        return (org, account);
    }

    private Task<long> CountAsync(OrganizationId org)
        => _db.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}';");
}
