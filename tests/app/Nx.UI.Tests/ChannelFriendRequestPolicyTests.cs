// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Xunit;

namespace Nx.UI.Tests;

public sealed class ChannelFriendRequestPolicyTests
{
    private static readonly string[] s_outcomeKeys =
    [
        "FriendRequestForbidden", "FriendRequestUnavailable", "FriendRequestUnsupported", "FriendRequestAccountInactive",
        "FriendRequestAccountPaused", "FriendRequestDailyCap", "FriendRequestCooldown", "FriendRequestLookupExpired",
        "FriendRequestInvalidPhone", "FriendRequestInvalidGreeting", "FriendRequestUndoTargetMissing", "FriendRequestTooFast",
        "FriendRequestNotFound", "FriendRequestBlocked", "FriendRequestExpired", "FriendRequestAlreadyFriends",
        "FriendRequestAlreadyRequested", "FriendRequestRejected", "FriendRequestFailedGeneric",
        "FriendRequestEntryLabel", "FriendRequestModalTitle", "FriendRequestPhoneLabel", "FriendRequestPhoneWatermark",
        "FriendRequestFindButton", "FriendRequestSearching", "FriendRequestFoundPrompt", "FriendRequestGreetingLabel",
        "FriendRequestGreetingWatermark", "FriendRequestSendButton", "FriendRequestSending", "FriendRequestSentNotice",
        "FriendRequestSentListTitle", "FriendRequestWithdrawButton", "FriendRequestWithdrawing", "FriendRequestWithdrawnNotice",
        "FriendRequestCloseButton",
    ];

    private static ConversationRoomItem Room(ChannelKind? kind, Guid account)
        => new()
        {
            RoomId = Guid.CreateVersion7(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = kind,
            ChannelAccountId = account,
            Title = "Khách",
        };

    [Fact]
    public void PermissionNode_IsTheServerLiteral()
        => Assert.Equal("omnichannel.friend_request.send", OmnichannelPermissions.FriendRequestSend);

    [Fact]
    public void WildcardsDoNotImplyTheNode()
    {
        OmnichannelPermissionSet wide = OmnichannelPermissionSet.Create(
            "*",
            "omnichannel.*",
            OmnichannelPermissions.Read,
            OmnichannelPermissions.Handle,
            OmnichannelPermissions.Assign,
            OmnichannelPermissions.QuickReplyManage);
        Assert.False(wide.CanSendFriendRequests);
        Assert.True(OmnichannelPermissionSet.Create(OmnichannelPermissions.FriendRequestSend).CanSendFriendRequests);
        Assert.True(OmnichannelPermissionSet.Create("OMNICHANNEL.FRIEND_REQUEST.SEND").CanSendFriendRequests);
        Assert.False(OmnichannelPermissionSet.Empty.CanSendFriendRequests);
    }

    [Fact]
    public void CanOffer_RequiresClientPermissionAccountAndCapability()
    {
        Guid account = Guid.CreateVersion7();
        OmnichannelPermissionSet allowed = OmnichannelPermissionSet.Create(OmnichannelPermissions.FriendRequestSend);
        ConversationRoomItem zalo = Room(ChannelKind.ZaloPersonal, account);

        Assert.True(FriendRequestAvailability.CanOffer(zalo, allowed, hasClient: true));
        Assert.False(FriendRequestAvailability.CanOffer(zalo, allowed, hasClient: false));
        Assert.False(FriendRequestAvailability.CanOffer(zalo, OmnichannelPermissionSet.Empty, hasClient: true));
        Assert.False(FriendRequestAvailability.CanOffer(null, allowed, hasClient: true));
        Assert.False(FriendRequestAvailability.CanOffer(Room(ChannelKind.ZaloPersonal, Guid.Empty), allowed, hasClient: true));
        Assert.False(FriendRequestAvailability.CanOffer(Room(null, account), allowed, hasClient: true));
        Assert.False(FriendRequestAvailability.CanOffer(Room(ChannelKind.FacebookPage, account), allowed, hasClient: true));
    }

    [Theory]
    [InlineData(OpStatus.Ok, ChannelFriendRequestRefusal.None, "")]
    [InlineData(OpStatus.Forbidden, ChannelFriendRequestRefusal.None, "FriendRequestForbidden")]
    [InlineData(OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff, "FriendRequestUnavailable")]
    [InlineData(OpStatus.Unavailable, ChannelFriendRequestRefusal.None, "FriendRequestUnavailable")]
    [InlineData(OpStatus.Invalid, ChannelFriendRequestRefusal.CapabilityUnsupported, "FriendRequestUnsupported")]
    [InlineData(OpStatus.Conflict, ChannelFriendRequestRefusal.AccountNotActive, "FriendRequestAccountInactive")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AccountPaused, "FriendRequestAccountPaused")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached, "FriendRequestDailyCap")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.CooldownActive, "FriendRequestCooldown")]
    [InlineData(OpStatus.NotFound, ChannelFriendRequestRefusal.LookupMissing, "FriendRequestLookupExpired")]
    [InlineData(OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidPhone, "FriendRequestInvalidPhone")]
    [InlineData(OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidGreeting, "FriendRequestInvalidGreeting")]
    [InlineData(OpStatus.NotFound, ChannelFriendRequestRefusal.UndoTargetMissing, "FriendRequestUndoTargetMissing")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.None, "FriendRequestTooFast")]
    [InlineData(OpStatus.Fault, ChannelFriendRequestRefusal.None, "FriendRequestFailedGeneric")]
    [InlineData(OpStatus.NotFound, ChannelFriendRequestRefusal.None, "FriendRequestFailedGeneric")]
    public void KeyForStart_CoversEveryRefusal(OpStatus status, ChannelFriendRequestRefusal refusal, string key)
        => Assert.Equal(key, FriendRequestOutcomeText.KeyForStart(status, refusal));

    [Fact]
    public void KeyForStart_EveryRefusalValueMapsToAKnownKeyOrGeneric()
    {
        foreach (ChannelFriendRequestRefusal refusal in Enum.GetValues<ChannelFriendRequestRefusal>())
        {
            string key = FriendRequestOutcomeText.KeyForStart(OpStatus.Conflict, refusal);
            Assert.Contains(key, s_outcomeKeys);
        }
    }

    [Theory]
    [InlineData(ChannelFriendRequestStatus.NotFound, "", "FriendRequestNotFound")]
    [InlineData(ChannelFriendRequestStatus.Blocked, "", "FriendRequestBlocked")]
    [InlineData(ChannelFriendRequestStatus.Failed, "expired", "FriendRequestExpired")]
    [InlineData(ChannelFriendRequestStatus.Failed, "already_friends", "FriendRequestAlreadyFriends")]
    [InlineData(ChannelFriendRequestStatus.Failed, "already_requested", "FriendRequestAlreadyRequested")]
    [InlineData(ChannelFriendRequestStatus.Failed, "rejected", "FriendRequestRejected")]
    [InlineData(ChannelFriendRequestStatus.Failed, "not_found", "FriendRequestNotFound")]
    [InlineData(ChannelFriendRequestStatus.Failed, "account_paused", "FriendRequestAccountPaused")]
    [InlineData(ChannelFriendRequestStatus.Failed, "account_not_active", "FriendRequestAccountInactive")]
    [InlineData(ChannelFriendRequestStatus.Failed, "provider_error", "FriendRequestFailedGeneric")]
    [InlineData(ChannelFriendRequestStatus.Failed, "invalid_request", "FriendRequestFailedGeneric")]
    [InlineData(ChannelFriendRequestStatus.Failed, "", "FriendRequestFailedGeneric")]
    [InlineData(ChannelFriendRequestStatus.Failed, "some server text", "FriendRequestFailedGeneric")]
    [InlineData(ChannelFriendRequestStatus.Found, "", "")]
    [InlineData(ChannelFriendRequestStatus.Sent, "", "")]
    [InlineData(ChannelFriendRequestStatus.Withdrawn, "", "")]
    [InlineData(ChannelFriendRequestStatus.Pending, "", "")]
    public void KeyForPoll_CoversEveryStatusAndKnownErrorCode(ChannelFriendRequestStatus status, string code, string key)
        => Assert.Equal(key, FriendRequestOutcomeText.KeyForPoll(status, code));

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public void EveryOutcomeKey_ExistsInBothCultures(AppLocale locale)
    {
        LocalizationService loc = new() { Locale = locale };
        foreach (string key in s_outcomeKeys)
        {
            string text = loc.Get(key);
            Assert.False(string.IsNullOrWhiteSpace(text), key);
            Assert.NotEqual(key, text);
        }
    }
}
