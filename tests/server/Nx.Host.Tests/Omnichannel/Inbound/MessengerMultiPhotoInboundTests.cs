// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>A Messenger message with several photos, from the Sidecar's staged events to the inbox (no database).</summary>
public sealed class MessengerMultiPhotoInboundTests
{
    private const string Body = """
        {"object":"page","entry":[{"id":"1000","messaging":[{"sender":{"id":"2000"},"timestamp":1800000000000,"message":{"mid":"mid.album","text":"three photos",
        "attachments":[{"type":"image","payload":{"url":"https://cdn.test/a"}},{"type":"image","payload":{"url":"https://cdn.test/b"}},{"type":"image","payload":{"url":"https://cdn.test/c"}}]}}]}]}
        """;

    [Fact]
    public async Task ThreePhotos_BecomeThreeMessages_EachWithItsOwnObject_AndTheTextOnce()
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
        await StageWithTheSidecarAsync(store, resolver, Body).ConfigureAwait(true);
        IMediaObjectStore media = Substitute.For<IMediaObjectStore>();
        Dictionary<Guid, string> sources = await RehostAsync(store, media, organization, account).ConfigureAwait(true);

        List<ApplyInboundResult> applied = [];
        IInboundMessageFanOut fanOut = Substitute.For<IInboundMessageFanOut>();
        _ = fanOut.PublishCommittedAsync(organization, Arg.Do<ApplyInboundResult>(applied.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        // The shared in-memory store keeps no attachment, so what the applier hands the inbox is recorded on the way in.
        List<InboundMessageInput> inputs = [];
        IInboundMessageStore inbox = Substitute.For<IInboundMessageStore>();
        _ = inbox.ApplyInboundMessageAsync(organization, Arg.Do<InboundMessageInput>(inputs.Add), Arg.Any<CancellationToken>())
            .Returns(call => store.ApplyInboundMessageAsync(organization, call.Arg<InboundMessageInput>(), CancellationToken.None));
        InboundEventProcessor processor = new(store, new InboundEventApplier(inbox, media, TimeProvider.System, NullLogger.Instance), NullLogger.Instance, fanOut, InboundRetryPolicy.Default);
        foreach (InboundEventRecord inbound in await store.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true))
        {
            Assert.Equal(InboundEventOutcome.Created, await processor.ProcessAsync(organization, inbound, CancellationToken.None).ConfigureAwait(true));
        }

        List<ChannelMessageRecord> messages = [];
        foreach (ApplyInboundResult result in applied)
        {
            messages.Add((await store.GetMessageAsync(organization, result.MessageId).ConfigureAwait(true))!);
        }

        _ = Assert.Single(messages.Select(static m => m.ConversationId).Distinct());
        Assert.Equal(
            ["https://cdn.test/a", "https://cdn.test/b", "https://cdn.test/c"],
            messages.OrderBy(static m => m.Seq).Select(m => sources[inputs.Single(i => i.ProviderMessageId == m.ProviderMessageId).AttachmentObjectId!.Value]));
        Assert.Equal(["three photos", "", ""], messages.OrderBy(static m => m.Seq).Select(static m => m.Body));
    }

    // The Sidecar's processor is internal to another assembly, so it is built by name; the test runs the real staging code.
    internal static async Task StageWithTheSidecarAsync(IInboundEventStore store, IExternalChannelAccountResolver resolver, string webhookBody)
    {
        Assembly sidecar = Assembly.Load("Nx.Sidecar");
        Type type = sidecar.GetType("Nx.Sidecar.Messenger.MessengerWebhookProcessor", throwOnError: true)!;
        object logger = Activator.CreateInstance(typeof(Logger<>).MakeGenericType(type), NullLoggerFactory.Instance)!;
        object processor = Activator.CreateInstance(type, resolver, store, logger)!;
        ReadOnlyMemory<byte> body = Encoding.UTF8.GetBytes(webhookBody);
        await ((Task)type.GetMethod("ProcessAsync")!.Invoke(processor, [body, CancellationToken.None])!).ConfigureAwait(false);
    }

    // What the connector's media pass leaves behind: a committed object of the organization and no provider address.
    private static async Task<Dictionary<Guid, string>> RehostAsync(InMemoryOmnichannelStore store, IMediaObjectStore media, OrganizationId organization, Guid account)
    {
        Dictionary<Guid, string> sources = [];
        foreach (InboundEventRecord inbound in await store.ClaimMediaEventsAsync(organization, account, 10).ConfigureAwait(false))
        {
            StorageObjectId id = StorageObjectId.NewVersion7();
            _ = media.GetMediaObjectAsync(organization, id.Value, Arg.Any<CancellationToken>()).Returns(new StorageObjectRecord
            {
                OrganizationId = organization,
                Id = id,
                UploaderId = default,
                Purpose = StorageObjectPurpose.OmniMedia,
                ObjectKey = "k/" + id.Value.ToString("N"),
                OriginalFileName = "image.jpg",
                ContentType = "image/jpeg",
                SizeBytes = 5,
                Status = StorageObjectStatus.Committed,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            InboundEventPayload payload = JsonSerializer.Deserialize(inbound.PayloadJson, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
            InboundEventAttachment source = Assert.Single(payload.Attachments!);
            InboundEventPayload rehosted = payload with { Attachments = [new InboundEventAttachment(source.Type, "image.jpg", id.Value, "image/jpeg", 5)] };
            Assert.True(await store.CompleteMediaAsync(organization, inbound.Id, JsonSerializer.Serialize(rehosted, OmnichannelPayloadJsonContext.Default.InboundEventPayload), null).ConfigureAwait(false));
            sources.Add(id.Value, source.SourceUrl!);
        }

        return sources;
    }
}
