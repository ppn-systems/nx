// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Security;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>The Liskov suite for the Facebook Page adapter (text jobs).</summary>
public sealed class MessengerOutboundDeliveryContractTests : OutboundDeliveryContractTests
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
        private readonly FakeGraphHandler _handler = new();
        private readonly HttpClient _http;
        private readonly ChaChaPageTokenProtector _protector = TestData.Protector();

        private readonly bool _sendsFile;

        public Harness(RecordingOutboundJobStore store, TimeProvider time, ILogger logger, OutboundAttachment? attachment = null, IMediaBlobStore? blobs = null)
        {
            _store = store;
            _sendsFile = attachment is not null;
            IMediaObjectStore media = Substitute.For<IMediaObjectStore>();
            _ = media.GetOutboundAttachmentAsync(store.Organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(attachment);
            _http = TestData.Http(_handler);
            MessengerGraphClient graph = new(_http, "v21.0", logger);
            OutboundJobLedger ledger = new(store, time, logger);
            this.Sender = new MessengerMessageSender(
                store,
                _accounts,
                graph,
                TestData.Options(),
                new MessengerPageTokenResolver(_accounts, _protector, logger),
                ledger,
                time,
                logger,
                TestData.MediaGate,
                media,
                blobs);
            TestData.SeedToken(_accounts, _protector, store.Organization, store.AccountId);
        }

        public IMessageSender Sender { get; }

        public void Dispose()
        {
            _http.Dispose();
            _handler.Dispose();
            _protector.Dispose();
        }

        public string JobBodyMarker => Marker;

        public int ProviderCallCount => _handler.Requests.Count;

        public string SentBody => Assert.Single(_handler.Requests).Body;

        // A text job has no failure before the fence that is retryable: token, validation and account faults are permanent.
        public bool HasRetryableFailureBeforeSend => false;

        public void ProviderSucceeds(string providerMessageId) => _handler.EnqueueSuccess(providerMessageId);

        public void ProviderRejectsPermanently() => _handler.EnqueueError(HttpStatusCode.BadRequest, 551);

        public void ProviderFailsRetryablyBeforeSend() => throw new NotSupportedException("Not applicable to text jobs.");

        public void ProviderOutcomeIsAmbiguous() => _handler.EnqueueThrow(new HttpRequestException("transport fault"));

        public void ProviderHoldsTheCall(TaskCompletionSource began, Task<string> answer)
            => _handler.Enqueue(async (request, ct) =>
            {
                _ = began.TrySetResult();
                string messageId = await answer.WaitAsync(ct).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"recipient_id\":\"" + TestData.Psid + "\",\"message_id\":\"" + messageId + "\"}", Encoding.UTF8, "application/json"),
                };
            });

        public Task SeedActiveAccountAndJobAsync() => this.SeedAsync(ChannelAccountState.Active);

        public Task SeedInactiveAccountAndJobAsync() => this.SeedAsync(ChannelAccountState.NeedsRelogin);

        private Task SeedAsync(ChannelAccountState state)
        {
            _ = _accounts
                .GetChannelAccountAsync(_store.Organization, _store.AccountId, Arg.Any<CancellationToken>())
                .Returns(TestData.Account(_store.Organization, _store.AccountId, state));
            OutboundJobRecord job = TestData.Job(_store.Organization, _store.AccountId);
            _store.Seed(job, _sendsFile ? TestData.Dispatch(job, string.Empty, TestData.Psid, Guid.CreateVersion7()) : TestData.Dispatch(job, body: Marker));
            return Task.CompletedTask;
        }
    }
}

/// <summary>The refused files of the Facebook Page adapter.</summary>
public sealed class MessengerOutboundAttachmentContractTests : OutboundAttachmentContractTests
{
    protected override bool TakesWebP => false;

    protected override string SentFile(IOutboundAdapterHarness harness)
    {
        ArgumentNullException.ThrowIfNull(harness);
        return ((MessengerOutboundDeliveryContractTests.Harness)harness).SentBody;
    }

    protected override IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, OutboundAttachment attachment, IMediaBlobStore blobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return new MessengerOutboundDeliveryContractTests.Harness((RecordingOutboundJobStore)jobs, time, NullLogger.Instance, attachment, blobs);
    }
}
