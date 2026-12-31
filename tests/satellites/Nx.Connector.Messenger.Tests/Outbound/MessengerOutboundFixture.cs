// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Tests.Graph;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Security;

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>One Page with a stored token, a job that may be fenced for sending, and a Graph API that is a handler.</summary>
public abstract class MessengerOutboundFixture : IDisposable
{
    private protected readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private protected readonly Guid _account = Guid.CreateVersion7();
    private protected readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private protected readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private protected readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private protected readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private protected readonly FakeGraphHandler _handler = new();
    private protected readonly HttpClient _http;

    private protected MessengerOutboundFixture()
    {
        _http = TestData.Http(_handler);
        TestData.SeedToken(_accounts, _protector, _organization, _account);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _http.Dispose();
            _handler.Dispose();
            _protector.Dispose();
        }
    }
}
