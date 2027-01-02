// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Nx.Satellites.TestDoubles;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Outbound;

/// <summary>The Liskov suite for the Zalo personal adapter (text jobs).</summary>
public sealed class ZaloOutboundDeliveryContractTests : OutboundDeliveryContractTests
{
    protected override IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return new Harness((RecordingOutboundJobStore)jobs, time, logger);
    }

    internal sealed class Harness : IOutboundAdapterHarness
    {
        private const string Marker = "BODY-MARKER-d41d8cd9";

        private readonly RecordingOutboundJobStore _store;
        private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
        private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
        private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();

        private readonly bool _sendsFile;

        public Harness(RecordingOutboundJobStore store, TimeProvider time, ILogger logger, OutboundAttachment? attachment = null, IMediaBlobStore? blobs = null)
        {
            _store = store;
            _sendsFile = attachment is not null;
            IMediaObjectStore media = Substitute.For<IMediaObjectStore>();
            _ = media.GetOutboundAttachmentAsync(store.Organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(attachment);
            this.Sender = new ZaloMessageSender(
                store,
                Substitute.For<IReactionJobStore>(),
                Substitute.For<IChannelMessageStateStore>(),
                _accounts,
                media,
                _sessions,
                _api,
                new OutboundJobLedger(store, time, logger),
                time,
                TimeSpan.Zero,
                logger,
                blobs);
        }

        public IMessageSender Sender { get; }

        public string JobBodyMarker => Marker;

        public int ProviderCallCount => _api.ReceivedCalls().Count(static c => c.GetMethodInfo().Name is
            nameof(IZaloSessionApi.SendTextAsync)
            or nameof(IZaloSessionApi.AddReactionAsync)
            or nameof(IZaloSessionApi.SendImageAsync)
            or nameof(IZaloSessionApi.SendQuoteAsync));

        // Every failure before the fence in Zalo is permanent.
        public bool HasRetryableFailureBeforeSend => false;

        public string SentFileName => (string)_api.ReceivedCalls()
            .Single(static c => c.GetMethodInfo().Name == nameof(IZaloSessionApi.SendImageAsync))
            .GetArguments()[4]!;

        public void ProviderSucceeds(string providerMessageId)
        {
            _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new ZaloSendResult(providerMessageId, "cli-1"));
            _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(new ZaloSendResult(providerMessageId, "cli-1"));
        }

        // Permanent here because the seeded job has used all its attempts (Zalo retries ZaloApiException while attempts remain).
        public void ProviderRejectsPermanently()
            => _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new ZaloApiException("boom", 5));

        public void ProviderFailsRetryablyBeforeSend() => throw new NotSupportedException("Not applicable to text jobs.");

        // A transport fault after the fence: the request may have reached Zalo. The deadline path is covered by ZaloOutboundTimeoutTests.
        public void ProviderOutcomeIsAmbiguous()
        {
            // With attempts left, so that a wrong retry shows as a retry time.
            _store.Jobs[0] = _store.Jobs[0] with { Attempts = 1 };
            _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new HttpRequestException("transport fault"));
        }

        public void ProviderHoldsTheCall(TaskCompletionSource began, Task<string> answer)
            => _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(async call =>
                {
                    _ = began.TrySetResult();
                    return new ZaloSendResult(await answer.WaitAsync(call.Arg<CancellationToken>()).ConfigureAwait(false), "cli-1");
                });

        public Task SeedActiveAccountAndJobAsync() => this.SeedAsync(ChannelAccountState.Active);

        public Task SeedInactiveAccountAndJobAsync() => this.SeedAsync(ChannelAccountState.NeedsRelogin);

        public void Dispose()
        {
        }

        private Task SeedAsync(ChannelAccountState state)
        {
            _ = _accounts
                .GetChannelAccountAsync(_store.Organization, _store.AccountId, Arg.Any<CancellationToken>())
                .Returns(TestData.Account(_store.Organization, _store.AccountId, state));
            _ = _sessions.GetSession(_store.AccountId).Returns(TestData.Session(TestData.Material()));

            // Zalo retries ZaloApiException while attempts remain, so the permanent-outcome facts run on a job that used them all.
            OutboundJobRecord job = new()
            {
                OrganizationId = _store.Organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = _store.AccountId,
                ConversationId = Guid.CreateVersion7(),
                MessageId = Guid.CreateVersion7(),
                State = OutboundJobState.Sending,
                Attempts = _sendsFile ? 1 : OutboundDeliveryPolicy.MaxAttempts,
            };
            _store.Seed(job, new OutboundDispatch(_store.AccountId, job.MessageId, "thread-9", _sendsFile ? string.Empty : Marker, _sendsFile ? Guid.CreateVersion7() : null));
            return Task.CompletedTask;
        }
    }
}

/// <summary>The refused files of the Zalo personal adapter.</summary>
public sealed class ZaloOutboundAttachmentContractTests : OutboundAttachmentContractTests
{
    protected override bool TakesWebP => true;

    protected override string SentFile(IOutboundAdapterHarness harness)
    {
        ArgumentNullException.ThrowIfNull(harness);
        return ((ZaloOutboundDeliveryContractTests.Harness)harness).SentFileName;
    }

    protected override IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, OutboundAttachment attachment, IMediaBlobStore blobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return new ZaloOutboundDeliveryContractTests.Harness((RecordingOutboundJobStore)jobs, time, NullLogger.Instance, attachment, blobs);
    }
}
