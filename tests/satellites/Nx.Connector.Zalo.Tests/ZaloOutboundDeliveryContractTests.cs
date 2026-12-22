// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Nx.Satellites.TestDoubles;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

/// <summary>The Liskov suite for the Zalo personal adapter (text jobs).</summary>
public sealed class ZaloOutboundDeliveryContractTests : OutboundDeliveryContractTests
{
    protected override IOutboundAdapterHarness CreateHarness(IOutboundJobStore jobs, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return new Harness((RecordingOutboundJobStore)jobs, time, logger);
    }

    private sealed class Harness : IOutboundAdapterHarness
    {
        private const string Marker = "BODY-MARKER-d41d8cd9";

        private readonly RecordingOutboundJobStore _store;
        private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
        private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
        private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();

        public Harness(RecordingOutboundJobStore store, TimeProvider time, ILogger logger)
        {
            _store = store;
            this.Sender = new ZaloMessageSender(
                store,
                Substitute.For<IMessageActionStore>(),
                Substitute.For<IMessageStateStore>(),
                _accounts,
                Substitute.For<IMediaObjectStore>(),
                _sessions,
                _api,
                new OutboundJobLedger(store, time, logger),
                time,
                TimeSpan.Zero,
                logger);
        }

        public IMessageSender Sender { get; }

        public ChannelKind DeclaredKind => ChannelKind.ZaloPersonal;

        public string JobBodyMarker => Marker;

        public int ProviderCallCount => _api.ReceivedCalls().Count(static c => c.GetMethodInfo().Name is
            nameof(IZaloSessionApi.SendTextAsync)
            or nameof(IZaloSessionApi.AddReactionAsync)
            or nameof(IZaloSessionApi.SendImageAsync)
            or nameof(IZaloSessionApi.SendQuoteAsync));

        // Every failure before the fence in Zalo is permanent.
        public bool HasRetryableFailureBeforeSend => false;

        public void ProviderSucceeds(string providerMessageId)
            => _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new ZaloSendResult(providerMessageId, "cli-1"));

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
                Attempts = OutboundDeliveryPolicy.MaxAttempts,
            };
            _store.Seed(job, new OutboundDispatch(job.Id, _store.AccountId, job.ConversationId, job.MessageId, "thread-9", Marker, null));
            return Task.CompletedTask;
        }
    }
}
