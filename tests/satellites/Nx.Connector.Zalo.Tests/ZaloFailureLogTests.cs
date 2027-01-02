// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

#pragma warning disable CA2000 // Test doubles hand ownership of handlers to the code under test.

namespace Nx.Connector.Zalo.Tests;

/// <summary>A failure that only leaves a code behind is logged once, with the exception type and none of its text.</summary>
public sealed class ZaloFailureLogTests
{
    private const string Sentinel = "SENTINEL-0900000000";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();

    [Theory]
    [InlineData(ConnectorCommandKind.Seen)]
    [InlineData(ConnectorCommandKind.Recall)]
    public async Task FailedThreadAction_IsLogged(ConnectorCommandKind kind)
    {
        IZaloSessionProvider sessions = Substitute.For<IZaloSessionProvider>();
        _ = sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _api.SendSeenAsync(default!, default!, default, default!, default).ThrowsAsyncForAnyArgs(new HttpRequestException(Sentinel));
        _ = _api.UndoMessageAsync(default!, default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new HttpRequestException(Sentinel));
        ZaloThreadCommandHandler handler = new(Substitute.For<IChannelMessageStateStore>(), _api, sessions, _time, new ZaloCommandResultWriter(_commands, _logger));
        ConnectorCommandRecord command = this.Command(
            kind,
            JsonSerializer.Serialize(new { threadId = "t-1", kind = (byte)ChannelConversationKind.Direct, msgId = "m-1", cliMsgId = "c-1" }));

        await (kind == ConnectorCommandKind.Seen ? handler.MarkSeenAsync(command, default) : handler.RecallAsync(command, default)).ConfigureAwait(true);

        this.AssertProviderFailure("HttpRequestException");
    }

    [Fact]
    public async Task RefusedLoginAfterTheScan_IsLogged()
    {
        using IZaloClient client = Substitute.For<IZaloClient>();
        Guid qrSession = Guid.NewGuid();
        ZaloSessionMaterial material = TestData.Material();
        _ = client.ConsumePendingMaterial(qrSession).Returns(material);
        _ = _api.LoginWithSessionAsync(material, Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException(Sentinel, null));

        await this.LoginByQrAsync(client, new ZaloLoginState(qrSession, ZaloLoginStatus.Connected, "name", null, null)).ConfigureAwait(true);

        this.AssertProviderFailure("ZaloApiException");
    }

    [Fact]
    public async Task RefusedScan_LogsWhereItEndedAndNoText()
    {
        using IZaloClient client = Substitute.For<IZaloClient>();

        await this.LoginByQrAsync(
            client,
            new ZaloLoginState(Guid.NewGuid(), ZaloLoginStatus.Failed, Sentinel, null, Sentinel, new ZaloLoginFailure(ZaloLoginStep.Confirm, -1025, 403, "ZaloApiException"))).ConfigureAwait(true);

        _ = Assert.Single(_logger.Lines, l => l.Contains("at step Confirm (Zalo code -1025, HTTP 403, ZaloApiException)", StringComparison.Ordinal));
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedAvatarCheck_NamesTheType()
    {
        IContactAvatarStore avatars = Substitute.For<IContactAvatarStore>();
        _ = avatars.GetContactAvatarStateAsync(default, default, default!, default)
            .ReturnsForAnyArgs(new ContactAvatarState(Guid.CreateVersion7(), null));
        _ = _api.GetUserProfileAsync(default!, default!, default).ThrowsAsyncForAnyArgs(new HttpRequestException(Sentinel));
        ZaloMediaRehoster rehoster = new(new MediaRehoster(
            new GuardedMediaDownloader(["zadn.vn"], 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, new ScriptedHandler()),
            Substitute.For<IMediaBlobStore>(),
            Substitute.For<IMediaObjectStore>(),
            _time,
            NullLogger.Instance));
        ZaloAvatarRefresher refresher = new(avatars, _api, rehoster, _time, _logger);

        string outcome = await refresher
            .ProcessAsync(ZaloAvatarRefresher.AvatarJob.ForContact(_organization, _account, "u-1", TestData.Session(TestData.Material())), default)
            .ConfigureAwait(true);

        Assert.Equal("failed (provider)", outcome);
        string line = Assert.Single(_logger.Lines, l => l.Contains("(HttpRequestException)", StringComparison.Ordinal));
        Assert.DoesNotContain(Sentinel, line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedAuditWrite_NamesTheType()
    {
        IChannelAccountAuditStore audit = Substitute.For<IChannelAccountAuditStore>();
        _ = audit.RecordChannelAccountEventAsync(default, default, default, default, default, default)
            .ThrowsAsyncForAnyArgs(new TimeoutException(Sentinel));

        await new ZaloAccountAuditor(audit, _time, _logger)
            .RecordAsync(this.Command(ConnectorCommandKind.BeginLogin, "{}"), AuditAction.ChannelAccountConnected, _account, default)
            .ConfigureAwait(true);

        string line = Assert.Single(_logger.Lines);
        Assert.Contains("failed (TimeoutException)", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, line, StringComparison.Ordinal);
    }

    private void AssertProviderFailure(string type)
    {
        string line = Assert.Single(_logger.Lines, l => l.Contains("failed at the provider (" + type + ")", StringComparison.Ordinal));
        Assert.DoesNotContain(Sentinel, line, StringComparison.Ordinal);
    }

    // A QR login begun on the client, answered by its first poll, and handled to its end.
    private async Task LoginByQrAsync(IZaloClient client, ZaloLoginState polled)
    {
        IZaloClientFactory clients = Substitute.For<IZaloClientFactory>();
        _ = clients.Create(Arg.Any<IWebProxy?>()).Returns(client);
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(polled.SessionId, "qr", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = client.PollQrStatusAsync(polled.SessionId, Arg.Any<CancellationToken>()).Returns(polled);
        using SessionMaterialProtector protector = new(TestData.NewKey());
        ZaloLoginCommandHandler handler = new(
            Substitute.For<IChannelAccountStore>(),
            clients,
            _api,
            protector,
            Substitute.For<IZaloRuntimeController>(),
            new ZaloAccountAuditor(null, _time, _logger),
            new ZaloCommandResultWriter(_commands, _logger),
            _time,
            _logger);

        await handler.StartAsync(this.Command(ConnectorCommandKind.BeginLogin, "{}"), default).ConfigureAwait(true);
    }

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json)
        => TestData.Command(_organization, _account, kind, json, _time.GetUtcNow().AddSeconds(60));
}
