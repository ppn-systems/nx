// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Friend lookup and friend request commands: one provider call, never retried, no phone or provider id in any result or log.</summary>
public sealed class ZaloFriendCommandTests : IDisposable
{
    private const string Digits = "84912345678";
    private const string ProviderUid = "uid-secret-4455";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeFriendStore _friends = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly ZaloFriendCommandHandler _handler;

    public ZaloFriendCommandTests()
    {
        _handler = new ZaloFriendCommandHandler(_friends, _commands, _api, _sessions, _time, _logger);
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
    }

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task Find_WithUid_SetsRowFound_WithProviderUserId_AndResultHasNameButNoPhone()
    {
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Digits, Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile(ProviderUid, "Lan", null));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");

        await _handler.FindAsync(command, CancellationToken.None);

        ChannelFriendRequestRecord row = _friends.Row(command.Id);
        Assert.Equal(ChannelFriendRequestStatus.Found, row.Status);
        Assert.Equal(ProviderUid, row.ProviderUserId);
        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Contains("\"found\"", json, StringComparison.Ordinal);
        Assert.Contains("Lan", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Digits, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ProviderUid, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_WithEmptyUid_SetsRowNotFound_WithNoHiddenDistinction()
    {
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile(string.Empty, string.Empty, null));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");

        await _handler.FindAsync(command, CancellationToken.None);

        Assert.Equal(ChannelFriendRequestStatus.NotFound, _friends.Row(command.Id).Status);
        Assert.Equal("{\"status\":\"not_found\"}", this.Written().Json);
    }

    [Fact]
    public async Task Find_PassesBareDigitsToTheApi()
    {
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile(string.Empty, string.Empty, null));

        await _handler.FindAsync(this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}"), CancellationToken.None);

        _ = await _api.Received(1).FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Digits, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Send_PassesNullGreeting_WhenNoneWasGiven()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");

        await _handler.SendAsync(command, CancellationToken.None);

        await _api.Received(1).SendFriendRequestAsync(Arg.Any<ZaloSession>(), ProviderUid, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Send_PassesTheGreeting()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\",\"greeting\":\"Xin chao\"}}");

        await _handler.SendAsync(command, CancellationToken.None);

        await _api.Received(1).SendFriendRequestAsync(Arg.Any<ZaloSession>(), ProviderUid, "Xin chao", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Send_Ok_SetsRowSent()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");

        await _handler.SendAsync(command, CancellationToken.None);

        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(command.Id).Status);
        Assert.Equal(ConnectorCommandState.Succeeded, this.Written().State);
    }

    [Fact]
    public async Task Send_BlockLikeError_SetsRowBlocked_ThenASecondCommandIsRefusedAccountPaused_WithoutCallingTheApi()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429 Too Many Requests", null));
        ConnectorCommandRecord first = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");

        await _handler.SendAsync(first, CancellationToken.None);

        ChannelFriendRequestRecord blocked = _friends.Row(first.Id);
        Assert.Equal(ChannelFriendRequestStatus.Blocked, blocked.Status);
        Assert.Equal("blocked", blocked.ErrorCode);

        _api.ClearReceivedCalls();
        ConnectorCommandRecord second = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");
        await _handler.SendAsync(second, CancellationToken.None);

        Assert.Equal("account_paused", _friends.Row(second.Id).ErrorCode);
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task Send_AlreadyFriends_SetsRowFailed()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("provider text must not be copied", 1004));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");

        await _handler.SendAsync(command, CancellationToken.None);

        ChannelFriendRequestRecord row = _friends.Row(command.Id);
        Assert.Equal(ChannelFriendRequestStatus.Failed, row.Status);
        Assert.Equal("already_friends", row.ErrorCode);
        Assert.DoesNotContain("provider text", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_TransientError_SetsRowFailedProviderError_AndIsNotRetried()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("connection reset"));
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");

        await _handler.SendAsync(command, CancellationToken.None);

        Assert.Equal("provider_error", _friends.Row(command.Id).ErrorCode);
        string line = Assert.Single(_logger.Messages, m => m.Contains("failed at the provider (HttpRequestException)", StringComparison.Ordinal));
        Assert.DoesNotContain("connection reset", line, StringComparison.Ordinal);
        await _api.Received(1).SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Command_WhenExpired_MakesNoProviderCall()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}", _time.GetUtcNow());

        await _handler.FindAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal(ConnectorCommandState.Expired, this.Written().State);
        Assert.Equal("expired", _friends.Row(command.Id).ErrorCode);
    }

    [Fact]
    public async Task Command_WithInvalidJson_FailsInvalidRequest()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, "{not json");

        await _handler.FindAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Contains("invalid_request", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Command_WhenRowMissingInTheCommandsOrganization_FailsInvalidRequest()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}", seedRow: false);

        await _handler.FindAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Contains("invalid_request", this.Written().Json, StringComparison.Ordinal);

        // A row of another organization with the same id is not visible either.
        ConnectorCommandRecord foreign = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}", seedRow: false);
        _friends.Seed(OrganizationId.NewVersion7(), foreign.Id, _account, ChannelFriendRequestKind.Lookup, _member);
        await _handler.FindAsync(foreign, CancellationToken.None);
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task Command_WhenAccountNotActive_FailsAccountNotActive()
    {
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");

        await _handler.FindAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal("account_not_active", _friends.Row(command.Id).ErrorCode);
    }

    [Fact]
    public async Task Processor_WithoutFriendStore_FinishesUnsupportedCommand()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([command], 0));
        ZaloCommandProcessor processor = new(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            Substitute.For<IMessageStateStore>(),
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        await processor.WhenIdleAsync();

        Assert.Empty(_api.ReceivedCalls());
        Assert.Contains("unsupported_command", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Processor_WithFriendStore_RoutesBothKinds()
    {
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile(string.Empty, string.Empty, null));
        ConnectorCommandRecord find = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");
        ConnectorCommandRecord send = this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}");
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([find, send], 0));
        ZaloCommandProcessor processor = new(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            Substitute.For<IMessageStateStore>(),
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions,
            null,
            _friends);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        await processor.WhenIdleAsync();

        Assert.Equal(ChannelFriendRequestStatus.NotFound, _friends.Row(find.Id).Status);
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(send.Id).Status);
    }

    [Fact]
    public async Task Logs_NeverContainPhoneUidOrGreeting()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429", null));
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile(ProviderUid, "Lan", null));

        await _handler.FindAsync(this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}"), CancellationToken.None);
        _ = _api.FindUserByPhoneAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException($"no answer for {Digits} {ProviderUid}"));
        ConnectorCommandRecord failedFind = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");
        await _handler.FindAsync(failedFind, CancellationToken.None);
        await _handler.SendAsync(this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\",\"greeting\":\"hello-greeting\"}}"), CancellationToken.None);
        await _handler.SendAsync(this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}"), CancellationToken.None);

        // The blocked send paused the account, so this find is refused before any provider call.
        ConnectorCommandRecord refusedFind = this.Command(ConnectorCommandKind.FindUserByPhone, $"{{\"phone\":\"{Digits}\"}}");
        await _handler.FindAsync(refusedFind, CancellationToken.None);

        Assert.Equal(ChannelFriendRequestStatus.Failed, _friends.Row(failedFind.Id).Status);
        Assert.Contains(_logger.Messages, m => m.Contains(refusedFind.Id.ToString(), StringComparison.Ordinal) && m.Contains("account_paused", StringComparison.Ordinal));
        Assert.NotEmpty(_logger.Messages);
        foreach (string message in _logger.Messages)
        {
            Assert.DoesNotContain(Digits, message, StringComparison.Ordinal);
            Assert.DoesNotContain("912345678", message, StringComparison.Ordinal);
            Assert.DoesNotContain(ProviderUid, message, StringComparison.Ordinal);
            Assert.DoesNotContain("hello-greeting", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Lan", message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Undo_Success_CallsTheApiOnce_WithTheProviderUserId_AndWithdrawsBothRows()
    {
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand();

        await _handler.UndoAsync(command, CancellationToken.None);

        await _api.Received(1).UndoFriendRequestAsync(Arg.Any<ZaloSession>(), ProviderUid, Arg.Any<CancellationToken>());
        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, _friends.Row(command.Id).Status);
        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, _friends.Row(sendId).Status);
        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Equal("{\"status\":\"withdrawn\"}", json);
        Assert.DoesNotContain(ProviderUid, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Undo_UndoRowExpiredDuringProviderCall_StillReportsWithdrawn()
    {
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand();
        _ = _api.UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _friends.Expire(command.Id, _time.GetUtcNow());
                return Task.CompletedTask;
            });

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, _friends.Row(sendId).Status);
        ChannelFriendRequestRecord undo = _friends.Row(command.Id);
        Assert.Equal(ChannelFriendRequestStatus.Failed, undo.Status);
        Assert.Equal(ChannelFriendRequestPolicy.ExpiredErrorCode, undo.ErrorCode);
        (ConnectorCommandState state, string json) = this.Written();
        Assert.Equal(ConnectorCommandState.Succeeded, state);
        Assert.Equal("{\"status\":\"withdrawn\"}", json);
    }

    [Fact]
    public async Task Undo_BlockLikeError_SetsUndoRowBlocked_LeavesSendRowSent_AndASecondCommandIsRefusedAccountPaused_WithoutCallingTheApi()
    {
        _ = _api.UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429 Too Many Requests", null));
        (ConnectorCommandRecord first, Guid sendId) = this.UndoCommand();

        await _handler.UndoAsync(first, CancellationToken.None);

        ChannelFriendRequestRecord blocked = _friends.Row(first.Id);
        Assert.Equal(ChannelFriendRequestStatus.Blocked, blocked.Status);
        Assert.Equal("blocked", blocked.ErrorCode);
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(sendId).Status);

        _api.ClearReceivedCalls();
        (ConnectorCommandRecord second, _) = this.UndoCommand();
        await _handler.UndoAsync(second, CancellationToken.None);

        Assert.Equal("account_paused", _friends.Row(second.Id).ErrorCode);
        Assert.Empty(_api.ReceivedCalls());
    }

    [Fact]
    public async Task Undo_Rejected_SetsUndoRowFailedRejected_AndLeavesSendRowSent()
    {
        _ = _api.UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("provider text must not be copied", 7));
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand();

        await _handler.UndoAsync(command, CancellationToken.None);

        ChannelFriendRequestRecord row = _friends.Row(command.Id);
        Assert.Equal(ChannelFriendRequestStatus.Failed, row.Status);
        Assert.Equal("rejected", row.ErrorCode);
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(sendId).Status);
        Assert.DoesNotContain("provider text", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Undo_TransientError_SetsFailedProviderError_AndIsNotRetried()
    {
        _ = _api.UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("connection reset"));
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand();

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Equal("provider_error", _friends.Row(command.Id).ErrorCode);
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(sendId).Status);
        await _api.Received(1).UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Undo_WhenTheSendRowIsNoLongerSent_FailsInvalidRequest_WithoutAProviderCall()
    {
        (ConnectorCommandRecord command, _) = this.UndoCommand(sendStatus: ChannelFriendRequestStatus.Withdrawn);

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal("invalid_request", _friends.Row(command.Id).ErrorCode);
    }

    [Fact]
    public async Task Undo_WhenTheSendRowBelongsToAnotherAccountOrProviderId_FailsInvalidRequest_WithoutAProviderCall()
    {
        (ConnectorCommandRecord otherAccount, _) = this.UndoCommand(sendAccount: Guid.CreateVersion7());
        (ConnectorCommandRecord otherUser, _) = this.UndoCommand(sendProviderUserId: "uid-someone-else");

        await _handler.UndoAsync(otherAccount, CancellationToken.None);
        await _handler.UndoAsync(otherUser, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal("invalid_request", _friends.Row(otherAccount.Id).ErrorCode);
        Assert.Equal("invalid_request", _friends.Row(otherUser.Id).ErrorCode);
    }

    [Fact]
    public async Task Undo_WhenExpired_MakesNoProviderCall()
    {
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand(expiresAt: _time.GetUtcNow());

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal(ConnectorCommandState.Expired, this.Written().State);
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(sendId).Status);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("{}")]
    [InlineData("{\"providerUserId\":\"\"}")]
    public async Task Undo_WithInvalidJson_OrMissingProviderUserId_FailsInvalidRequest(string json)
    {
        (ConnectorCommandRecord command, _) = this.UndoCommand(json: json);

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Contains("invalid_request", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Undo_WhenAccountNotActive_FailsAccountNotActive()
    {
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        (ConnectorCommandRecord command, _) = this.UndoCommand();

        await _handler.UndoAsync(command, CancellationToken.None);

        Assert.Empty(_api.ReceivedCalls());
        Assert.Equal("account_not_active", _friends.Row(command.Id).ErrorCode);
    }

    [Fact]
    public async Task Processor_WithoutFriendStore_FinishesUndoCommandUnsupported()
    {
        (ConnectorCommandRecord command, _) = this.UndoCommand();
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([command], 0));
        ZaloCommandProcessor processor = new(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            Substitute.For<IMessageStateStore>(),
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        await processor.WhenIdleAsync();

        Assert.Empty(_api.ReceivedCalls());
        Assert.Contains("unsupported_command", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Processor_WithFriendStore_RoutesUndoKind()
    {
        (ConnectorCommandRecord command, Guid sendId) = this.UndoCommand();
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([command], 0));
        ZaloCommandProcessor processor = new(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            Substitute.For<IMessageStateStore>(),
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions,
            null,
            _friends);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        await processor.WhenIdleAsync();

        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, _friends.Row(command.Id).Status);
        Assert.Equal(ChannelFriendRequestStatus.Withdrawn, _friends.Row(sendId).Status);
    }

    [Fact]
    public async Task Logs_NeverContainProviderIdForUndo()
    {
        _ = _api.UndoFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429", null));
        (ConnectorCommandRecord blocked, _) = this.UndoCommand();
        (ConnectorCommandRecord paused, _) = this.UndoCommand();
        _api.ClearReceivedCalls();

        await _handler.UndoAsync(blocked, CancellationToken.None);
        await _handler.UndoAsync(paused, CancellationToken.None);

        Assert.NotEmpty(_logger.Messages);
        foreach (string message in _logger.Messages)
        {
            Assert.DoesNotContain(ProviderUid, message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(ConnectorCommandKind.FindUserByPhone)]
    [InlineData(ConnectorCommandKind.SendFriendRequest)]
    [InlineData(ConnectorCommandKind.UndoFriendRequest)]
    public async Task Call_WithoutAnAnswer_Ends_IsNeverRecordedAsNotDone_AndTheNextCommandRuns(ConnectorCommandKind kind)
    {
        TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ZaloUserProfile> Never()
        {
            _ = called.TrySetResult();
            return new TaskCompletionSource<ZaloUserProfile>().Task;
        }

        _ = _api.FindUserByPhoneAsync(default!, default!, default).ReturnsForAnyArgs(_ => Never());
        _ = _api.SendFriendRequestAsync(default!, default!, default, default).ReturnsForAnyArgs(call => (string)call[1] == ProviderUid ? Never() : Task.CompletedTask);
        _ = _api.UndoFriendRequestAsync(default!, default!, default).ReturnsForAnyArgs(_ => Never());
        ConnectorCommandRecord command;
        Func<ConnectorCommandRecord, CancellationToken, Task> run;
        if (kind == ConnectorCommandKind.FindUserByPhone)
        {
            (command, run) = (this.Command(kind, $"{{\"phone\":\"{Digits}\"}}"), _handler.FindAsync);
        }
        else if (kind == ConnectorCommandKind.UndoFriendRequest)
        {
            (command, run) = (this.UndoCommand().Command, _handler.UndoAsync);
        }
        else
        {
            (command, run) = (this.Command(kind, $"{{\"providerUserId\":\"{ProviderUid}\"}}"), _handler.SendAsync);
        }

        Task running = run(command, CancellationToken.None);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(15));
        _time.Advance(TimeSpan.FromSeconds(31));
        await running.WaitAsync(TimeSpan.FromSeconds(15));

        if (kind == ConnectorCommandKind.FindUserByPhone)
        {
            // A lookup changes nothing at Zalo, so it may end as failed.
            Assert.Equal(ChannelFriendRequestStatus.Failed, _friends.Row(command.Id).Status);
            Assert.Contains("provider_error", this.Written().Json, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(ChannelFriendRequestStatus.Pending, _friends.Row(command.Id).Status);
            Assert.DoesNotContain(_commands.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync));
        }

        ConnectorCommandRecord next = this.Command(ConnectorCommandKind.SendFriendRequest, "{\"providerUserId\":\"uid-next\"}");
        await _handler.SendAsync(next, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(next.Id).Status);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Processor_CommandsOfOneAccount_AfterABlockedOne_MakeNoCall(int count)
    {
        TaskCompletionSource answer = this.HoldSends();
        ConnectorCommandRecord[] commands = [.. Enumerable.Range(0, count).Select(_ => this.SendCommand())];
        ZaloCommandProcessor processor = this.Processor(commands);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        _ = Assert.Single(_api.ReceivedCalls());
        answer.SetException(new ZaloApiException("HTTP 429 Too Many Requests", null));
        await processor.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));

        _ = Assert.Single(_api.ReceivedCalls());
        Assert.Equal(ChannelFriendRequestStatus.Blocked, _friends.Row(commands[0].Id).Status);
        Assert.All(commands.Skip(1), c => Assert.Equal("account_paused", _friends.Row(c.Id).ErrorCode));
    }

    [Fact]
    public async Task Processor_AnotherAccount_DoesNotWait()
    {
        TaskCompletionSource answer = this.HoldSends();
        Guid other = Guid.CreateVersion7();
        _ = _sessions.GetSession(other).Returns(TestData.Session(TestData.Material()));
        ConnectorCommandRecord held = this.SendCommand();
        ConnectorCommandRecord beside = this.SendCommand(account: other);
        ZaloCommandProcessor processor = this.Processor(held, beside);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);

        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(beside.Id).Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, _friends.Row(held.Id).Status);
        answer.SetResult();
        await processor.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(ChannelFriendRequestStatus.Sent, _friends.Row(held.Id).Status);
    }

    [Fact]
    public async Task Processor_CommandThatExpiredWhileWaiting_MakesNoCall()
    {
        TaskCompletionSource answer = this.HoldSends();
        ConnectorCommandRecord held = this.SendCommand();
        ConnectorCommandRecord waiting = this.SendCommand(expiresAt: _time.GetUtcNow().AddSeconds(10));
        ZaloCommandProcessor processor = this.Processor(held, waiting);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(11));
        answer.SetResult();
        await processor.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));

        _ = Assert.Single(_api.ReceivedCalls());
        Assert.Equal("expired", _friends.Row(waiting.Id).ErrorCode);
    }

    [Fact]
    public async Task Processor_RowNoLongerPendingAfterWaiting_MakesNoCall()
    {
        TaskCompletionSource answer = this.HoldSends();
        ConnectorCommandRecord held = this.SendCommand();
        ConnectorCommandRecord waiting = this.SendCommand();
        ZaloCommandProcessor processor = this.Processor(held, waiting);

        await processor.ProcessOrganizationAsync(_organization, CancellationToken.None);
        _friends.Expire(waiting.Id, _time.GetUtcNow());
        answer.SetResult();
        await processor.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));

        _ = Assert.Single(_api.ReceivedCalls());
        Assert.Contains("invalid_request", this.Written().Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Processor_StopWhileWaiting_ReturnsTheCommandToPending()
    {
        TaskCompletionSource answer = this.HoldSends();
        TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConnectorCommandRecord held = this.SendCommand();
        ConnectorCommandRecord waiting = this.SendCommand();
        ZaloCommandProcessor processor = this.Processor(held, waiting);
        using CancellationTokenSource stop = new();
        _ = _commands.ReleaseConnectorCommandAsync(_organization, waiting.Id, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = released.TrySetResult();
                return Task.FromResult(true);
            });

        await processor.ProcessOrganizationAsync(_organization, stop.Token);
        await stop.CancelAsync();

        // Given back while the first call is still at Zalo: it does not wait for its turn to learn of the stop.
        await released.Task.WaitAsync(TimeSpan.FromSeconds(30));
        answer.SetResult();
        await processor.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));

        _ = Assert.Single(_api.ReceivedCalls());
        await _commands.Received(1).ReleaseConnectorCommandAsync(_organization, waiting.Id, Arg.Any<CancellationToken>());
        await _commands.DidNotReceive().ReleaseConnectorCommandAsync(_organization, held.Id, Arg.Any<CancellationToken>());
        Assert.Equal(ChannelFriendRequestStatus.Pending, _friends.Row(waiting.Id).Status);
    }

    [Fact]
    public async Task Command_WhoseOutcomeCannotBeWritten_LeavesTheAccountFree()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("provider text", 1004));
        _friends.FailWrites = true;
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.SendAsync(this.SendCommand(), CancellationToken.None));

        _friends.FailWrites = false;
        ConnectorCommandRecord next = this.SendCommand();
        await _handler.SendAsync(next, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("already_friends", _friends.Row(next.Id).ErrorCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Block_ThatCouldNotBeRecorded_StillPausesTheAccount_UntilThePauseIsOver(bool writeFails)
    {
        ConnectorCommandRecord first = this.SendCommand();
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (!writeFails)
                {
                    // The Host gave up on the row while Zalo was still being asked.
                    _friends.Expire(first.Id, _time.GetUtcNow());
                }

                return Task.FromException(new ZaloApiException("HTTP 429 Too Many Requests", null));
            });
        _friends.FailWrites = writeFails;
        Exception? failed = await Record.ExceptionAsync(() => _handler.SendAsync(first, CancellationToken.None));
        Assert.Equal(writeFails, failed is not null);
        _friends.FailWrites = false;
        _api.ClearReceivedCalls();

        ConnectorCommandRecord during = this.SendCommand();
        await _handler.SendAsync(during, CancellationToken.None);
        Assert.Equal("account_paused", _friends.Row(during.Id).ErrorCode);
        Assert.Empty(_api.ReceivedCalls());

        _time.Advance(ChannelFriendRequestPolicy.PauseFor(1));
        await _handler.SendAsync(this.SendCommand(), CancellationToken.None);
        _ = Assert.Single(_api.ReceivedCalls());
    }

    [Fact]
    public async Task Block_ThatWasRecorded_PausesNoLongerThanItsRowSays()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429 Too Many Requests", null));
        await _handler.SendAsync(this.SendCommand(), CancellationToken.None);
        _api.ClearReceivedCalls();

        _time.Advance(ChannelFriendRequestPolicy.PauseFor(1));
        await _handler.SendAsync(this.SendCommand(), CancellationToken.None);

        _ = Assert.Single(_api.ReceivedCalls());
    }

    [Fact]
    public async Task Block_ThatCouldNotBeRecorded_AfterARecordedOne_PausesForTheSecondStep()
    {
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("HTTP 429 Too Many Requests", null));
        await _handler.SendAsync(this.SendCommand(), CancellationToken.None);
        _time.Advance(ChannelFriendRequestPolicy.PauseFor(1));

        _friends.FailWrites = true;
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.SendAsync(this.SendCommand(), CancellationToken.None));
        _friends.FailWrites = false;
        _api.ClearReceivedCalls();

        _time.Advance(ChannelFriendRequestPolicy.PauseFor(2) - TimeSpan.FromSeconds(1));
        ConnectorCommandRecord during = this.SendCommand();
        await _handler.SendAsync(during, CancellationToken.None);
        Assert.Equal("account_paused", _friends.Row(during.Id).ErrorCode);
        Assert.Empty(_api.ReceivedCalls());

        _time.Advance(TimeSpan.FromSeconds(1));
        await _handler.SendAsync(this.SendCommand(), CancellationToken.None);
        _ = Assert.Single(_api.ReceivedCalls());
    }

    // The first send stays at Zalo until the returned source is completed.
    private TaskCompletionSource HoldSends()
    {
        TaskCompletionSource answer = new();
        int calls = 0;
        _ = _api.SendFriendRequestAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref calls) == 1 ? answer.Task : Task.CompletedTask);
        return answer;
    }

    private ConnectorCommandRecord SendCommand(Guid? account = null, DateTimeOffset? expiresAt = null)
        => this.Command(ConnectorCommandKind.SendFriendRequest, $"{{\"providerUserId\":\"{ProviderUid}\"}}", expiresAt, account: account);

    private ZaloCommandProcessor Processor(params ConnectorCommandRecord[] claimed)
    {
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new ConnectorCommandClaim([.. claimed], 0));
        return new ZaloCommandProcessor(
            Substitute.For<IChannelAccountStore>(),
            _commands,
            Substitute.For<IMessageStateStore>(),
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, null, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions,
            null,
            _friends);
    }

    private (ConnectorCommandRecord Command, Guid SendId) UndoCommand(
        ChannelFriendRequestStatus sendStatus = ChannelFriendRequestStatus.Sent,
        Guid? sendAccount = null,
        string? sendProviderUserId = null,
        DateTimeOffset? expiresAt = null,
        string? json = null)
    {
        DateTimeOffset at = _time.GetUtcNow();
        Guid sendId = Guid.CreateVersion7();
        _friends.Add(new ChannelFriendRequestRecord
        {
            OrganizationId = _organization,
            Id = sendId,
            ChannelAccountId = sendAccount ?? _account,
            Kind = ChannelFriendRequestKind.Send,
            Status = sendStatus,
            ProviderUserId = sendProviderUserId ?? ProviderUid,
            RequestedByMemberId = _member,
            CreatedAt = at,
            UpdatedAt = at,
        });
        Guid undoId = Guid.CreateVersion7();
        _friends.Add(new ChannelFriendRequestRecord
        {
            OrganizationId = _organization,
            Id = undoId,
            ChannelAccountId = _account,
            Kind = ChannelFriendRequestKind.Undo,
            Status = ChannelFriendRequestStatus.Pending,
            ProviderUserId = ProviderUid,
            RelatedRequestId = sendId,
            RequestedByMemberId = _member,
            CreatedAt = at,
            UpdatedAt = at,
        });
        ConnectorCommandRecord command = new()
        {
            OrganizationId = _organization,
            Id = undoId,
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = ConnectorCommandKind.UndoFriendRequest,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = _member,
            ResultJson = json ?? $"{{\"providerUserId\":\"{ProviderUid}\"}}",
            ExpiresAt = expiresAt ?? at.AddSeconds(60),
        };
        return (command, sendId);
    }

    private (ConnectorCommandState State, string Json) Written()
    {
        NSubstitute.Core.ICall[] calls = [.. _commands.ReceivedCalls().Where(static c => c.GetMethodInfo().Name == nameof(IConnectorCommandStore.UpdateConnectorCommandAsync))];
        object?[] args = calls[^1].GetArguments();
        return ((ConnectorCommandState)args[2]!, (string)args[3]!);
    }

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json, DateTimeOffset? expiresAt = null, bool seedRow = true, Guid? account = null)
    {
        ConnectorCommandRecord command = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = account ?? _account,
            Kind = kind,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = _member,
            ResultJson = json,
            ExpiresAt = expiresAt ?? _time.GetUtcNow().AddSeconds(60),
        };
        if (seedRow)
        {
            _friends.Seed(
                _organization,
                command.Id,
                account ?? _account,
                kind == ConnectorCommandKind.FindUserByPhone ? ChannelFriendRequestKind.Lookup : ChannelFriendRequestKind.Send,
                _member);
        }

        return command;
    }

    private sealed class FakeFriendStore : IChannelFriendRequestStore
    {
        private readonly List<ChannelFriendRequestRecord> _rows = [];

        public bool FailWrites { get; set; }

        public void Add(ChannelFriendRequestRecord row) => _rows.Add(row);

        public Task<ChannelFriendReservation> TryReserveUndoAsync(ChannelFriendRequestRecord undoRow, AuditLogEntry audit, DateTimeOffset nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> CompleteUndoAsync(OrganizationId organizationId, Guid undoRequestId, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            int undo = _rows.FindIndex(r => r.OrganizationId == organizationId && r.Id == undoRequestId && r.Kind == ChannelFriendRequestKind.Undo
                && (r.Status == ChannelFriendRequestStatus.Pending || (r.Status == ChannelFriendRequestStatus.Failed && r.ErrorCode == ChannelFriendRequestPolicy.ExpiredErrorCode)));
            if (undo < 0)
            {
                return Task.FromResult(false);
            }

            Guid? target = _rows[undo].RelatedRequestId;
            if (_rows[undo].Status == ChannelFriendRequestStatus.Pending)
            {
                _rows[undo] = _rows[undo] with { Status = ChannelFriendRequestStatus.Withdrawn, UpdatedAt = nowUtc };
            }

            int send = _rows.FindIndex(r => r.OrganizationId == organizationId && r.Id == target && r.Status == ChannelFriendRequestStatus.Sent);
            if (send < 0)
            {
                return Task.FromResult(false);
            }

            _rows[send] = _rows[send] with { Status = ChannelFriendRequestStatus.Withdrawn, UpdatedAt = nowUtc };
            return Task.FromResult(true);
        }

        public ChannelFriendRequestRecord Row(Guid id) => _rows.Single(r => r.Id == id);

        // What the Host sweep does to a pending row that outlived its command lifetime.
        public void Expire(Guid id, DateTimeOffset nowUtc)
        {
            int index = _rows.FindIndex(r => r.Id == id);
            _rows[index] = _rows[index] with { Status = ChannelFriendRequestStatus.Failed, ErrorCode = ChannelFriendRequestPolicy.ExpiredErrorCode, UpdatedAt = nowUtc };
        }

        public void Seed(OrganizationId organization, Guid id, Guid account, ChannelFriendRequestKind kind, MemberId member)
            => _rows.Add(new ChannelFriendRequestRecord
            {
                OrganizationId = organization,
                Id = id,
                ChannelAccountId = account,
                Kind = kind,
                Status = ChannelFriendRequestStatus.Pending,
                RequestedByMemberId = member,
                CreatedAt = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero),
                UpdatedAt = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero),
            });

        public Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, AuditLogEntry audit, int dailyCap, DateTimeOffset nowUtc, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid? channelAccountId, DateTimeOffset nowUtc, TimeSpan commandLifetime, TimeSpan grace, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ChannelFriendRequestRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default)
            => Task.FromResult(_rows.FirstOrDefault(r => r.OrganizationId == organizationId && r.Id == id));

        public Task<ChannelFriendBlockStreak> GetBlockStreakAsync(OrganizationId organizationId, Guid channelAccountId, DateTimeOffset sinceUtc, CancellationToken ct = default)
        {
            ChannelFriendRequestRecord[] blocked = [.. _rows.Where(r => r.OrganizationId == organizationId && r.ChannelAccountId == channelAccountId && r.Status == ChannelFriendRequestStatus.Blocked && r.CreatedAt > sinceUtc)];
            return Task.FromResult(new ChannelFriendBlockStreak(blocked.Length, blocked.Length == 0 ? null : blocked.Max(static r => r.UpdatedAt)));
        }

        public Task<bool> SetOutcomeAsync(OrganizationId organizationId, Guid id, ChannelFriendRequestStatus status, string? providerUserId, string? errorCode, DateTimeOffset nowUtc, CancellationToken ct = default)
        {
            if (this.FailWrites)
            {
                throw new InvalidOperationException("The store is down.");
            }

            int index = _rows.FindIndex(r => r.OrganizationId == organizationId && r.Id == id && r.Status == ChannelFriendRequestStatus.Pending);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            _rows[index] = _rows[index] with { Status = status, ProviderUserId = providerUserId ?? _rows[index].ProviderUserId, ErrorCode = errorCode, UpdatedAt = nowUtc };
            return Task.FromResult(true);
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages => _messages;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _messages.Add(formatter(state, exception) + exception);
        }
    }
}
