// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Contacts;

/// <summary>The line of the customer card about other customers with the same phone number.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PhoneDuplicateLineTests
{
    private const string Number = "0901234567";

    private static readonly PhoneDuplicateItem s_hoa = new(
        Guid.Parse("01930000-0000-7000-8000-00000000d101"), "Hoa", Guid.Parse("01930000-0000-7000-8000-00000000d201"), Guid.CreateVersion7(), ChannelKind.ZaloPersonal);

    private static readonly PhoneDuplicateItem s_an = new(
        Guid.Parse("01930000-0000-7000-8000-00000000d102"), "An", Guid.Parse("01930000-0000-7000-8000-00000000d202"), Guid.CreateVersion7(), ChannelKind.FacebookPage);

    [Fact]
    public async Task OpenCard_AsksForTheOpenCustomer_AndOneOtherIsNamed_WithoutTheNumber()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        LocalizationService loc = new();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PhoneDuplicateViewModel line = vm.CustomerInfo.PhoneDuplicates;

            _ = session.CustomerContacts.Received().ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>());
            Assert.True(line.HasLine);
            Assert.True(line.CanOpen);
            Assert.False(line.IsCount);
            Assert.True(line.CanMerge);
            Assert.Equal("Trùng số với Hoa", line.Text);

            loc.Locale = AppLocale.English;
            Assert.Equal("Same number as Hoa", line.Text);
        }
    }

    // A customer added by hand has no conversation: the name opens their record, under the name the line says.
    [Fact]
    public async Task TheNameOfACustomerWithoutAConversation_OpensTheirRecord()
    {
        PhoneDuplicateItem byHand = new(Guid.CreateVersion7(), "Chị Mai", Guid.Empty, Guid.Empty, default);
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, byHand);
        _ = session.CustomerCareClient.Returns(new FakeCustomerCareClient());
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.CustomerInfo.PhoneDuplicates.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.Navigation.IsCrmSection);
            Assert.Equal((byHand.ContactId, "Chị Mai"), (vm.Customers.Record.ContactId, vm.Customers.Record.Name));
            _ = session.CustomerConversations.DidNotReceive().MakeOmnichannelConversationKnownAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task SeveralOthers_AreCounted_AndATapOpensNone()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa, s_an);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PhoneDuplicateViewModel line = vm.CustomerInfo.PhoneDuplicates;

            Assert.Equal("Trùng số với 2 khách", line.Text);
            Assert.True(line.IsCount);
            Assert.False(line.CanOpen);
            await line.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = session.CustomerConversations.DidNotReceive().MakeOmnichannelConversationKnownAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task LanguageChange_RereadsTheLine()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        LocalizationService loc = new();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            List<string?> changed = [];
            vm.CustomerInfo.PhoneDuplicates.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            loc.Locale = AppLocale.English;

            Assert.Contains(nameof(PhoneDuplicateViewModel.Text), changed);
        }
    }

    [Fact]
    public async Task WithoutTheHandleRight_TheLineShows_AndNothingIsMerged()
    {
        IWorkspaceSession session = Session(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read), s_hoa);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PhoneDuplicateViewModel line = vm.CustomerInfo.PhoneDuplicates;

            Assert.True(line.HasLine);
            Assert.False(line.CanMerge);
            line.MergeCommand.Execute(null);
            Assert.False(vm.CustomerInfo.OmnichannelMerge.IsOpen);

            List<string?> changed = [];
            line.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            _ = session.OmnichannelPermissions.Returns(FakeWorkspaceData.AllPermissions);
            session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(FakeWorkspaceData.AllPermissions);

            Assert.Contains(nameof(PhoneDuplicateViewModel.CanMerge), changed);
            Assert.True(line.CanMerge);
        }
    }

    [Fact]
    public async Task NoAnswer_ShowsNoLineAndNoError()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
            Assert.Empty(vm.CustomerInfo.PhoneDuplicates.Text);
            Assert.False(vm.ActionBanner.HasText);
        }
    }

    [Fact]
    public async Task AClosedCard_AsksNothing_AndOpeningItAsks_OnBothLayouts()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.Navigation.IsDetailsPaneOpen = false;
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Card("0900000777"));
            Assert.Equal(0, Questions(session));

            vm.Navigation.IsDetailsPaneOpen = true;
            Assert.Equal(1, Questions(session));

            // The wide layout has no screen of its own for the card, so this changes nothing on screen.
            vm.Navigation.IsMobileDetailsOpen = true;
            Assert.Equal(1, Questions(session));
            vm.Navigation.IsMobileDetailsOpen = false;

            // The phone layout has its own screen for the card.
            vm.Navigation.IsCompactLayout = true;
            Assert.True(vm.CustomerInfo.PhoneDuplicates.IsCompact);
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            vm.Navigation.IsMobileDetailsOpen = true;
            Assert.Equal(1, Questions(session));
        }
    }

    [Fact]
    public async Task ACustomerWithoutANumber_IsNotAskedAbout()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        _ = session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, string.Empty)));
        IReadOnlyList<ConversationRoomItem> rooms = [Card(string.Empty)];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(0, Questions(session));
            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task ANumberReadFromTheServer_IsAskedAbout()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        IReadOnlyList<ConversationRoomItem> rooms = [Card(string.Empty)];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task ANumberChangedByAPush_OrByASave_IsAskedAboutAgain()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Card("0900000777"));
            Assert.Equal(1, Questions(session));

            // The same number again is no news.
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Card("0900000777"));
            Assert.Equal(1, Questions(session));

            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerPhoneInput = "0900000888";
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(Questions(session) > 0);

            // A save that leaves the number alone asks nothing.
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerNameInput = "Lan Anh";
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(0, Questions(session));
        }
    }

    [Fact]
    public async Task ASaveThatAPushOvertook_AsksOnceTheServerHoldsTheNumber()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        TaskCompletionSource<OpStatus> save = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(save.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerPhoneInput = "0900000888";
            Task saving = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Card("0900000888"));
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();

            save.SetResult(OpStatus.Ok);
            await saving.ConfigureAwait(true);

            Assert.Equal(1, Questions(session));
        }
    }

    [Fact]
    public async Task AnAnswerForACustomerNoLongerOpen_NeverLands()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions);
        TaskCompletionSource<IReadOnlyList<PhoneDuplicateItem>> late = new();
        _ = session.CustomerContacts.ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>()).Returns(late.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_an));
            await vm.SelectRoomAsync(s_an.RoomId).ConfigureAwait(true);

            late.SetResult([s_hoa]);

            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task AnotherCustomerOpened_DropsTheLineAtOnce()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        TaskCompletionSource<IReadOnlyList<PhoneDuplicateItem>> pending = new();
        _ = session.CustomerContacts.ListPhoneDuplicatesAsync(s_an.ContactId, Arg.Any<CancellationToken>()).Returns(pending.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_an));
            Assert.True(vm.CustomerInfo.PhoneDuplicates.HasLine);

            await vm.SelectRoomAsync(s_an.RoomId).ConfigureAwait(true);

            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task AnotherConversation_DropsTheLine_BeforeItsNumberIsRead()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_an));
            TaskCompletionSource<(OpStatus, string)> read = new();
            _ = session.CustomerContacts.LoadCustomerPhoneAsync(s_an.RoomId, Arg.Any<CancellationToken>()).Returns(read.Task);

            Task opening = vm.SelectRoomAsync(s_an.RoomId);
            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);

            read.SetResult((OpStatus.Ok, Number));
            await opening.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task NoCustomerOnScreen_LeavesNoLine()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);

            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task AFirstNumberSaved_IsAskedAbout()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        _ = session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, string.Empty)));
        IReadOnlyList<ConversationRoomItem> rooms = [Card(string.Empty)];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerPhoneInput = "0900000888";
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task TheLinesMergeButton_OverAnOpenPanel_PicksItsCustomers()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_an);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_hoa));
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
            merge.OpenMergeCustomerCommand.Execute(null);
            Assert.Equal(0, merge.SelectedCount);

            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);

            Assert.Equal(s_an.ContactId, Assert.Single(merge.MergeCandidates, static c => c.IsSelected).ContactId);
        }
    }

    [Fact]
    public async Task APickWithAnyConversationOnTheSameChannelAccount_IsWarnedAbout()
    {
        ConversationRoomItem open = Card(Number) with { ChannelAccountId = Guid.CreateVersion7() };
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_an);
        IReadOnlyList<ConversationRoomItem> rooms = [open];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            // An older conversation of the same customer, on the open conversation's account.
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(
                Other(s_an) with { RoomId = Guid.CreateVersion7(), ChannelAccountId = open.ChannelAccountId });

            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);

            Assert.True(vm.CustomerInfo.OmnichannelMerge.HasSameAccountWarning);
        }
    }

    [Fact]
    public async Task Merge_PicksTheseCustomers_AlsoUnloadedOnes_AndSendsExactlyThePicked_ThenAsksAgain()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa, s_an);
        List<Guid[]> sent = [];
        _ = session.CustomerContacts.MergeOmnichannelCustomersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent.Add([.. call.Arg<IReadOnlyList<Guid>>()]);
                return Task.FromResult(OpStatus.Ok);
            });
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            // Hoa's conversation is loaded, An's is not; a third customer, not offered, sorts before both.
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_hoa));
            PhoneDuplicateItem third = new(Guid.CreateVersion7(), "Aaa", Guid.CreateVersion7(), Guid.CreateVersion7(), ChannelKind.ZaloPersonal);
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(third));
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;

            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);

            Assert.True(merge.IsOpen);
            Assert.False(merge.IsConfirming);
            Assert.Equal([s_hoa.ContactId, s_an.ContactId, third.ContactId], merge.MergeCandidates.Select(static c => c.ContactId));
            Assert.Equal([true, true, false], merge.MergeCandidates.Select(static c => c.IsSelected));
            Assert.Equal("1 cuộc trò chuyện", merge.MergeCandidates[0].CountText);
            Assert.Empty(merge.MergeCandidates[1].CountText);
            Assert.Empty(sent);

            // The agent takes one out; a new conversation arriving and a search keep that choice.
            merge.ToggleMergeCandidateCommand.Execute(merge.MergeCandidates[0]);
            merge.RefreshLocalizedText();
            Assert.Equal([false, true, false], merge.MergeCandidates.Select(static c => c.IsSelected));
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            Assert.True(vm.CustomerInfo.PhoneDuplicates.HasLine);
            _ = session.CustomerContacts.ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>([]));
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(s_an.ContactId, Assert.Single(Assert.Single(sent)));
            Assert.True(Questions(session) > 0);

            // The server holds one customer now, so the line is gone.
            Assert.False(vm.CustomerInfo.PhoneDuplicates.HasLine);
        }
    }

    [Fact]
    public async Task TheLinesMergeButton_WhileAMergeIsOnItsWay_ChangesNothing()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa, s_an);
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.MergeOmnichannelCustomersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);
            merge.ToggleMergeCandidateCommand.Execute(merge.MergeCandidates.Single(static c => c.ContactId == s_an.ContactId));
            await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
            Task merging = merge.ConfirmMergeCustomersCommand.ExecuteAsync(null);
            Assert.True(merge.IsBusy);

            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);

            Assert.True(merge.IsConfirming);
            Assert.Equal(s_hoa.ContactId, Assert.Single(merge.MergeCandidates, static c => c.IsSelected).ContactId);
            answer.SetResult(OpStatus.Ok);
            await merging.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheOrdinaryMergeButton_AfterTheLine_PicksNobody()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_an);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);
            merge.CancelMergeCustomersCommand.Execute(null);

            merge.OpenMergeCustomerCommand.Execute(null);

            Assert.Empty(merge.MergeCandidates);
            Assert.Equal(0, merge.SelectedCount);
        }
    }

    [Fact]
    public async Task APickOnTheSameChannelAccount_IsWarnedAbout_LoadedOrNot()
    {
        ConversationRoomItem open = Card(Number) with { ChannelAccountId = s_an.ChannelAccountId };
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_an);
        IReadOnlyList<ConversationRoomItem> rooms = [open];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.PhoneDuplicates.MergeCommand.Execute(null);

            Assert.True(vm.CustomerInfo.OmnichannelMerge.HasSameAccountWarning);
        }
    }

    [Fact]
    public async Task AMergeByAnotherMember_IsNoticedFromTheMovedConversation()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.ClearReceivedCalls();
            session.CustomerContacts.ClearReceivedCalls();
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Other(s_hoa));
            Assert.Equal(0, Questions(session));

            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(
                Other(s_hoa) with { ChannelContactId = ChannelVmFixture.Contact });

            Assert.Equal(1, Questions(session));
        }
    }

    [Fact]
    public async Task TappingTheName_OpensThatConversation_AndLeavesThePhonesCardScreen()
    {
        IWorkspaceSession session = Session(FakeWorkspaceData.AllPermissions, s_hoa);
        _ = session.CustomerConversations.MakeOmnichannelConversationKnownAsync(s_hoa.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, ConversationRoomItem?)>((OpStatus.Ok, Other(s_hoa))));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.Navigation.IsCompactLayout = true;
            vm.Navigation.IsMobileConversationOpen = true;
            vm.Navigation.IsMobileDetailsOpen = true;

            await vm.CustomerInfo.PhoneDuplicates.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(s_hoa.RoomId, vm.Room.ActiveRoomId);
            Assert.False(vm.Navigation.IsMobileDetailsOpen);
        }
    }

    private static IWorkspaceSession Session(OmnichannelPermissionSet permissions, params PhoneDuplicateItem[] duplicates)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(permissions);
        _ = session.CustomerContacts.ListPhoneDuplicatesAsync(ChannelVmFixture.Contact, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>(duplicates));
        _ = session.CustomerContacts.ListPhoneDuplicatesAsync(Arg.Is<Guid>(static id => id != ChannelVmFixture.Contact), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PhoneDuplicateItem>>([]));
        return session;
    }

    private static int Questions(IWorkspaceSession session)
        => session.CustomerContacts.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(ICustomerContactWorkspaceSession.ListPhoneDuplicatesAsync));

    // The open conversation as the session pushes it.
    private static ConversationRoomItem Card(string phone) => new()
    {
        RoomId = ChannelVmFixture.Room,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = "Lan",
        CustomerHandle = phone,
        ChannelContactId = ChannelVmFixture.Contact,
        LastSeq = 1,
        LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
    };

    private static ConversationRoomItem Other(PhoneDuplicateItem customer) => Card(Number) with
    {
        RoomId = customer.RoomId,
        ChannelContactId = customer.ContactId,
        ChannelAccountId = customer.ChannelAccountId,
        ExternalChannel = customer.Channel,
        Title = customer.Name,
    };
}
