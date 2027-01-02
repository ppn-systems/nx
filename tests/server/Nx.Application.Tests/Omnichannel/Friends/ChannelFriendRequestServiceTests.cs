// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Friends;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Friends;

public sealed class ChannelFriendRequestServiceTests
{
    private const string Phone = "+84 912 345 678";
    private const string PhoneDigits = "84912345678";

    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_otherAgent = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-00000000a201");
    private static readonly Guid s_zaloTwo = Guid.Parse("01930000-0000-7000-8000-00000000a202");
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-00000000a203");
    private static readonly Guid s_inactive = Guid.Parse("01930000-0000-7000-8000-00000000a204");
    private static readonly Guid s_zaloOfB = Guid.Parse("01930000-0000-7000-8000-00000000b201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryChannelFriendRequestStore _friends = new();
    private readonly CapturingLogger _logger = new();

    [Fact]
    public async Task Find_WithoutPermission_ReturnsForbidden_AndWritesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service
            .StartFindByPhoneAsync(Ctx(s_agent, "omnichannel.*", Permissions.OmnichannelChannelAccountManage), s_zalo, Phone)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_WithKillSwitchOff_ReturnsUnavailable_KillSwitchOff_AndWritesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(false).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        ChannelFriendRequestStarted send = await service.StartSendAsync(Agent(), s_zalo, Guid.NewGuid(), null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, result.Refusal);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, send.Refusal);
        Assert.Empty(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_OnFacebookAccount_ReturnsInvalid_CapabilityUnsupported()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_facebook, Phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.CapabilityUnsupported, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_OnAccountOfAnotherOrganization_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_zaloOfB, Phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_friends.Rows);
    }

    [Fact]
    public async Task Send_UsingALookupOfAnotherOrganization_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid foreign = this.SeedLookup(s_organizationB, s_outsider, s_zaloOfB, ChannelFriendRequestStatus.Found, "uid-b", this._time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartSendAsync(Agent(), s_zalo, foreign, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.LookupMissing, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_OnInactiveAccount_ReturnsConflict()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_inactive, Phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.AccountNotActive, result.Refusal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345678")]
    [InlineData("09a1234567")]
    public async Task Find_InvalidPhone_ReturnsInvalid_AndWritesNothing(string phone)
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_zalo, phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.InvalidPhone, result.Refusal);
        Assert.Empty(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_Valid_QueuesOneFindCommandWithDigitsOnly_AndOneLookupRow()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStarted result = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.FindUserByPhone, command.Kind);
        Assert.Equal(result.RequestId, command.Id);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(60), command.ExpiresAt);
        Assert.Equal(s_zalo, command.ChannelAccountId);
        using JsonDocument json = JsonDocument.Parse(command.PayloadJson);
        Assert.Equal(PhoneDigits, json.RootElement.GetProperty("phone").GetString());
        Assert.Equal($"{{\"phone\":\"{PhoneDigits}\"}}", command.PayloadJson);
        Assert.Equal(new FriendCommandRequest(PhoneDigits), JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest));

        ChannelFriendRequestRecord row = Assert.Single(_friends.Rows);
        Assert.Equal(command.Id, row.Id);
        Assert.Equal(ChannelFriendRequestStatus.Pending, row.Status);
        Assert.Equal(ChannelFriendRequestKind.Lookup, row.Kind);
        Assert.Null(row.ProviderUserId);
        Assert.DoesNotContain(PhoneDigits, row.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_DailyCap_Refuses31stLookup_WithRateLimited()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        for (int i = 0; i < 29; i++)
        {
            _ = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.NotFound, null, now - TimeSpan.FromHours(1));
        }

        // A row 25 hours old does not count.
        _ = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.NotFound, null, now - TimeSpan.FromHours(25));

        Assert.Equal(OpStatus.Ok, (await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true)).Status);
        ChannelFriendRequestStarted refused = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        Assert.Equal(OpStatus.RateLimited, refused.Status);
        Assert.Equal(ChannelFriendRequestRefusal.DailyCapReached, refused.Refusal);
        _ = Assert.Single(_store.Commands);

        // Another account of the same organization is unaffected.
        Assert.Equal(OpStatus.Ok, (await service.StartFindByPhoneAsync(Agent(), s_zaloTwo, Phone).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Send_WithoutAPriorFoundLookup_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        Guid[] unusable =
        [
            Guid.NewGuid(),
            this.SeedLookup(s_organizationA, s_otherAgent, s_zalo, ChannelFriendRequestStatus.Found, "uid-1", now),
            this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.NotFound, null, now),
            this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-2", now - TimeSpan.FromMinutes(31)),
            this.SeedLookup(s_organizationA, s_agent, s_zaloTwo, ChannelFriendRequestStatus.Found, "uid-3", now),
        ];

        foreach (Guid lookup in unusable)
        {
            ChannelFriendRequestStarted result = await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, result.Status);
            Assert.Equal(ChannelFriendRequestRefusal.LookupMissing, result.Refusal);
        }

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Send_ToAPersonWhoseRequestIsOpen_IsRefused_AndQueuesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        _ = _invites.HasOpenCardAsync(s_organizationA, s_zalo, "uid-open", Arg.Any<CancellationToken>()).Returns(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-open", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.FriendRequestOpen, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Send_Valid_TakesProviderUserIdFromTheLookup_AndQueuesOneSendCommand()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-9", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartSendAsync(Agent(), s_zalo, lookup, "  ").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.SendFriendRequest, command.Kind);
        using JsonDocument json = JsonDocument.Parse(command.PayloadJson);
        Assert.Equal("uid-9", json.RootElement.GetProperty("providerUserId").GetString());
        Assert.False(json.RootElement.TryGetProperty("greeting", out _));
        Assert.False(json.RootElement.TryGetProperty("phone", out _));
        Assert.Equal("{\"providerUserId\":\"uid-9\"}", command.PayloadJson);
        Assert.Equal(new FriendCommandRequest(ProviderUserId: "uid-9"), JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest));
        ChannelFriendRequestRecord row = _friends.Rows.Single(r => r.Id == command.Id);
        Assert.Equal(ChannelFriendRequestKind.Send, row.Kind);
        Assert.Equal(lookup, row.RelatedRequestId);
        Assert.Equal("uid-9", row.ProviderUserId);
    }

    [Fact]
    public async Task Send_SameContactWithin24Hours_ReturnsRateLimited_CooldownActive()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid first = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-c", _time.GetUtcNow());
        Assert.Equal(OpStatus.Ok, (await service.StartSendAsync(Agent(), s_zalo, first, null).ConfigureAwait(true)).Status);

        _time.Advance(TimeSpan.FromHours(23));
        Guid second = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-c", _time.GetUtcNow());
        ChannelFriendRequestStarted refused = await service.StartSendAsync(Agent(), s_zalo, second, null).ConfigureAwait(true);
        Assert.Equal(OpStatus.RateLimited, refused.Status);
        Assert.Equal(ChannelFriendRequestRefusal.CooldownActive, refused.Refusal);

        // Another contact and another account are unaffected.
        Guid other = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-d", _time.GetUtcNow());
        Assert.Equal(OpStatus.Ok, (await service.StartSendAsync(Agent(), s_zalo, other, null).ConfigureAwait(true)).Status);
        Guid otherAccount = this.SeedLookup(s_organizationA, s_agent, s_zaloTwo, ChannelFriendRequestStatus.Found, "uid-c", _time.GetUtcNow());
        Assert.Equal(OpStatus.Ok, (await service.StartSendAsync(Agent(), s_zaloTwo, otherAccount, null).ConfigureAwait(true)).Status);

        _time.Advance(TimeSpan.FromHours(2));
        Guid later = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-c", _time.GetUtcNow());
        Assert.Equal(OpStatus.Ok, (await service.StartSendAsync(Agent(), s_zalo, later, null).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Send_DailyCap_Refuses31stSend()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        for (int i = 0; i < 30; i++)
        {
            Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, $"uid-{i}", _time.GetUtcNow());
            Assert.Equal(OpStatus.Ok, (await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true)).Status);
        }

        Guid extra = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-extra", _time.GetUtcNow());
        ChannelFriendRequestStarted refused = await service.StartSendAsync(Agent(), s_zalo, extra, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.RateLimited, refused.Status);
        Assert.Equal(ChannelFriendRequestRefusal.DailyCapReached, refused.Refusal);
    }

    [Fact]
    public async Task Send_InvalidGreeting_ReturnsInvalid()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-g", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartSendAsync(Agent(), s_zalo, lookup, new string('x', 121)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.InvalidGreeting, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 9, true)]
    [InlineData(2, 11, false)]
    [InlineData(4, 359, true)]
    [InlineData(4, 361, false)]
    public async Task BlockedAccount_RefusesBothStarts_UntilBackoffElapses(int blocks, int minutesAfter, bool refused)
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        DateTimeOffset blockedAt = _time.GetUtcNow();
        for (int i = 0; i < blocks; i++)
        {
            _friends.Seed(new ChannelFriendRequestRecord
            {
                OrganizationId = s_organizationA,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = s_zalo,
                Kind = ChannelFriendRequestKind.Send,
                Status = ChannelFriendRequestStatus.Blocked,
                ProviderUserId = $"blocked-{i}",
                RequestedByMemberId = s_agent,
                ErrorCode = "blocked",
                CreatedAt = blockedAt,
                UpdatedAt = blockedAt,
            });
        }

        _time.Advance(TimeSpan.FromMinutes(minutesAfter));
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-p", _time.GetUtcNow());

        ChannelFriendRequestStarted find = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        ChannelFriendRequestStarted send = await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true);

        if (refused)
        {
            Assert.Equal(OpStatus.RateLimited, find.Status);
            Assert.Equal(ChannelFriendRequestRefusal.AccountPaused, find.Refusal);
            Assert.Equal(ChannelFriendRequestRefusal.AccountPaused, send.Refusal);
        }
        else
        {
            Assert.Equal(OpStatus.Ok, find.Status);
            Assert.Equal(OpStatus.Ok, send.Status);
        }
    }

    [Fact]
    public async Task GetOutcome_ByTheRequester_ReturnsStatusAndDisplayName_ButNeverTheRequestJson()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        ChannelFriendRequestStarted started = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        ChannelFriendRequestOutcome pending = await service.GetOutcomeAsync(Agent(), started.RequestId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, pending.Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, pending.RequestStatus);
        Assert.Empty(pending.DisplayName);
        Assert.DoesNotContain(PhoneDigits, pending.ToString(), StringComparison.Ordinal);

        _ = await _friends
            .SetOutcomeAsync(s_organizationA, started.RequestId, ChannelFriendRequestStatus.Found, "uid-f", null, _time.GetUtcNow())
            .ConfigureAwait(true);
        await _store
            .UpdateConnectorCommandAsync(s_organizationA, started.RequestId, ConnectorCommandState.Succeeded, "{\"status\":\"found\",\"displayName\":\"Lan\"}")
            .ConfigureAwait(true);

        ChannelFriendRequestOutcome found = await service.GetOutcomeAsync(Agent(), started.RequestId).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestStatus.Found, found.RequestStatus);
        Assert.Equal("Lan", found.DisplayName);
        Assert.DoesNotContain("uid-f", found.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOutcome_ByAnotherAgentWithThePermission_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        ChannelFriendRequestStarted started = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        ChannelFriendRequestOutcome other = await service.GetOutcomeAsync(Ctx(s_otherAgent, Permissions.OmnichannelFriendRequestSend), started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, other.Status);
        Assert.Empty(other.DisplayName);
    }

    [Fact]
    public async Task GetOutcome_ByAnAgentOfAnotherOrganization_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        ChannelFriendRequestStarted started = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        ChannelFriendRequestOutcome other = await service
            .GetOutcomeAsync(Ctx(s_outsider, s_organizationB, Permissions.OmnichannelFriendRequestSend), started.RequestId)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, other.Status);
    }

    [Fact]
    public async Task GetOutcome_WithoutPermission_ReturnsForbidden()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestOutcome result = await service.GetOutcomeAsync(Ctx(s_agent, "omnichannel.*"), Guid.NewGuid()).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task Send_WithoutPermission_ReturnsForbidden_AndWritesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-f", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service
            .StartSendAsync(Ctx(s_agent, "omnichannel.*", Permissions.OmnichannelChannelAccountManage), s_zalo, lookup, "hello")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        _ = Assert.Single(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task StoreFailure_OnReserve_PropagatesAndQueuesNoCommand()
    {
        await this.SeedAsync().ConfigureAwait(true);
        ThrowingStore failing = new();
        ChannelFriendRequestService service = this.Build(failing, true);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartFindByPhoneAsync(Agent(), s_zalo, Phone)).ConfigureAwait(true);

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Logs_ContainNoPhoneGreetingOrProviderId()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-secret-77", _time.GetUtcNow());

        _ = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        _ = await service.StartFindByPhoneAsync(Agent(), s_zalo, "12345").ConfigureAwait(true);
        _ = await service.StartSendAsync(Agent(), s_zalo, lookup, "hello-greeting").ConfigureAwait(true);

        Assert.NotEmpty(_logger.Messages);
        foreach (string message in _logger.Messages)
        {
            Assert.False(LogPrivacy.ContainsDigitRun(message, 7), message);
            Assert.DoesNotContain("uid-secret-77", message, StringComparison.Ordinal);
            Assert.DoesNotContain("hello-greeting", message, StringComparison.Ordinal);
            Assert.DoesNotContain(Phone, message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Undo_WithoutPermission_ReturnsForbidden_AndWritesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service
            .StartUndoAsync(Ctx(s_agent, "omnichannel.*", Permissions.OmnichannelChannelAccountManage), s_zalo, sent)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        _ = Assert.Single(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_WithKillSwitchOff_ReturnsUnavailable_KillSwitchOff_AndWritesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(false).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, result.Refusal);
        _ = Assert.Single(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_OnFacebookAccount_ReturnsInvalid_CapabilityUnsupported()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_facebook, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_facebook, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.CapabilityUnsupported, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_OnInactiveAccount_ReturnsConflict()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_inactive, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_inactive, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.AccountNotActive, result.Refusal);
    }

    [Fact]
    public async Task Undo_OnAccountOfAnotherOrganization_ReturnsNotFound()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationB, s_zaloOfB, "uid-b", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zaloOfB, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_OfARequestOfAnotherOrganization_ReturnsNotFound_UndoTargetMissing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid foreign = this.SeedSent(s_organizationB, s_zaloOfB, "uid-b", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, foreign).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_OfARequestOfAnotherChannelAccount_ReturnsNotFound_UndoTargetMissing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid other = this.SeedSent(s_organizationA, s_zaloTwo, "uid-u2", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, other).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("failed")]
    [InlineData("blocked")]
    [InlineData("withdrawn")]
    [InlineData("forgotten")]
    [InlineData("lookup")]
    [InlineData("undo")]
    [InlineData("unknown")]
    [InlineData("empty")]
    public async Task Undo_OfARowThatIsNotSent_ReturnsNotFound_UndoTargetMissing(string shape)
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        Guid target = shape switch
        {
            "pending" => this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Pending, "uid-x", now),
            "failed" => this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Failed, "uid-x", now),
            "blocked" => this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Blocked, "uid-x", now - TimeSpan.FromDays(2)),
            "withdrawn" => this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Withdrawn, "uid-x", now),
            "lookup" => this.SeedRow(ChannelFriendRequestKind.Lookup, ChannelFriendRequestStatus.Found, "uid-x", now),
            "undo" => this.SeedRow(ChannelFriendRequestKind.Undo, ChannelFriendRequestStatus.Pending, "uid-x", now),
            // Sent, with the person's id emptied by retention.
            "forgotten" => this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Sent, null, now - TimeSpan.FromDays(91)),
            "empty" => Guid.Empty,
            _ => Guid.NewGuid(),
        };

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, target).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_ByAnotherMemberWithThePermission_Succeeds_AndQueuesOneUndoCommand()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Ctx(s_otherAgent, Permissions.OmnichannelFriendRequestSend), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandKind.UndoFriendRequest, command.Kind);
    }

    [Fact]
    public async Task Undo_Valid_QueuesOneUndoCommandWithProviderUserIdOnly_AndOneUndoRow()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(result.RequestId, command.Id);
        Assert.Equal((short)23, (short)command.Kind);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(60), command.ExpiresAt);
        using (JsonDocument json = JsonDocument.Parse(command.PayloadJson))
        {
            Assert.Equal("uid-u1", json.RootElement.GetProperty("providerUserId").GetString());
            Assert.False(json.RootElement.TryGetProperty("phone", out _));
            Assert.False(json.RootElement.TryGetProperty("greeting", out _));
        }

        Assert.Equal("{\"providerUserId\":\"uid-u1\"}", command.PayloadJson);
        Assert.Equal(new FriendCommandRequest(ProviderUserId: "uid-u1"), JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest));

        ChannelFriendRequestRecord row = Assert.IsType<ChannelFriendRequestRecord>(await _friends.GetAsync(s_organizationA, result.RequestId).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestKind.Undo, row.Kind);
        Assert.Equal(ChannelFriendRequestStatus.Pending, row.Status);
        Assert.Equal(sent, row.RelatedRequestId);
        Assert.Equal(s_agent, row.RequestedByMemberId);
    }

    [Fact]
    public async Task Undo_WhileAnotherUndoIsPending_ReturnsNotFound_UndoTargetMissing_AndQueuesNothing()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());
        Assert.Equal(OpStatus.Ok, (await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true)).Status);

        ChannelFriendRequestStarted second = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, second.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, second.Refusal);
        _ = Assert.Single(_store.Commands);
    }

    [Fact]
    public async Task Undo_AfterAFailedUndo_MayBeRetried()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());
        ChannelFriendRequestStarted first = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);
        Assert.True(await _friends.SetOutcomeAsync(s_organizationA, first.RequestId, ChannelFriendRequestStatus.Failed, null, "rejected", _time.GetUtcNow()).ConfigureAwait(true));

        ChannelFriendRequestStarted retry = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, retry.Status);
        Assert.Equal(2, _store.Commands.Count);
    }

    [Fact]
    public async Task Undo_DoesNotConsumeTheLookupOrSendCap()
    {
        await this.SeedAsync().ConfigureAwait(true);
        ChannelFriendRequestService service = this.Build(_friends, true, 1);
        DateTimeOffset now = _time.GetUtcNow();
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-c1", now);
        _ = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-c1", now);

        ChannelFriendRequestStarted undo = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, undo.Status);
    }

    [Fact]
    public async Task Undo_WhenAccountIsPaused_ReturnsRateLimited_AccountPaused()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        DateTimeOffset now = _time.GetUtcNow();
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", now);
        _ = this.SeedRow(ChannelFriendRequestKind.Send, ChannelFriendRequestStatus.Blocked, "uid-b", now);

        ChannelFriendRequestStarted result = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.RateLimited, result.Status);
        Assert.Equal(ChannelFriendRequestRefusal.AccountPaused, result.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_StoreFailure_PropagatesAndQueuesNoCommand()
    {
        await this.SeedAsync().ConfigureAwait(true);
        ChannelFriendRequestService service = this.Build(new ThrowingStore(true), true);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartUndoAsync(Agent(), s_zalo, Guid.NewGuid())).ConfigureAwait(true);

        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_ExpiresAnUnansweredUndoCommand_ViaTheLazyPath()
    {
        await this.SeedAsync().ConfigureAwait(true);
        InMemoryChannelFriendRequestStore friends = new(_store);
        ChannelFriendRequestService service = this.Build(friends, true);
        Guid sent = Guid.CreateVersion7();
        friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationA,
            Id = sent,
            ChannelAccountId = s_zalo,
            Kind = ChannelFriendRequestKind.Send,
            Status = ChannelFriendRequestStatus.Sent,
            ProviderUserId = "uid-u1",
            RequestedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow() - TimeSpan.FromDays(1),
            UpdatedAt = _time.GetUtcNow() - TimeSpan.FromDays(1),
        });
        ChannelFriendRequestStarted first = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        _time.Advance(ChannelFriendRequestPolicy.CommandLifetime + ChannelFriendRequestPolicy.ExpiryGrace + TimeSpan.FromSeconds(1));
        ChannelFriendRequestStarted second = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        ChannelFriendRequestRecord expired = Assert.IsType<ChannelFriendRequestRecord>(await friends.GetAsync(s_organizationA, first.RequestId).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestStatus.Failed, expired.Status);
        Assert.Equal("expired", expired.ErrorCode);
        ChannelFriendRequestRecord send = Assert.IsType<ChannelFriendRequestRecord>(await friends.GetAsync(s_organizationA, sent).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestStatus.Sent, send.Status);
        ConnectorCommandRecord expiredCommand = Assert.Single(_store.Commands, c => c.Id == first.RequestId);
        Assert.Equal(ConnectorCommandState.Expired, expiredCommand.State);
        Assert.Contains("expired", expiredCommand.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOutcome_OfAnUndo_IsReadableOnlyByTheMemberWhoStartedIt()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-u1", _time.GetUtcNow());
        ChannelFriendRequestStarted undo = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        ChannelFriendRequestOutcome own = await service.GetOutcomeAsync(Agent(), undo.RequestId).ConfigureAwait(true);
        ChannelFriendRequestOutcome other = await service.GetOutcomeAsync(Ctx(s_otherAgent, Permissions.OmnichannelFriendRequestSend), undo.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, own.Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, own.RequestStatus);
        Assert.Equal(OpStatus.NotFound, other.Status);
    }

    [Fact]
    public async Task Logs_ContainNoProviderIdForUndo()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent(s_organizationA, s_zalo, "uid-secret-88", _time.GetUtcNow());

        _ = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);
        _ = await service.StartUndoAsync(Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.NotEmpty(_logger.Messages);
        foreach (string message in _logger.Messages)
        {
            Assert.DoesNotContain("uid-secret-88", message, StringComparison.Ordinal);
            Assert.False(LogPrivacy.ContainsDigitRun(message, 7), message);
        }
    }

    private Guid SeedSent(OrganizationId organization, Guid account, string providerUserId, DateTimeOffset at)
    {
        Guid id = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = account,
            Kind = ChannelFriendRequestKind.Send,
            Status = ChannelFriendRequestStatus.Sent,
            ProviderUserId = providerUserId,
            RequestedByMemberId = s_agent,
            CreatedAt = at,
            UpdatedAt = at,
        });
        return id;
    }

    private Guid SeedRow(ChannelFriendRequestKind kind, ChannelFriendRequestStatus status, string? providerUserId, DateTimeOffset at)
    {
        Guid id = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationA,
            Id = id,
            ChannelAccountId = s_zalo,
            Kind = kind,
            Status = status,
            ProviderUserId = providerUserId,
            RequestedByMemberId = s_agent,
            CreatedAt = at,
            UpdatedAt = at,
        });
        return id;
    }

    private static RequestContext Agent() => Ctx(s_agent, Permissions.OmnichannelFriendRequestSend);

    private static RequestContext Ctx(MemberId member, params string[] permissions) => Ctx(member, s_organizationA, permissions);

    private static RequestContext Ctx(MemberId member, OrganizationId organization, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private Guid SeedLookup(OrganizationId organization, MemberId member, Guid account, ChannelFriendRequestStatus status, string? providerUserId, DateTimeOffset at)
    {
        Guid id = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = account,
            Kind = ChannelFriendRequestKind.Lookup,
            Status = status,
            ProviderUserId = providerUserId,
            RequestedByMemberId = member,
            CreatedAt = at,
            UpdatedAt = at,
        });
        return id;
    }

    [Fact]
    public async Task Get_WhenTheConnectorNeverAnswers_ReturnsFailedExpired_AndClearsThePhone()
    {
        await this.SeedAsync().ConfigureAwait(true);
        InMemoryChannelFriendRequestStore friends = new(_store);
        ChannelFriendRequestService service = this.Build(friends, true);
        ChannelFriendRequestStarted started = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, started.Status);
        Assert.Contains(PhoneDigits, Assert.Single(_store.Commands).PayloadJson, StringComparison.Ordinal);

        ChannelFriendRequestOutcome early = await service.GetOutcomeAsync(Agent(), started.RequestId).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestStatus.Pending, early.RequestStatus);

        _time.Advance(ChannelFriendRequestPolicy.CommandLifetime + ChannelFriendRequestPolicy.ExpiryGrace + TimeSpan.FromSeconds(1));
        ChannelFriendRequestOutcome late = await service.GetOutcomeAsync(Agent(), started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, late.Status);
        Assert.Equal(ChannelFriendRequestStatus.Failed, late.RequestStatus);
        Assert.Equal("expired", late.ErrorCode);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(ConnectorCommandState.Expired, command.State);
        Assert.DoesNotContain(PhoneDigits, command.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_ExpiresAnEarlierUnansweredCommandOfTheSameAccount_AndItStillCountsAgainstTheCap()
    {
        await this.SeedAsync().ConfigureAwait(true);
        InMemoryChannelFriendRequestStore friends = new(_store);
        ChannelFriendRequestService service = this.Build(friends, true);
        ChannelFriendRequestStarted first = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromMinutes(5));
        ChannelFriendRequestStarted second = await service.StartFindByPhoneAsync(Agent(), s_zalo, "+84 912 345 679").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        ChannelFriendRequestRecord expired = Assert.IsType<ChannelFriendRequestRecord>(await friends.GetAsync(s_organizationA, first.RequestId).ConfigureAwait(true));
        Assert.Equal(ChannelFriendRequestStatus.Failed, expired.Status);
        Assert.Equal(2, friends.Rows.Count);
        Assert.DoesNotContain(_store.Commands, c => c.PayloadJson.Contains(PhoneDigits, StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartedLookupSendAndWithdrawal_EachCarryOneAuditEntryOfIds()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-audit-1", _time.GetUtcNow());

        ChannelFriendRequestStarted find = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        ChannelFriendRequestStarted send = await service.StartSendAsync(Agent(), s_zalo, lookup, "hello-greeting").ConfigureAwait(true);
        _ = await _friends.SetOutcomeAsync(s_organizationA, send.RequestId, ChannelFriendRequestStatus.Sent, null, null, _time.GetUtcNow()).ConfigureAwait(true);
        ChannelFriendRequestStarted undo = await service.StartUndoAsync(Agent(), s_zalo, send.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, undo.Status);
        Assert.Equal(
            [AuditAction.FriendLookupStarted, AuditAction.FriendRequestStarted, AuditAction.FriendRequestWithdrawn],
            _friends.Audits.Select(static a => a.Action));
        Assert.Equal(
            [find.RequestId, send.RequestId, undo.RequestId],
            _friends.Audits.Select(a => Detail(a).GetProperty("requestId").GetGuid()));
        Assert.All(_friends.Audits, a =>
        {
            Assert.Equal(s_organizationA, a.OrganizationId);
            Assert.Equal(s_agent, a.ActorMemberId);
            Assert.Equal(AuditTargetKind.ChannelAccount, a.TargetKind);
            Assert.Equal(s_zalo, a.TargetId);
            Assert.Equal(["channelAccountId", "requestId"], Detail(a).EnumerateObject().Select(static p => p.Name));
        });
        Assert.Empty(await this.AuditsAsync(AuditAction.FriendAttemptRefused).ConfigureAwait(true));
    }

    [Fact]
    public async Task RefusedByDailyCapCooldownAndPause_AuditsTheRefusalCode()
    {
        await this.SeedAsync().ConfigureAwait(true);
        ChannelFriendRequestService service = this.Build(_friends, true, dailyCap: 1);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-cool", _time.GetUtcNow());
        // The seeded lookup already fills the lookup cap of one.
        _ = await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true);

        ChannelFriendRequestStarted cooldown = await service.StartSendAsync(Agent(), s_zalo, lookup, null).ConfigureAwait(true);
        ChannelFriendRequestStarted cap = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationA,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = s_zalo,
            Kind = ChannelFriendRequestKind.Lookup,
            Status = ChannelFriendRequestStatus.Blocked,
            RequestedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        ChannelFriendRequestStarted paused = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);

        Assert.Equal(ChannelFriendRequestRefusal.CooldownActive, cooldown.Refusal);
        Assert.Equal(ChannelFriendRequestRefusal.DailyCapReached, cap.Refusal);
        Assert.Equal(ChannelFriendRequestRefusal.AccountPaused, paused.Refusal);
        AuditLogEntry[] refused = await this.AuditsAsync(AuditAction.FriendAttemptRefused).ConfigureAwait(true);
        Assert.Equal(
            new[] { (int)ChannelFriendRequestRefusal.AccountPaused, (int)ChannelFriendRequestRefusal.CooldownActive, (int)ChannelFriendRequestRefusal.DailyCapReached }.Order(),
            refused.Select(static a => JsonElement.Parse(a.DetailJson!).GetProperty("refusal").GetInt32()).Order());
        Assert.All(refused, a => Assert.Equal(s_zalo, a.TargetId));
        Assert.Empty(await this.AuditsAsync(AuditAction.FriendAttemptRefused, s_organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task AuditRows_ContainNoPhoneNameGreetingOrProviderId()
    {
        await this.SeedAsync().ConfigureAwait(true);
        ChannelFriendRequestService service = this.Build(_friends, true, dailyCap: 2);
        Guid lookup = this.SeedLookup(s_organizationA, s_agent, s_zalo, ChannelFriendRequestStatus.Found, "uid-secret-77", _time.GetUtcNow());

        _ = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        ChannelFriendRequestStarted send = await service.StartSendAsync(Agent(), s_zalo, lookup, "hello-greeting").ConfigureAwait(true);
        _ = await service.StartSendAsync(Agent(), s_zalo, lookup, "hello-greeting").ConfigureAwait(true);
        _ = await service.StartFindByPhoneAsync(Agent(), s_zalo, Phone).ConfigureAwait(true);
        _ = await _friends.SetOutcomeAsync(s_organizationA, send.RequestId, ChannelFriendRequestStatus.Sent, null, null, _time.GetUtcNow()).ConfigureAwait(true);
        _ = await service.StartUndoAsync(Agent(), s_zalo, send.RequestId).ConfigureAwait(true);

        string[] details =
        [
            .. _friends.Audits.Select(static a => a.DetailJson!),
            .. (await this.AuditsAsync(AuditAction.FriendAttemptRefused).ConfigureAwait(true)).Select(static a => a.DetailJson!),
        ];
        Assert.Equal(5, details.Length);
        foreach (string detail in details)
        {
            foreach (string secret in new[] { Phone, PhoneDigits, "912345678", "uid-secret-77", "hello-greeting", "Member" })
            {
                Assert.DoesNotContain(secret, detail, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task AuditFailure_FailsTheStart_BeforeAConnectorCommandExists()
    {
        ChannelFriendRequestService service = await this.CreateAsync(true).ConfigureAwait(true);
        _friends.FailAudit = true;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartFindByPhoneAsync(Agent(), s_zalo, Phone)).ConfigureAwait(true);

        Assert.Empty(_friends.Rows);
        Assert.Empty(_store.Commands);
    }

    private static JsonElement Detail(AuditLogEntry entry)
        => JsonElement.Parse(entry.DetailJson!);

    private async Task<AuditLogEntry[]> AuditsAsync(AuditAction action, OrganizationId? organization = null)
    {
        IReadOnlyList<AuditLogListItem> items = await _identity
            .ListAuditEntriesAsync(organization ?? s_organizationA, new AuditLogQuery { Actions = [action], Limit = 100 })
            .ConfigureAwait(false);
        return [.. items.Select(static i => i.Entry)];
    }

    [Theory]
    [InlineData(ChannelFriendInviteAnswer.Accept, ConnectorCommandKind.AcceptFriendRequest)]
    [InlineData(ChannelFriendInviteAnswer.Decline, ConnectorCommandKind.DeclineFriendRequest)]
    public async Task Answer_WritesTheProviderUserIdAsTheConnectorReadsIt(ChannelFriendInviteAnswer answer, ConnectorCommandKind kind)
    {
        _ = await this.CreateAsync(true).ConfigureAwait(true);
        Guid conversationId = Guid.CreateVersion7();
        _store.SeedConversation(new ConversationRecord
        {
            OrganizationId = s_organizationA,
            Id = conversationId,
            ChannelAccountId = s_zalo,
            ProviderThreadId = "uid-in",
            State = ConversationState.Open,
            Kind = ChannelConversationKind.Direct,
            ContactId = Guid.CreateVersion7(),
        }, "Customer");
        ChannelMessageRecord message = _store.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = s_organizationA,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            Body = string.Empty,
            CreatedAt = _time.GetUtcNow(),
            FriendInvite = new ChannelFriendInviteRecord(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, _time.GetUtcNow()),
        });
        ConnectorCommandRecord? queued = null;
        _ = _invites
            .ReserveAsync(Arg.Any<ChannelFriendRequestRecord>(), Arg.Do<ConnectorCommandRecord>(c => queued = c), Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.Done, null));
        ChannelFriendInviteService service = new(
            _store, _store, _friends, _invites, _identity, new CallerAccessGuard(_identity, _store), ChannelFriendAnswerSettings.Default, _time, _logger);

        RequestContext agent = Ctx(s_agent, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);
        Assert.Equal(OpStatus.Ok, (await service.AnswerAsync(agent, conversationId, message.Id, answer).ConfigureAwait(true)).Status);

        Assert.Equal(kind, queued!.Kind);
        Assert.Equal("{\"providerUserId\":\"uid-in\"}", queued.PayloadJson);
        Assert.Equal(new FriendCommandRequest(ProviderUserId: "uid-in"), JsonSerializer.Deserialize(queued.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest));
    }

    private async Task<ChannelFriendRequestService> CreateAsync(bool enabled)
    {
        await this.SeedAsync().ConfigureAwait(false);
        return this.Build(_friends, enabled);
    }

    private readonly IChannelFriendInviteStore _invites = Substitute.For<IChannelFriendInviteStore>();

    private ChannelFriendRequestService Build(IChannelFriendRequestStore friends, bool enabled, int dailyCap = 30)
    {
        CallerAccessGuard guard = new(_identity, _store);
        return new ChannelFriendRequestService(
            _store,
            friends,
            _store,
            _identity,
            guard,
            new ChannelFriendRequestSettings(enabled, dailyCap),
            _invites,
            _time,
            _logger);
    }

    private async Task SeedAsync()
    {
        await this.SeedMemberAsync(s_organizationA, s_agent).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_otherAgent).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_outsider).ConfigureAwait(false);

        SeedAccount(s_organizationA, s_zalo, ChannelKind.ZaloPersonal, ChannelAccountState.Active);
        SeedAccount(s_organizationA, s_zaloTwo, ChannelKind.ZaloPersonal, ChannelAccountState.Active);
        SeedAccount(s_organizationA, s_facebook, ChannelKind.FacebookPage, ChannelAccountState.Active);
        SeedAccount(s_organizationA, s_inactive, ChannelKind.ZaloPersonal, ChannelAccountState.Degraded);
        SeedAccount(s_organizationB, s_zaloOfB, ChannelKind.ZaloPersonal, ChannelAccountState.Active);

        void SeedAccount(OrganizationId organization, Guid id, ChannelKind kind, ChannelAccountState state)
            => _store.SeedAccount(new ChannelAccountRecord
            {
                OrganizationId = organization,
                Id = id,
                Kind = kind,
                DisplayName = "Shop",
                State = state,
                CreatedByMemberId = organization == s_organizationA ? s_agent : s_outsider,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            });
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private sealed class ThrowingStore : IChannelFriendRequestStore
    {
        public ThrowingStore()
        {
        }

        public ThrowingStore(bool undoOnly) => _undoOnly = undoOnly;

        private readonly bool _undoOnly;

        public Task<ChannelFriendReservation> TryReserveAsync(ChannelFriendRequestRecord row, AuditLogEntry audit, int dailyCap, DateTimeOffset nowUtc, System.Threading.CancellationToken ct = default)
            => throw new InvalidOperationException("store down");

        public Task<ChannelFriendReservation> TryReserveUndoAsync(ChannelFriendRequestRecord undoRow, AuditLogEntry audit, DateTimeOffset nowUtc, System.Threading.CancellationToken ct = default)
            => throw new InvalidOperationException("store down");

        public Task<bool> CompleteUndoAsync(OrganizationId organizationId, Guid undoRequestId, DateTimeOffset nowUtc, System.Threading.CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<ChannelFriendRequestRecord?> GetAsync(OrganizationId organizationId, Guid id, System.Threading.CancellationToken ct = default)
            => Task.FromResult<ChannelFriendRequestRecord?>(_undoOnly ? new ChannelFriendRequestRecord
            {
                OrganizationId = organizationId,
                Id = id,
                ChannelAccountId = s_zalo,
                Kind = ChannelFriendRequestKind.Send,
                Status = ChannelFriendRequestStatus.Sent,
                ProviderUserId = "uid-x",
                RequestedByMemberId = s_agent,
                CreatedAt = DateTimeOffset.UnixEpoch,
                UpdatedAt = DateTimeOffset.UnixEpoch,
            } : null);

        public Task<ChannelFriendBlockStreak> GetBlockStreakAsync(OrganizationId organizationId, Guid channelAccountId, DateTimeOffset sinceUtc, System.Threading.CancellationToken ct = default)
            => Task.FromResult(new ChannelFriendBlockStreak(0, null));

        public Task<int> ExpireStaleAsync(OrganizationId organizationId, Guid? channelAccountId, DateTimeOffset nowUtc, TimeSpan commandLifetime, TimeSpan grace, System.Threading.CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<bool> SetOutcomeAsync(OrganizationId organizationId, Guid id, ChannelFriendRequestStatus status, string? providerUserId, string? errorCode, DateTimeOffset nowUtc, System.Threading.CancellationToken ct = default)
            => Task.FromResult(false);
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
            _messages.Add(formatter(state, exception));
        }
    }
}
