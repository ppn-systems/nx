// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Domain.Identifiers;
using Nx.Satellites.Media;
using Nx.Connector.Zalo.Runtime;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Outbound;

/// <summary>One account with a live session, the stores the Zalo sender reads, and a job that may be fenced for sending.</summary>
public abstract class ZaloOutboundFixture
{
    private protected readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private protected readonly Guid _account = Guid.CreateVersion7();
    private protected readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private protected readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private protected readonly IReactionJobStore _actions = Substitute.For<IReactionJobStore>();
    private protected readonly IChannelMessageStateStore _states = Substitute.For<IChannelMessageStateStore>();
    private protected readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private protected readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private protected readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private protected readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private protected readonly ZaloSession _session = TestData.Session(TestData.Material());

    private protected ZaloOutboundFixture()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(_session);
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private protected ZaloOutboundDelivery CreateSender(
        ILogger? logger = null,
        IMediaBlobStore? blobs = null,
        TimeSpan minInterval = default,
        TimeSpan? callTimeout = null)
        => new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, minInterval, logger ?? NullLogger.Instance, blobs, callTimeout: callTimeout);
}
