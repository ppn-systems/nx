// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The in-memory store must refuse a dead-lettered event as the media SQL does.</summary>
public sealed class InMemoryOmnichannelStoreMediaTests
{
    private const string Awaiting = """{"attachments":[{"sourceUrl":"https://media.invalid/a"}]}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeadLetteredEvent_IsNeitherCompletedNorReleased(bool deadLettered)
    {
        InMemoryOmnichannelStore store = new();
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        Assert.True(await store.TryEnqueueInboundEventAsync(organization, account, "key-1", Awaiting).ConfigureAwait(true));
        IReadOnlyList<InboundEventRecord> claimed = await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(true);
        Guid id = Assert.Single(claimed).Id;
        if (deadLettered)
        {
            await store.DeadLetterInboundEventAsync(organization, id, "test").ConfigureAwait(true);
        }

        Assert.Equal(!deadLettered, await store.ReleaseMediaAsync(organization, id, "media_transient:Timeout", TimeSpan.Zero).ConfigureAwait(true));
        Assert.Equal(!deadLettered, await store.CompleteMediaAsync(organization, id, "{}", null).ConfigureAwait(true));
        Assert.Equal(deadLettered ? Awaiting : "{}", store.PeekInboundPayload(organization, "key-1"));
    }
}
