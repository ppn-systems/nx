// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Backfill;
using Nx.Satellites.Runtime.Commands;

namespace Nx.Connector.Zalo.Tests;

/// <summary>A failure is logged with its error type only: the exception can hold a phone number, a user id or message text.</summary>
public sealed class ZaloLogExceptionTests : IDisposable
{
    private const string Phone = "0900000000";
    private const string UserId = "uid-7788990011";
    private const string Text = "xin chào, đơn hàng của tôi đâu";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly IZaloClientFactory _factory = Substitute.For<IZaloClientFactory>();
    private readonly IZaloUidLeases _leases = Substitute.For<IZaloUidLeases>();
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger _logger = new();

    public ZaloLogExceptionTests()
    {
        _ = _factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
    }

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task InboundWriteFailure_LogsTheErrorTypesOnly()
    {
        _ = _inboundEvents.TryEnqueueInboundEventAsync(_organization, _account, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Sensitive());
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, TestData.Message("m-1"));
                return Task.CompletedTask;
            });

        await this.RunRuntimeAsync().ConfigureAwait(true);

        this.AssertLogged("Failed to process inbound message", "InvalidOperationException > FormatException");
    }

    [Fact]
    public async Task ListenerFailure_LogsTheErrorTypesOnly()
    {
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(Sensitive());

        await this.RunRuntimeAsync().ConfigureAwait(true);

        this.AssertLogged("Failed to process inbound message", "InvalidOperationException > FormatException");
    }

    [Fact]
    public async Task CommandFailure_AndFailedResultWrite_LogTheErrorTypesOnly()
    {
        ConnectorCommandRecord command = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = ConnectorCommandKind.DisconnectAccount,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
        };
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([command], 0));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).ThrowsAsync(Sensitive());
        _ = _commands.UpdateConnectorCommandAsync(_organization, command.Id, Arg.Any<ConnectorCommandState>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException($"{Phone} {UserId} {Text}"));
        ConnectorCommandPump processor = this.NewProcessor(Substitute.For<IZaloRuntimeController>(), Substitute.For<IZaloSessionProvider>());

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);
        await processor.WhenIdleAsync().WaitAsync(s_wait).ConfigureAwait(true);

        this.AssertLogged("crashed", "InvalidOperationException > FormatException");
        this.AssertLogged("crashed", "TimeoutException");
    }

    [Fact]
    public async Task SweepFailure_LogsTheErrorTypesOnly()
    {
        _ = _leases.PingAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Sensitive());
        ZaloRuntimeServices services = this.NewServices();
        using ZaloRuntimeRegistry registry = new(services, _leases, 10);
        IChannelMessageStateStore states = Substitute.For<IChannelMessageStateStore>();
        ZaloOutboundDelivery sender = new(Substitute.For<IOutboundJobStore>(), Substitute.For<IReactionJobStore>(), states, _accounts, Substitute.For<IMediaObjectStore>(), registry, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        using ZaloConnectorSupervisor supervisor = new(
            _accounts,
            Substitute.For<IChannelRegistryStore>(),
            Substitute.For<IOrganizationDirectory>(),
            Substitute.For<IPostgresNotificationListener>(),
            registry,
            this.NewProcessor(registry, registry),
            sender,
            _leases,
            TimeSpan.FromMinutes(1),
            _time,
            _logger,
            null,
            null);
        using CancellationTokenSource cts = new();
        Task run = supervisor.RunAsync(cts.Token);

        _time.Advance(TimeSpan.FromMinutes(1));
        await _logger.First.WaitAsync(s_wait).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        this.AssertLogged("Sweep failed", "InvalidOperationException > FormatException");
    }

    [Fact]
    public async Task BackfillFailure_LogsTheErrorTypesOnly()
    {
        ZaloBackfillCoordinator coordinator = new(
            _account,
            _ => throw Sensitive(),
            (_, _) => Task.FromResult(InboundOutcome.Enqueued),
            () => 0,
            _time,
            _logger,
            (_, _) => Task.FromResult<IReadOnlyList<ZaloHistoryMessage>>([]));

        Assert.True(coordinator.Request());
        await _logger.First.WaitAsync(s_wait).ConfigureAwait(true);
        await coordinator.DisposeAsync().ConfigureAwait(true);

        this.AssertLogged("ackfill", "InvalidOperationException > FormatException");
    }

    [Fact]
    public void ErrorDescription_AddsSqlStateAndHttpStatus_ButNoMessage()
    {
        PostgresException postgres = new(Text, "ERROR", "ERROR", "23505");
        HttpRequestException http = new($"https://example.invalid/?token={UserId}", null, HttpStatusCode.TooManyRequests);

        Assert.Equal("PostgresException (SqlState 23505)", ErrorDescription.Of(postgres));
        Assert.Equal("InvalidOperationException > HttpRequestException (HTTP 429)", ErrorDescription.Of(new InvalidOperationException(Phone, http)));
        Assert.Equal("HttpRequestException", ErrorDescription.Of(new HttpRequestException(Phone)));
    }

    private static InvalidOperationException Sensitive()
        => new($"{Phone} {UserId} {Text}", new FormatException($"{Text} {UserId} {Phone}"));

    private ZaloRuntimeServices NewServices()
        => new(_accounts, _protector, _factory, _api, new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()), _time, _logger);

    private ConnectorCommandPump NewProcessor(IZaloRuntimeController runtimes, IZaloSessionProvider sessions)
    {
        ZaloHistoryCommandHandler history = new(_commands, _api, null, new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()), new ZaloAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance);
        return TestCommands.Pump(_accounts, _commands, Substitute.For<IChannelMessageStateStore>(), _factory, _api, _protector, runtimes, _time, _logger, history, sessions);
    }

    private async Task RunRuntimeAsync()
    {
        ZaloAccountRuntime runtime = new(this.NewServices(), _organization, _account, false);
        runtime.Start();
        await runtime.Completion.WaitAsync(s_wait).ConfigureAwait(false);
        await runtime.DisposeAsync().ConfigureAwait(false);
    }

    private void AssertLogged(string message, string errorType)
    {
        IReadOnlyList<(string Message, Exception? Exception)> entries = _logger.Entries;
        Assert.Contains(entries, e => e.Message.Contains(message, StringComparison.Ordinal) && e.Message.Contains(errorType, StringComparison.Ordinal));
        Assert.All(entries, e => Assert.Null(e.Exception));
        foreach (string secret in new[] { Phone, UserId, Text })
        {
            Assert.DoesNotContain(entries, e => e.Message.Contains(secret, StringComparison.Ordinal));
        }
    }

    // Keeps the exception argument apart from the text, so passing the exception object cannot go unnoticed.
    private sealed class RecordingLogger : ILogger
    {
        private readonly Lock _gate = new();
        private readonly List<(string Message, Exception? Exception)> _entries = [];
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task First => _first.Task;

        public IReadOnlyList<(string Message, Exception? Exception)> Entries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Warning)
            {
                return;
            }

            lock (_gate)
            {
                _entries.Add((formatter(state, exception), exception));
            }

            _ = _first.TrySetResult();
        }
    }
}
