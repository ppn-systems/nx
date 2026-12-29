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
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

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
        ZaloThreadCommandHandler handler = new(Substitute.For<IMessageStateStore>(), _api, sessions, _time, new ZaloCommandResultWriter(_commands, _logger));
        ConnectorCommandRecord command = this.Command(
            kind,
            JsonSerializer.Serialize(new { threadId = "t-1", kind = (byte)ChannelConversationKind.Direct, msgId = "m-1", cliMsgId = "c-1" }));

        await (kind == ConnectorCommandKind.Seen ? handler.SeenAsync(command, default) : handler.RecallAsync(command, default)).ConfigureAwait(true);

        this.AssertProviderFailure("HttpRequestException");
    }

    [Fact]
    public async Task RefusedLoginAfterTheScan_IsLogged()
    {
        IZaloClient client = Substitute.For<IZaloClient>();
        IZaloClientFactory clients = Substitute.For<IZaloClientFactory>();
        _ = clients.Create(Arg.Any<IWebProxy?>()).Returns(client);
        Guid qrSession = Guid.NewGuid();
        ZaloSessionMaterial material = TestData.Material();
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(qrSession, "qr", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = client.PollQrStatusAsync(qrSession, Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(qrSession, ZaloLoginStatus.Connected, "name", null, null));
        _ = client.ConsumePendingMaterial(qrSession).Returns(material);
        _ = _api.LoginWithSessionAsync(material, Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException(Sentinel, null));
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

        this.AssertProviderFailure("ZaloApiException");
        client.Dispose();
    }

    [Theory]
    [InlineData("Unexpected confirm error_code -1025", "code -1025 ")]
    [InlineData(Sentinel, "code 0 ")]
    [InlineData(null, "code 0 ")]
    public async Task RefusedScan_LogsZalosCodeAndNoText(string? message, string expected)
    {
        IZaloClient client = Substitute.For<IZaloClient>();
        IZaloClientFactory clients = Substitute.For<IZaloClientFactory>();
        _ = clients.Create(Arg.Any<IWebProxy?>()).Returns(client);
        Guid qrSession = Guid.NewGuid();
        _ = client.StartQrLoginAsync(Arg.Any<CancellationToken>())
            .Returns(new ZaloQrSession(qrSession, "qr", "code", _time.GetUtcNow().AddSeconds(100)));
        _ = client.PollQrStatusAsync(qrSession, Arg.Any<CancellationToken>())
            .Returns(new ZaloLoginState(qrSession, ZaloLoginStatus.Failed, Sentinel, null, message));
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

        _ = Assert.Single(_logger.Lines, l => l.Contains(expected, StringComparison.Ordinal));
        Assert.DoesNotContain(_logger.Lines, l => l.Contains(Sentinel, StringComparison.Ordinal));
        client.Dispose();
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

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json)
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = kind,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            ResultJson = json,
            ExpiresAt = _time.GetUtcNow().AddSeconds(60),
        };
}
