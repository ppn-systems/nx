// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Rooms;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and the fake clock hold no unmanaged resources.")]
public sealed class ChannelFriendRequestModalViewModelTests
{
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f401");
    private static readonly Guid s_lookup = Guid.Parse("01930000-0000-7000-8000-00000000f402");
    private static readonly Guid s_send = Guid.Parse("01930000-0000-7000-8000-00000000f403");
    private static readonly Guid s_undo = Guid.Parse("01930000-0000-7000-8000-00000000f404");

    private static ChannelFriendRequestStart Ok(Guid id) => new(OpStatus.Ok, ChannelFriendRequestRefusal.None, id);

    private static ChannelFriendRequestStart Refused(OpStatus status, ChannelFriendRequestRefusal refusal) => new(status, refusal, Guid.Empty);

    private static ChannelFriendRequestPoll Poll(ChannelFriendRequestStatus status, string name = "", string code = "") => new(OpStatus.Ok, status, name, code);

    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000f405");

    [Fact]
    public async Task FromList_TwoAccounts_NothingIsGuessedAndTheRequestGoesFromThePickedOne()
    {
        using Fixture f = new();
        f.Room.ActiveRoom = f.Room.ActiveRoom! with { ChannelAccountId = Guid.Empty };
        _ = f.Hold(s_account);
        ConversationRoomItem second = f.Held[0] with { RoomId = Guid.CreateVersion7(), ChannelAccountId = s_second };
        f.Held.Add(second);
        _ = f.Client.FindByPhoneAsync(s_second, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_lookup));
        _ = f.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Found, "Nguyễn An"));
        _ = f.Client.SendAsync(s_second, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
        _ = f.Client.GetAsync(s_send, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Sent));

        f.OpenFromList();
        f.Vm.PhoneInput = "0901234567";
        Assert.Null(f.Vm.SelectedAccount);
        Assert.True(f.Vm.IsAccountChoiceVisible);
        Assert.False(f.Vm.FindCommand.CanExecute(null));

        f.Vm.SelectedAccount = f.Vm.Accounts.Single(option => option.AccountId == s_second);
        Assert.True(f.Vm.FindCommand.CanExecute(null));
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Client.Received(1).SendAsync(s_second, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Client.DidNotReceive().FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(s_second, Assert.Single(f.Vm.SentRequests).ChannelAccountId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FromList_OnlyTheConversationOnScreenPreselectsItsAccount(bool shown)
    {
        using Fixture f = new() { ConversationShown = shown };
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.Room.ActiveRoom = f.Held[1];

        f.OpenFromList();

        Assert.Equal(shown ? s_second : null, f.Vm.SelectedAccount?.AccountId);
    }

    [Theory]
    [InlineData(null, "Tài khoản 1")]
    [InlineData("", "Tài khoản 1")]
    [InlineData("Lớp học Zalo", "Lớp học Zalo")]
    public void FromList_OneAccount_IsUsedAndNamed_NeverByItsId(string? known, string expected)
    {
        using Fixture f = new() { ConversationShown = false };
        _ = f.Session.FindChannelAccountName(s_account).Returns(known);
        _ = f.Hold(s_account);
        _ = f.Hold(s_account);

        f.OpenFromList();

        Assert.Equal(new FriendRequestAccountOption(s_account, expected), f.Vm.SelectedAccount);
        Assert.True(f.Vm.IsAccountNameVisible);
        Assert.False(f.Vm.IsAccountChoiceVisible);
    }

    [Fact]
    public void FromList_OnlyCustomerConversationsThatOfferRequestsCount()
    {
        using Fixture f = new();
        ConversationRoomItem customer = f.Hold(s_account);
        f.Held.Clear();
        f.Held.Add(customer with { Section = WorkspaceSection.InternalChat });
        f.Held.Add(customer with { ExternalChannel = ChannelKind.FacebookPage });
        f.Held.Add(customer with { ChannelAccountId = Guid.Empty });
        Assert.False(f.Vm.CanOpenFromList);

        f.Held.Add(customer);
        Assert.True(f.Vm.CanOpenFromList);

        f.Permissions = OmnichannelPermissionSet.Empty;
        Assert.False(f.Vm.CanOpenFromList);
        f.Vm.OpenFromListCommand.Execute(null);
        Assert.False(f.Vm.IsOpen);
    }

    [Fact]
    public async Task FromList_AnotherAccountAfterALookup_NeedsANewLookup()
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList(s_account);
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        f.Vm.GreetingInput = "Chào An";
        Assert.True(f.Vm.SendCommand.CanExecute(null));

        f.Vm.SelectedAccount = f.Vm.Accounts.Single(option => option.AccountId == s_second);

        Assert.Equal(FriendRequestPhase.Input, f.Vm.Phase);
        Assert.Equal(string.Empty, f.Vm.FoundName);
        Assert.Equal(string.Empty, f.Vm.GreetingInput);
        Assert.False(f.Vm.SendCommand.CanExecute(null));
        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = await f.Client.DidNotReceiveWithAnyArgs().SendAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FromList_Closes_WhenTheRightGoesOrTheAccountCannotBeReached(bool rightLost)
    {
        using Fixture f = new();
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList(s_account);
        f.Vm.PhoneInput = "0901234567";

        if (rightLost)
        {
            f.Permissions = OmnichannelPermissionSet.Empty;
        }
        else
        {
            _ = f.Held.RemoveAll(room => room.ChannelAccountId == s_account);
        }

        f.Vm.NotifyAvailabilityChanged();

        Assert.False(f.Vm.IsOpen);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
    }

    [Fact]
    public void FromList_AnotherConversationOrAnotherAccountGone_KeepsItOpenWithThePick()
    {
        using Fixture f = new();
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList(s_account);
        f.Vm.PhoneInput = "0901234567";

        f.Room.ActiveRoom = f.Held[1];
        f.Room.ActiveRoomId = f.Held[1].RoomId;
        _ = f.Held.RemoveAll(room => room.ChannelAccountId == s_second);
        f.Vm.NotifyAvailabilityChanged();

        Assert.True(f.Vm.IsOpen);
        Assert.Equal(s_account, f.Vm.SelectedAccount?.AccountId);
        Assert.Equal("0901234567", f.Vm.PhoneInput);
        Assert.True(f.Vm.IsAccountNameVisible);
    }

    [Fact]
    public async Task FromList_NonePickedAndAllButOneGone_UsesAndNamesTheOneLeft()
    {
        using Fixture f = new() { ConversationShown = false };
        f.ScriptFound();
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList();
        f.Vm.PhoneInput = "0901234567";
        Assert.Null(f.Vm.SelectedAccount);

        _ = f.Held.RemoveAll(room => room.ChannelAccountId == s_second);
        f.Vm.NotifyAvailabilityChanged();

        Assert.Equal(s_account, f.Vm.SelectedAccount?.AccountId);
        Assert.NotEqual(string.Empty, f.Vm.AccountName);
        Assert.Equal("0901234567", f.Vm.PhoneInput);
        Assert.True(f.Vm.FindCommand.CanExecute(null));
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = await f.Client.Received(1).FindByPhoneAsync(s_account, "0901234567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task FromList_SwitchedOffThenAnotherAccount_KeepsSayingSo()
    {
        using Fixture f = new();
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Refused(OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff));
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList(s_account);
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        string said = f.Vm.StatusText;
        Assert.NotEqual(string.Empty, said);

        f.Vm.SelectedAccount = f.Vm.Accounts.Single(option => option.AccountId == s_second);

        Assert.True(f.Vm.IsUnavailable);
        Assert.Equal(said, f.Vm.StatusText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FromList_AccountGoneBeforeTheListSaidSo_SendsNothing(bool beforeSend)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Hold(s_account);
        f.OpenFromList();
        f.Vm.PhoneInput = "0901234567";
        if (beforeSend)
        {
            await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        f.Held.Clear();
        await (beforeSend ? f.Vm.SendCommand : f.Vm.FindCommand).ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Client.DidNotReceiveWithAnyArgs().SendAsync(default, default, default!, default).ConfigureAwait(true);
        _ = await f.Client.Received(beforeSend ? 1 : 0).FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
    }

    [Fact]
    public void FromAConversation_AfterTheListDialog_HasNoChoiceAndStaysWhenTheListChanges()
    {
        using Fixture f = new();
        _ = f.Hold(s_account);
        _ = f.Hold(s_second);
        f.OpenFromList(s_second);
        f.Vm.CloseCommand.Execute(null);

        f.Open();
        f.Held.Clear();
        f.Vm.NotifyAvailabilityChanged();

        Assert.True(f.Vm.IsOpen);
        Assert.False(f.Vm.IsFromList);
        Assert.False(f.Vm.IsAccountChoiceVisible);
        Assert.False(f.Vm.IsAccountNameVisible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Find_ConversationGoneOrRightLostSinceOpening_SendsNothing(bool conversationGone)
    {
        using Fixture f = new();
        f.ScriptFound();
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        if (conversationGone)
        {
            f.OpenedLeftTheList = true;
        }
        else
        {
            f.Permissions = OmnichannelPermissionSet.Empty;
        }

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Client.DidNotReceiveWithAnyArgs().FindByPhoneAsync(default, default!, default).ConfigureAwait(true);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
        Assert.True(f.Vm.HasStatusText);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Find_AnotherConversationShown_GoesByTheOneTheDialogWasOpenedFor(bool openedLeftTheList)
    {
        using Fixture f = new();
        f.ScriptFound();
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        // The one on screen now may send requests too, from another account.
        ConversationRoomItem other = f.Opened with { RoomId = Guid.CreateVersion7(), ChannelAccountId = Guid.CreateVersion7() };
        f.Room.ActiveRoom = other;
        f.Room.ActiveRoomId = other.RoomId;
        f.OpenedLeftTheList = openedLeftTheList;

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Client.Received(openedLeftTheList ? 0 : 1).FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Client.DidNotReceive().FindByPhoneAsync(other.ChannelAccountId, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_RightLostAfterTheLookup_SendsNothing()
    {
        using Fixture f = new();
        f.ScriptFound();
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        f.Permissions = OmnichannelPermissionSet.Empty;

        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await f.Client.DidNotReceiveWithAnyArgs().SendAsync(default, default, default!, default).ConfigureAwait(true);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
    }

    [Fact]
    public async Task Find_Found_ShowsNameAndInitials_ThenSend_Sent_AddsSentRequest()
    {
        using Fixture f = new();
        f.ScriptFound();
        f.ScriptSent();
        f.Open();
        f.Vm.PhoneInput = "0901 234 567";

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(FriendRequestPhase.Found, f.Vm.Phase);
        Assert.Equal("Nguyễn An", f.Vm.FoundName);
        Assert.Equal("NA", f.Vm.FoundInitials);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);

        f.Vm.GreetingInput = "  Chào bạn  ";
        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(FriendRequestPhase.Sent, f.Vm.Phase);
        Assert.Equal(f.Loc.FriendRequestSentNotice, f.Vm.StatusText);
        SentFriendRequest sent = Assert.Single(f.Vm.SentRequests);
        Assert.Equal(new SentFriendRequest(s_send, s_account, "Nguyễn An"), sent);
        _ = await f.Client.Received(1).SendAsync(s_account, s_lookup, "Chào bạn", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Send_ClearsPhoneBeforeTheSendCall()
    {
        using Fixture f = new();
        f.ScriptFound();
        string? seen = null;
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            seen = f.Vm.PhoneInput;
            return Task.FromResult(Refused(OpStatus.RateLimited, ChannelFriendRequestRefusal.CooldownActive));
        });
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        f.Vm.PhoneInput = "0901234567";

        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(string.Empty, seen);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
    }

    [Fact]
    public async Task Close_ClearsPhoneLookupGreetingAndCancelsPoll()
    {
        using Fixture f = new();
        f.ScriptPending();
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        f.Vm.GreetingInput = "Chào";

        Task running = f.Vm.FindCommand.ExecuteAsync(null);
        Assert.False(running.IsCompleted);
        f.Vm.CloseCommand.Execute(null);
        int callsAtClose = f.Client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelFriendRequestClient.GetAsync));
        f.Time.Advance(ChannelFriendRequestPoller.Window);
        await running.ConfigureAwait(true);

        Assert.Equal(callsAtClose, f.Client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelFriendRequestClient.GetAsync)));
        Assert.False(f.Vm.IsOpen);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
        Assert.Equal(string.Empty, f.Vm.GreetingInput);
        Assert.Equal(string.Empty, f.Vm.FoundName);
        Assert.Equal(string.Empty, f.Vm.StatusText);
        Assert.False(f.Vm.IsBusy);
        Assert.Equal(FriendRequestPhase.Input, f.Vm.Phase);
    }

    [Fact]
    public async Task Dispose_ClearsPhoneAndCancelsPoll()
    {
        using Fixture f = new();
        f.ScriptPending();
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        Task running = f.Vm.FindCommand.ExecuteAsync(null);
        f.Vm.Dispose();
        f.Vm.Dispose();
        f.Time.Advance(ChannelFriendRequestPoller.Window);
        await running.ConfigureAwait(true);

        Assert.Equal(string.Empty, f.Vm.PhoneInput);
        Assert.Equal(FriendRequestPhase.Input, f.Vm.Phase);
        Assert.Equal(string.Empty, f.Vm.StatusText);
    }

    [Fact]
    public async Task Find_InvalidPhone_KeepsPhoneAndShowsInvalidPhoneText()
    {
        using Fixture f = new();
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Refused(OpStatus.Invalid, ChannelFriendRequestRefusal.InvalidPhone));
        f.Open();
        f.Vm.PhoneInput = "12";

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("12", f.Vm.PhoneInput);
        Assert.Equal(FriendRequestPhase.Input, f.Vm.Phase);
        Assert.Equal(f.Loc.FriendRequestInvalidPhone, f.Vm.StatusText);
    }

    [Fact]
    public async Task Find_NotFound_KeepsPhone_OtherTerminalClearsIt()
    {
        using Fixture f = new();
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_lookup));
        _ = f.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.NotFound));
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal("0901234567", f.Vm.PhoneInput);
        Assert.Equal(FriendRequestPhase.NotFound, f.Vm.Phase);
        Assert.Equal(f.Loc.FriendRequestNotFound, f.Vm.StatusText);

        _ = f.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Failed, code: "provider_error"));
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
        Assert.Equal(f.Loc.FriendRequestFailedGeneric, f.Vm.StatusText);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task KillSwitch_Unavailable_DisablesFindAndSendAndShowsUnavailableText(AppLocale locale)
    {
        using Fixture f = new();
        f.Loc.Locale = locale;
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Refused(OpStatus.Unavailable, ChannelFriendRequestRefusal.KillSwitchOff));
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(f.Vm.IsUnavailable);
        Assert.False(f.Vm.FindCommand.CanExecute(null));
        Assert.False(f.Vm.SendCommand.CanExecute(null));
        Assert.Equal(f.Loc.Get("FriendRequestUnavailable"), f.Vm.StatusText);

        f.Vm.CloseCommand.Execute(null);
        Assert.False(f.Vm.IsUnavailable);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.CooldownActive, "FriendRequestCooldown", FriendRequestPhase.Found)]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached, "FriendRequestDailyCap", FriendRequestPhase.Found)]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AccountPaused, "FriendRequestAccountPaused", FriendRequestPhase.Found)]
    [InlineData(OpStatus.NotFound, ChannelFriendRequestRefusal.LookupMissing, "FriendRequestLookupExpired", FriendRequestPhase.Input)]
    public async Task Send_Refusal_ShowsTextAndKeepsOrResetsPhase(OpStatus status, ChannelFriendRequestRefusal refusal, string key, FriendRequestPhase phase)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Refused(status, refusal));
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(phase, f.Vm.Phase);
        Assert.Equal(f.Loc.Get(key), f.Vm.StatusText);
        Assert.Empty(f.Vm.SentRequests);
    }

    [Theory]
    [InlineData(ChannelFriendRequestStatus.Blocked, "", "FriendRequestBlocked")]
    [InlineData(ChannelFriendRequestStatus.Failed, "expired", "FriendRequestSendUnknown")]
    [InlineData(ChannelFriendRequestStatus.Failed, "provider_error", "FriendRequestSendUnknown")]
    [InlineData(ChannelFriendRequestStatus.Failed, "already_friends", "FriendRequestAlreadyFriends")]
    public async Task Send_PollTerminal_ShowsText(ChannelFriendRequestStatus status, string code, string key)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
        _ = f.Client.GetAsync(s_send, Arg.Any<CancellationToken>()).Returns(Poll(status, code: code));
        f.Open();
        f.Vm.PhoneInput = "0901234567";
        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(f.Loc.Get(key), f.Vm.StatusText);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
        Assert.Empty(f.Vm.SentRequests);
    }

    [Fact]
    public async Task Poll_WindowElapsed_ShowsExpiredText()
    {
        using Fixture f = new();
        f.ScriptPending();
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        Task running = f.Vm.FindCommand.ExecuteAsync(null);
        await f.AdvancePollTimersAsync((int)(ChannelFriendRequestPoller.Window / ChannelFriendRequestPoller.Interval)).ConfigureAwait(true);

        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        int calls = f.Client.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelFriendRequestClient.GetAsync));
        Assert.True(calls <= (ChannelFriendRequestPoller.Window / ChannelFriendRequestPoller.Interval) + 2, "calls: " + calls);
        Assert.Equal(f.Loc.FriendRequestExpired, f.Vm.StatusText);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
    }

    [Fact]
    public async Task Poll_StopsOnTerminalStatus_NoFurtherCalls()
    {
        using Fixture f = new();
        int polls = 0;
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_lookup));
        _ = f.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(++polls < 3
            ? Poll(ChannelFriendRequestStatus.Pending)
            : Poll(ChannelFriendRequestStatus.Found, "Lê Bình")));
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        Task running = f.Vm.FindCommand.ExecuteAsync(null);
        await f.AdvancePollTimersAsync(2).ConfigureAwait(true);

        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        f.Time.Advance(ChannelFriendRequestPoller.Window);
        Assert.Equal(3, polls);
        Assert.Equal(FriendRequestPhase.Found, f.Vm.Phase);
    }

    [Fact]
    public async Task Withdraw_PollsTheNewUndoRequestId_AndRemovesTheRow()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(Ok(s_undo));
        _ = f.Client.GetAsync(s_undo, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Withdrawn));
        SentFriendRequest row = Assert.Single(f.Vm.SentRequests);

        await f.Vm.WithdrawCommand.ExecuteAsync(row).ConfigureAwait(true);

        Assert.Empty(f.Vm.SentRequests);
        Assert.Equal(f.Loc.FriendRequestWithdrawnNotice, f.Vm.StatusText);
        _ = await f.Client.Received(1).UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Client.Received().GetAsync(s_undo, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(string.Empty, f.Vm.PhoneInput);
    }

    [Fact]
    public async Task Withdraw_Cancelled_DoesNotClearPhoneTypedAfterwards()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        TaskCompletionSource<ChannelFriendRequestStart> undo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(undo.Task);
        SentFriendRequest row = Assert.Single(f.Vm.SentRequests);

        Task running = f.Vm.WithdrawCommand.ExecuteAsync(row);
        Assert.False(running.IsCompleted);
        f.Vm.CloseCommand.Execute(null);
        f.Open();
        f.Vm.PhoneInput = "0912345678";
        undo.SetResult(Ok(s_undo));
        await running.ConfigureAwait(true);

        Assert.Equal("0912345678", f.Vm.PhoneInput);
    }

    [Fact]
    public async Task Withdraw_UndoTargetMissing_RemovesRowAndShowsText()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>())
            .Returns(Refused(OpStatus.NotFound, ChannelFriendRequestRefusal.UndoTargetMissing));

        await f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]).ConfigureAwait(true);

        Assert.Empty(f.Vm.SentRequests);
        Assert.Equal(f.Loc.FriendRequestUndoTargetMissing, f.Vm.StatusText);
    }

    [Fact]
    public async Task Withdraw_Blocked_KeepsRow()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(Ok(s_undo));
        _ = f.Client.GetAsync(s_undo, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Blocked));

        await f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]).ConfigureAwait(true);

        _ = Assert.Single(f.Vm.SentRequests);
        Assert.Equal(f.Loc.FriendRequestBlocked, f.Vm.StatusText);
    }

    [Fact]
    public async Task SentRequests_SurviveCloseAndReopen_AndAreCappedAtTwenty()
    {
        using Fixture f = new();
        Dictionary<Guid, ChannelFriendRequestPoll> polls = [];
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Guid id = Guid.CreateVersion7();
            polls[id] = Poll(ChannelFriendRequestStatus.Found, "Người " + polls.Count);
            return Task.FromResult(Ok(id));
        });
        _ = f.Client.SendAsync(s_account, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Guid id = Guid.CreateVersion7();
            polls[id] = Poll(ChannelFriendRequestStatus.Sent);
            return Task.FromResult(Ok(id));
        });
        _ = f.Client.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ci => Task.FromResult(polls[ci.Arg<Guid>()]));
        f.Open();
        for (int i = 0; i < 22; i++)
        {
            f.Vm.PhoneInput = "0901234567";
            await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
            await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        Assert.Equal(20, f.Vm.SentRequests.Count);
        Assert.Equal("Người 42", f.Vm.SentRequests[0].DisplayName);

        f.Vm.CloseCommand.Execute(null);
        f.Open();
        Assert.Equal(20, f.Vm.SentRequests.Count);
    }

    [Fact]
    public async Task DoubleFindClick_SendsOnePacket()
    {
        using Fixture f = new();
        f.ScriptPending();
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        Task first = f.Vm.FindCommand.ExecuteAsync(null);
        Task second = f.Vm.FindCommand.ExecuteAsync(null);
        f.Vm.CloseCommand.Execute(null);
        await Task.WhenAll(first, second).ConfigureAwait(true);

        _ = await f.Client.Received(1).FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void CanOpen_FollowsPermissionCapabilityAndClient()
    {
        using Fixture f = new();
        Assert.True(f.Vm.CanOpen);

        f.Permissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle);
        Assert.False(f.Vm.CanOpen);
        f.Permissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.FriendRequestSend);
        Assert.True(f.Vm.CanOpen);

        f.Room.ActiveRoom = f.Room.ActiveRoom! with { ExternalChannel = ChannelKind.FacebookPage };
        Assert.False(f.Vm.CanOpen);
        f.Room.ActiveRoom = f.Room.ActiveRoom with { ExternalChannel = ChannelKind.ZaloPersonal };
        Assert.True(f.Vm.CanOpen);

        _ = f.Session.FriendRequestClient.Returns((IChannelFriendRequestClient?)null);
        Assert.False(f.Vm.CanOpen);
        f.Vm.OpenCommand.Execute(null);
        Assert.False(f.Vm.IsOpen);
    }

    [Fact]
    public void CanOpen_WildcardNodes_IsFalse()
    {
        using Fixture f = new();

        f.Permissions = OmnichannelPermissionSet.Create("*", "omnichannel.*", "omnichannel.friend_request.*");

        Assert.False(f.Vm.CanOpen);
    }

    [Fact]
    public async Task Workspace_WithShowcaseSession_HidesTheEntry()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                await ws.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await ws.SelectRoomAsync(ws.ConversationList.Conversations.First().RoomId).ConfigureAwait(true);

                Assert.True(ws.Room.IsOmnichannelRoom);
                Assert.Null(session.FriendRequestClient);
                Assert.False(ws.CustomerInfo.ChannelFriendRequestModal.CanOpen);
            }
        }
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task Send_And_Withdraw_WithAnUnknownOutcome_SaySoInBothLanguages(AppLocale locale)
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        f.Loc.Locale = locale;
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(Ok(s_undo));
        _ = f.Client.GetAsync(s_undo, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Failed, code: "provider_error"));

        await f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestWithdrawUnknown, f.Vm.StatusText);
        Assert.NotEqual("FriendRequestWithdrawUnknown", f.Loc.FriendRequestWithdrawUnknown);
        Assert.NotEqual("FriendRequestSendUnknown", f.Loc.FriendRequestSendUnknown);
        Assert.NotEqual(f.Loc.FriendRequestSendUnknown, f.Loc.FriendRequestWithdrawUnknown);
        _ = Assert.Single(f.Vm.SentRequests);
    }

    [Fact]
    public async Task Withdraw_Expired_SaysTheOutcomeIsUnknown()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(Ok(s_undo));
        _ = f.Client.GetAsync(s_undo, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Failed, code: "expired"));

        await f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestWithdrawUnknown, f.Vm.StatusText);
    }

    [Theory]
    [InlineData(OpStatus.Ok)]
    [InlineData(OpStatus.Fault)]
    public async Task Send_WindowOverWithoutAnOutcome_SaysItIsUnknown(OpStatus everyPoll)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
        _ = f.Client.GetAsync(s_send, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestPoll(everyPoll, ChannelFriendRequestStatus.Pending, string.Empty, string.Empty));
        await f.FindAsync().ConfigureAwait(true);

        Task running = f.Vm.SendCommand.ExecuteAsync(null);
        await f.AdvancePollTimersAsync((int)(ChannelFriendRequestPoller.Window / ChannelFriendRequestPoller.Interval)).ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestSendUnknown, f.Vm.StatusText);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
    }

    [Fact]
    public async Task Withdraw_WindowOver_SaysItIsUnknown_AndKeepsTheRow()
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(Ok(s_undo));
        _ = f.Client.GetAsync(s_undo, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Pending));

        Task running = f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]);
        await f.AdvancePollTimersAsync((int)(ChannelFriendRequestPoller.Window / ChannelFriendRequestPoller.Interval)).ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestWithdrawUnknown, f.Vm.StatusText);
        _ = Assert.Single(f.Vm.SentRequests);
    }

    [Theory]
    [InlineData("fault")]
    [InlineData("rate limit")]
    [InlineData("timeout")]
    [InlineData("cancelled by the connection")]
    public async Task Send_OnePollThatFails_DoesNotEndTheWait(string failure)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
        int polls = 0;
        _ = f.Client.GetAsync(s_send, Arg.Any<CancellationToken>()).Returns(_ => ++polls > 1
            ? Task.FromResult(Poll(ChannelFriendRequestStatus.Sent))
            : failure switch
            {
                "fault" => Task.FromResult(new ChannelFriendRequestPoll(OpStatus.Fault, default, string.Empty, string.Empty)),
                "rate limit" => Task.FromResult(new ChannelFriendRequestPoll(OpStatus.RateLimited, default, string.Empty, string.Empty)),
                "timeout" => Task.FromException<ChannelFriendRequestPoll>(new TimeoutException()),
                _ => Task.FromException<ChannelFriendRequestPoll>(new OperationCanceledException()),
            });
        await f.FindAsync().ConfigureAwait(true);

        Task running = f.Vm.SendCommand.ExecuteAsync(null);
        await f.AdvancePollTimersAsync(1).ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        SentFriendRequest sent = Assert.Single(f.Vm.SentRequests);
        Assert.True(f.Vm.WithdrawCommand.CanExecute(sent));
        Assert.Equal(FriendRequestPhase.Sent, f.Vm.Phase);
    }

    [Fact]
    public async Task Send_ThroughTheShellAdapter_ALostConnectionDuringTheWait_StillEndsInSent()
    {
        using Fixture f = new();
        IChannelFriendSocketClient socket = Substitute.For<IChannelFriendSocketClient>();
        _ = socket.FindChannelFriendByPhoneAsync(default, default!, default)
            .ReturnsForAnyArgs(new ChannelFriendRequestStartOutcome(OpStatus.Ok, ChannelFriendRequestRefusal.None, s_lookup));
        _ = socket.SendChannelFriendRequestAsync(default, default, default!, default)
            .ReturnsForAnyArgs(new ChannelFriendRequestStartOutcome(OpStatus.Ok, ChannelFriendRequestRefusal.None, s_send));
        _ = socket.GetChannelFriendRequestAsync(s_lookup, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestPollOutcome(OpStatus.Ok, ChannelFriendRequestStatus.Found, "An", string.Empty));
        int polls = 0;
        _ = socket.GetChannelFriendRequestAsync(s_send, Arg.Any<CancellationToken>()).Returns(_ => ++polls > 1
            ? Task.FromResult(new ChannelFriendRequestPollOutcome(OpStatus.Ok, ChannelFriendRequestStatus.Sent, string.Empty, string.Empty))
            : Task.FromException<ChannelFriendRequestPollOutcome>(new InvalidOperationException("not connected")));
        _ = f.Session.FriendRequestClient.Returns(new ChannelFriendRequestSessionService(socket));
        await f.FindAsync().ConfigureAwait(true);

        Task running = f.Vm.SendCommand.ExecuteAsync(null);
        await f.AdvancePollTimersAsync(1).ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        _ = Assert.Single(f.Vm.SentRequests);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "FriendRequestForbidden")]
    [InlineData(OpStatus.Unavailable, "FriendRequestUnavailable")]
    [InlineData(OpStatus.Unauthorized, "FriendRequestSendUnknown")]
    [InlineData(OpStatus.NotFound, "FriendRequestSendUnknown")]
    public async Task Send_PollRefused_EndsAtOnce(OpStatus status, string key)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
        _ = f.Client.GetAsync(s_send, Arg.Any<CancellationToken>())
            .Returns(new ChannelFriendRequestPoll(status, default, string.Empty, string.Empty));
        await f.FindAsync().ConfigureAwait(true);

        await f.Vm.SendCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        _ = await f.Client.Received(1).GetAsync(s_send, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(f.Loc.Get(key), f.Vm.StatusText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_StartWithoutAnAnswer_SaysItIsUnknown_AndOffersNoSecondSend(bool throws)
    {
        using Fixture f = new();
        f.ScriptFound();
        _ = f.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => throws
            ? Task.FromException<ChannelFriendRequestStart>(new TimeoutException())
            : Task.FromResult(Refused(OpStatus.Fault, ChannelFriendRequestRefusal.None)));
        await f.FindAsync().ConfigureAwait(true);

        await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestSendUnknown, f.Vm.StatusText);
        Assert.Equal(FriendRequestPhase.Failed, f.Vm.Phase);
        Assert.False(f.Vm.SendCommand.CanExecute(null));
        _ = await f.Client.Received(1).SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Withdraw_StartWithoutAnAnswer_SaysItIsUnknown(bool throws)
    {
        using Fixture f = await Fixture.WithSentAsync().ConfigureAwait(true);
        _ = f.Client.UndoAsync(s_account, s_send, Arg.Any<CancellationToken>()).Returns(_ => throws
            ? Task.FromException<ChannelFriendRequestStart>(new OperationCanceledException())
            : Task.FromResult(Refused(OpStatus.Fault, ChannelFriendRequestRefusal.None)));

        await f.Vm.WithdrawCommand.ExecuteAsync(f.Vm.SentRequests[0]).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestWithdrawUnknown, f.Vm.StatusText);
        Assert.False(f.Vm.IsBusy);
        _ = Assert.Single(f.Vm.SentRequests);
    }

    [Fact]
    public async Task Find_StartThatFaults_KeepsTheLookupText()
    {
        using Fixture f = new();
        _ = f.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Refused(OpStatus.Fault, ChannelFriendRequestRefusal.None));
        f.Open();
        f.Vm.PhoneInput = "0901234567";

        await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(f.Loc.FriendRequestFailedGeneric, f.Vm.StatusText);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            this.Client = Substitute.For<IChannelFriendRequestClient>();
            this.Session = Substitute.For<IOmnichannelWorkspaceSession>();
            _ = this.Session.FriendRequestClient.Returns(this.Client);
            this.Time = new SignalingTimeProvider(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
            this.Loc = new LocalizationService();
            this.Permissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.FriendRequestSend);
            this.Room = new FakeActiveRoomContext
            {
                ActiveRoom = new ConversationRoomItem
                {
                    RoomId = Guid.CreateVersion7(),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    ChannelAccountId = s_account,
                    Title = "Khách",
                },
            };
            this.Vm = new ChannelFriendRequestModalViewModel(this.Session, this.Loc, this.Time, this.Room, this.FindRoom, () => this.Permissions, () => this.Held, () => this.ConversationShown);
            this.Opened = this.Room.ActiveRoom;
        }

        public IChannelFriendRequestClient Client { get; }

        public IOmnichannelWorkspaceSession Session { get; }

        public SignalingTimeProvider Time { get; }

        public LocalizationService Loc { get; }

        public OmnichannelPermissionSet Permissions { get; set; }

        public FakeActiveRoomContext Room { get; }

        public ChannelFriendRequestModalViewModel Vm { get; }

        /// <summary>The conversation the dialog is opened for.</summary>
        public ConversationRoomItem Opened { get; }

        public bool OpenedLeftTheList { get; set; }

        /// <summary>The conversations the client holds.</summary>
        public List<ConversationRoomItem> Held { get; } = [];

        public bool ConversationShown { get; set; } = true;

        /// <summary>Holds a customer conversation of <paramref name="accountId"/>.</summary>
        public ConversationRoomItem Hold(Guid accountId)
        {
            ConversationRoomItem room = this.Room.ActiveRoom! with { RoomId = Guid.CreateVersion7(), ChannelAccountId = accountId };
            this.Held.Add(room);
            return room;
        }

        public void OpenFromList(Guid? pick = null)
        {
            this.Vm.OpenFromListCommand.Execute(null);
            Assert.True(this.Vm.IsOpen);
            if (pick is { } accountId)
            {
                this.Vm.SelectedAccount = this.Vm.Accounts.Single(option => option.AccountId == accountId);
            }
        }

        private ConversationRoomItem? FindRoom(Guid roomId)
            => roomId == this.Opened.RoomId
                ? (this.OpenedLeftTheList ? null : this.Opened)
                : (this.Room.ActiveRoom?.RoomId == roomId ? this.Room.ActiveRoom : null);

        public static async Task<Fixture> WithSentAsync()
        {
            Fixture f = new();
            f.ScriptFound();
            f.ScriptSent();
            f.Open();
            f.Vm.PhoneInput = "0901234567";
            await f.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
            await f.Vm.SendCommand.ExecuteAsync(null).ConfigureAwait(true);
            return f;
        }

        /// <summary>Advances one interval per poll timer, each only after the poller has armed it.</summary>
        public async Task AdvancePollTimersAsync(int count)
        {
            for (int timer = 1; timer <= count; timer++)
            {
                await this.Time.WaitForTimersAsync(timer).ConfigureAwait(true);
                this.Time.Advance(ChannelFriendRequestPoller.Interval);
            }
        }

        public async Task FindAsync()
        {
            this.Open();
            this.Vm.PhoneInput = "0901234567";
            await this.Vm.FindCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        public void Open()
        {
            this.Vm.OpenCommand.Execute(null);
            Assert.True(this.Vm.IsOpen);
        }

        public void ScriptFound()
        {
            _ = this.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_lookup));
            _ = this.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Found, "Nguyễn An"));
        }

        public void ScriptSent()
        {
            _ = this.Client.SendAsync(s_account, s_lookup, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_send));
            _ = this.Client.GetAsync(s_send, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Sent));
        }

        public void ScriptPending()
        {
            _ = this.Client.FindByPhoneAsync(s_account, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Ok(s_lookup));
            _ = this.Client.GetAsync(s_lookup, Arg.Any<CancellationToken>()).Returns(Poll(ChannelFriendRequestStatus.Pending));
        }

        public void Dispose() => this.Vm.Dispose();
    }
}
