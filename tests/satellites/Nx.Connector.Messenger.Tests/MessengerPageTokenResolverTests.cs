// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerPageTokenResolverTests : IDisposable
{
    private const string DbToken = "EAAFAKE.database_token~1";
    private readonly OrganizationId _org = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly ChaChaPageTokenProtector _protector = Protector(1);
    private readonly ListLogger _logger = new();

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task DatabaseToken_WinsOverEnvironment()
    {
        this.Store(_protector.Protect(_org, _account, DbToken));

        PageTokenLookup result = await this.Resolver(_protector).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);

        Assert.Equal(DbToken, result.Token);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public async Task NoMaterial_FallsBackToEnvironment()
    {
        this.Store(null);

        PageTokenLookup result = await this.Resolver(_protector).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);

        Assert.Equal(TestData.Token, result.Token);
    }

    [Fact]
    public async Task NoMaterialAndNoEnvironment_IsPageTokenMissing()
    {
        this.Store(null);

        PageTokenLookup result = await this.Resolver(_protector).ResolveAsync(_org, _account, "999", default).ConfigureAwait(true);

        Assert.Null(result.Token);
        Assert.Equal("page_token_missing", result.FailureReason);
    }

    [Fact]
    public async Task UnreadableMaterial_IsPageTokenUnreadable_AndEnvironmentIsNotUsed()
    {
        using ChaChaPageTokenProtector otherKey = Protector(9);
        byte[] tampered = _protector.Protect(_org, _account, DbToken);
        tampered[^1] ^= 0x01;
        byte[][] blobs =
        [
            otherKey.Protect(_org, _account, DbToken),
            _protector.Protect(_org, Guid.CreateVersion7(), DbToken),
            tampered,
        ];

        foreach (byte[] blob in blobs)
        {
            this.Store(blob);

            PageTokenLookup result = await this.Resolver(_protector).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);

            Assert.Null(result.Token);
            Assert.Equal("page_token_unreadable", result.FailureReason);
        }
    }

    [Fact]
    public async Task NoProtector_NeverReadsTheStore_AndUsesEnvironment()
    {
        PageTokenLookup result = await this.Resolver(null).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);

        Assert.Equal(TestData.Token, result.Token);
        _ = _accounts.DidNotReceiveWithAnyArgs().GetSessionMaterialAsync(default, default, default);
    }

    [Fact]
    public async Task ToString_AndLogs_NeverContainTheToken()
    {
        this.Store(_protector.Protect(_org, _account, DbToken));
        PageTokenLookup ok = await this.Resolver(_protector).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);
        using ChaChaPageTokenProtector otherKey = Protector(9);
        this.Store(otherKey.Protect(_org, _account, DbToken));
        _ = await this.Resolver(_protector).ResolveAsync(_org, _account, TestData.PageId, default).ConfigureAwait(true);

        Assert.DoesNotContain(DbToken, ok.ToString(), StringComparison.Ordinal);
        Assert.NotEmpty(_logger.Lines);
        Assert.All(_logger.Lines, m => Assert.DoesNotContain(DbToken, m, StringComparison.Ordinal));
        Assert.All(_logger.Lines, m => Assert.DoesNotContain(TestData.Token, m, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sender_WithStoredToken_CallsGraphWithThatToken_AndDisabledAccountReadsNoMaterial()
    {
        using FakeGraphHandler handler = new();
        using HttpClient http = TestData.Http(handler);
        MessengerGraphClient graph = new(http, "v21.0", NullLogger.Instance);
        IOutboundJobStore jobs = Substitute.For<IOutboundJobStore>();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        _ = jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        MessengerOutboundSender sender = new(jobs, _accounts, graph, TestData.Options(), time, NullLogger.Instance, _protector);
        this.Store(_protector.Protect(_org, _account, DbToken));
        _ = _accounts.GetChannelAccountAsync(_org, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_org, _account));
        OutboundJobRecord job = TestData.Job(_org, _account);
        _ = jobs.ClaimOutboundJobsAsync(_org, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);
        _ = jobs.GetOutboundDispatchAsync(_org, job.Id, Arg.Any<CancellationToken>()).Returns(TestData.Dispatch(job));
        handler.EnqueueSuccess("m_1");

        await sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal("Bearer " + DbToken, request.Authorization);

        // A disabled account fails before any token read.
        _accounts.ClearReceivedCalls();
        _ = _accounts.GetChannelAccountAsync(_org, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_org, _account, ChannelAccountState.Disabled));
        OutboundJobRecord job2 = TestData.Job(_org, _account);
        _ = jobs.ClaimOutboundJobsAsync(_org, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job2]);

        await sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _accounts.DidNotReceiveWithAnyArgs().GetSessionMaterialAsync(default, default, default);
        _ = jobs.Received().FailOutboundJobAsync(_org, job2.Id, "account_not_active", null, Arg.Any<CancellationToken>());
    }

    private static ChaChaPageTokenProtector Protector(byte seed)
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(seed + i);
        }

        Assert.True(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(key), out ChaChaPageTokenProtector? protector));
        return protector!;
    }

    private MessengerPageTokenResolver Resolver(ChaChaPageTokenProtector? protector)
        => new(_accounts, TestData.Options(), protector, _logger);

    private void Store(byte[]? blob)
        => _ = _accounts.GetSessionMaterialAsync(_org, _account, Arg.Any<CancellationToken>()).Returns(blob);
}
