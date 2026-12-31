// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Host.Omnichannel;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>A reply written in the Page inbox, from the Sidecar's staged event to the conversation (no database).</summary>
public sealed class MessengerPageReplyInboundTests
{
    private const string CustomerBody = """
        {"object":"page","entry":[{"id":"1000","messaging":[{"sender":{"id":"2000"},"recipient":{"id":"1000"},"timestamp":1800000000000,
        "message":{"mid":"mid.question","text":"question"}}]}]}
        """;

    private const string EchoBody = """
        {"object":"page","entry":[{"id":"1000","messaging":[{"sender":{"id":"1000"},"recipient":{"id":"2000"},"timestamp":1800000060000,
        "message":{"is_echo":true,"app_id":26390203743090,"mid":"mid.answer","text":"answer"}}]}]}
        """;

    [Fact]
    public async Task InboxReply_JoinsTheCustomersConversation_AndEndsTheWaitWithoutMovingTheReplyWindow()
    {
        InMemoryOmnichannelStore store = new();
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        _ = await store.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            ExternalAccountUid = "1000",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(true);
        IExternalChannelAccountResolver resolver = Substitute.For<IExternalChannelAccountResolver>();
        _ = resolver.FindAsync(ChannelKind.FacebookPage, "1000", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OrganizationId OrganizationId, Guid ChannelAccountId)?>((organization, account)));
        List<ApplyInboundResult> applied = [];
        IInboundMessageFanOut fanOut = Substitute.For<IInboundMessageFanOut>();
        _ = fanOut.PublishCommittedAsync(organization, Arg.Do<ApplyInboundResult>(applied.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        InboundEventProcessor processor = new(store, new InboundEventApplier(store, Substitute.For<IMediaObjectStore>(), TimeProvider.System, NullLogger.Instance), NullLogger.Instance, fanOut, InboundRetryPolicy.Default);

        foreach (string body in new[] { CustomerBody, EchoBody })
        {
            await MessengerMultiPhotoInboundTests.StageWithTheSidecarAsync(store, resolver, body).ConfigureAwait(true);
            foreach (InboundEventRecord inbound in await store.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true))
            {
                Assert.Equal(InboundEventOutcome.Created, await processor.ProcessAsync(organization, inbound, CancellationToken.None).ConfigureAwait(true));
            }
        }

        Assert.Equal(2, applied.Count);
        Assert.False(applied[0].FromAccount);
        Assert.True(applied[1].FromAccount);
        Assert.Equal(applied[0].ConversationId, applied[1].ConversationId);
        ChannelMessageRecord reply = (await store.GetMessageAsync(organization, applied[1].MessageId).ConfigureAwait(true))!;
        Assert.Equal(MessageDirection.Outbound, reply.Direction);
        Assert.Equal(DeliveryState.Sent, reply.DeliveryState);
        ConversationRecord conversation = (await store.GetConversationAsync(organization, applied[1].ConversationId).ConfigureAwait(true))!;
        Assert.Null(conversation.WaitingSince);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1800000000000), conversation.LastInboundAt);
    }
}
