// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class OmnichannelContactWiringTests
{
    [Fact]
    public async Task SaveCustomerInfo_Success_SendsUpdateContactWithContactIdNamePhone()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(ChannelSessionFixture.ContactA, "Lan Anh", "0901234567", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            ConversationRoomItem? changed = null;
            f.Session.OmnichannelConversationChanged += room => changed = room;

            OpStatus status = await f.Session
                .UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, " Lan Anh ", " 0901234567 ")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await f.Socket.ChannelContacts.Received(1).UpdateChannelContactAsync(ChannelSessionFixture.ContactA, "Lan Anh", "0901234567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Null(changed);
        }
    }

    [Theory]
    [InlineData(OpStatus.Invalid)]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    public async Task UpdateCustomerInfo_ServerRefuses_PassesStatusThrough(OpStatus refusal)
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(refusal);

            Assert.Equal(refusal, await f.Session.UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, "Lan", "x").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task UpdateCustomerInfo_EmptyNameOrNoHandle_NeverCallsServer()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));

            Assert.Equal(OpStatus.Forbidden, await f.Session.UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, "Lan", "1").ConfigureAwait(true));
            _ = await f.Socket.ChannelContacts.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        ChannelSessionFixture g = ChannelSessionFixture.Create(OmnichannelPermissions.Handle);
        await using (g.ConfigureAwait(true))
        {
            g.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));

            Assert.Equal(OpStatus.Invalid, await g.Session.UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, "  ", "1").ConfigureAwait(true));
            _ = await g.Socket.ChannelContacts.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadContact_CallsGetContactAndReturnsPhone()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.ChannelContacts.GetChannelContactAsync(ChannelSessionFixture.ContactA, Arg.Any<CancellationToken>()).Returns(new GetChannelContactOutcome(
                OpStatus.Ok,
                new ChannelContactSnapshot(ChannelSessionFixture.ContactA, "Lan", "+84901234567", Guid.Empty, [], 1)));

            (OpStatus status, string phone) = await f.Session.LoadOmnichannelContactAsync(ChannelSessionFixture.RoomA).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal("+84901234567", phone);
            _ = await f.Socket.ChannelContacts.Received(1).GetChannelContactAsync(ChannelSessionFixture.ContactA, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadContact_TypedForbidden_IsReturned()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new GetChannelContactOutcome(OpStatus.Forbidden, null));

            (OpStatus status, string phone) = await f.Session.LoadOmnichannelContactAsync(ChannelSessionFixture.RoomA).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            Assert.Empty(phone);
        }
    }

    [Fact]
    public async Task ContactChangedPush_UpdatesTitleAndPhoneOfMatchingRooms()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            Guid otherContact = Guid.CreateVersion7();
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomB, otherContact));
            List<ConversationRoomItem> raised = [];
            f.Session.OmnichannelConversationChanged += raised.Add;

            f.PushContact(new ChannelContactSnapshot(ChannelSessionFixture.ContactA, "Lan Anh", "0987654321", Guid.Empty, [], 2));

            ConversationRoomItem room = Assert.Single(raised);
            Assert.Equal(ChannelSessionFixture.RoomA, room.RoomId);
            Assert.Equal("Lan Anh", room.Title);
            Assert.Equal("0987654321", room.CustomerHandle);
        }
    }

    [Fact]
    public async Task SaveCustomerInfo_Success_UpdatesHeaderAndClosesEditor()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.UpdateOmnichannelCustomerInfoAsync(ChannelVmFixture.Room, "Lan Anh", "0987654321", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            Assert.True(vm.CustomerInfo.IsEditingCustomerInfo);
            vm.CustomerInfo.EditCustomerNameInput = "Lan Anh";
            vm.CustomerInfo.EditCustomerHandleInput = "0987654321";

            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("Lan Anh", vm.Room.ActiveRoomTitle);
            Assert.Equal("0987654321", vm.CustomerInfo.DetailsCustomerHandle);
            Assert.False(vm.CustomerInfo.IsEditingCustomerInfo);
            Assert.False(vm.CustomerInfo.HasOmnichannelError);
        }
    }

    [Fact]
    public async Task SaveCustomerInfo_NewNameIsWhatAQuickReplyShows()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.All, [new QuickReplyTemplate("/a", "A", "Chào {{contact.name}}")]);
        _ = session.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerNameInput = "Lan Anh";
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.MessageComposer.RefreshQuickReplyPreviews();

            Assert.Equal("Chào Lan Anh", Assert.Single(vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries).Preview);
        }
    }

    [Fact]
    public async Task SaveCustomerInfo_ContactWithoutAName_SavesThePhoneAndNoName()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            string titleBefore = vm.Room.ActiveRoomTitle;
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            // The title ("Lan" here) is not offered as the name of a contact that has none.
            Assert.Equal(string.Empty, vm.CustomerInfo.EditCustomerNameInput);
            vm.CustomerInfo.EditCustomerHandleInput = "0987654321";
            Assert.True(vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received().UpdateOmnichannelCustomerInfoAsync(
                ChannelVmFixture.Room, string.Empty, "0987654321", Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(titleBefore, vm.Room.ActiveRoomTitle);
            Assert.Equal(titleBefore, vm.ConversationList.Conversations.First(c => c.RoomId == ChannelVmFixture.Room).Title);
        }
    }

    [Fact]
    public async Task Preview_FollowsTheConversation_WhenTwoHaveTheSameTitle()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.All, [new QuickReplyTemplate("/a", "A", "Chào {{contact.name}}")]);
        ConversationRoomItem room = Assert.Single(await session.LoadRoomsAsync(CancellationToken.None).ConfigureAwait(true));
        ConversationRoomItem first = room with { ContactName = "Trần Lan" };
        ConversationRoomItem second = first with { RoomId = Guid.CreateVersion7(), ContactName = "Lê Lan" };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, second]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, second]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            QuickReplyEntryViewModel entry = Assert.Single(vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries);
            Assert.Equal("Chào Trần Lan", entry.Preview);

            await vm.SelectRoomAsync(second.RoomId).ConfigureAwait(true);

            Assert.Equal("Chào Lê Lan", entry.Preview);
        }
    }

    [Theory]
    [InlineData(OpStatus.Invalid, "OmnichannelErrorPhoneInvalid")]
    [InlineData(OpStatus.NotFound, "OmnichannelErrorContactNotFound")]
    [InlineData(OpStatus.Forbidden, "OmnichannelErrorNoPermission")]
    [InlineData(OpStatus.Fault, "OmnichannelErrorGeneric")]
    public async Task SaveCustomerInfo_ServerRefuses_RollsBackAndShowsMappedError(OpStatus failure, string expectedKey)
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(failure));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            string titleBefore = vm.Room.ActiveRoomTitle;
            string initialsBefore = vm.Room.ActiveRoomInitials;
            string handleBefore = vm.CustomerInfo.DetailsCustomerHandle;
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerNameInput = "Tên mới";
            vm.CustomerInfo.EditCustomerHandleInput = "không-hợp-lệ";

            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(titleBefore, vm.Room.ActiveRoomTitle);
            Assert.Equal(initialsBefore, vm.Room.ActiveRoomInitials);
            Assert.Equal(handleBefore, vm.CustomerInfo.DetailsCustomerHandle);
            Assert.Equal(loc.Get(expectedKey), vm.CustomerInfo.OmnichannelErrorText);
            Assert.True(vm.CustomerInfo.IsEditingCustomerInfo);
            Assert.Equal(titleBefore, vm.ConversationList.Conversations.First(c => c.RoomId == ChannelVmFixture.Room).Title);
        }
    }

    [Fact]
    public async Task NoHandlePermission_DisablesSaveCustomerInfo()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.CanEditCustomerInfo);
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            Assert.False(vm.CustomerInfo.IsEditingCustomerInfo);
            vm.CustomerInfo.EditCustomerNameInput = "Tên mới";
            Assert.False(vm.CustomerInfo.CanSaveCustomerInfo);
            Assert.False(vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));

            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.DidNotReceive().UpdateOmnichannelCustomerInfoAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task OpenDetails_LoadsPhoneViaGetContact()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.LoadOmnichannelContactAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, "+84911112222")));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _ = await session.Received().LoadOmnichannelContactAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal("+84911112222", vm.CustomerInfo.DetailsCustomerHandle);
        }
    }

    [Fact]
    public async Task ContactPush_UpdatesActiveHeader()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            ConversationRoomItem pushed = new()
            {
                RoomId = ChannelVmFixture.Room,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                Title = "Lan Anh",
                CustomerHandle = "0987654321",
                ChannelContactId = ChannelVmFixture.Contact,
                LastSeq = 1,
            };

            session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(pushed);

            Assert.Equal("Lan Anh", vm.Room.ActiveRoomTitle);
            Assert.Equal("0987654321", vm.CustomerInfo.DetailsCustomerHandle);
        }
    }

    [Theory]
    [InlineData("vi-VN")]
    [InlineData("en")]
    public void MergeStrings_ExistAndAreNonEmpty_InBothResxFiles(string culture)
    {
        string[] keys =
        [
            nameof(LocalizationService.OmnichannelMergeCustomerButton),
            nameof(LocalizationService.OmnichannelMergePickerTitle),
            nameof(LocalizationService.OmnichannelMergeSearchPlaceholder),
            nameof(LocalizationService.OmnichannelMergeConversationCount),
            nameof(LocalizationService.OmnichannelMergeSameAccountWarning),
            nameof(LocalizationService.OmnichannelMergeConfirmText),
            nameof(LocalizationService.OmnichannelMergeConfirmButton),
            nameof(LocalizationService.OmnichannelMergeErrorForbidden),
            nameof(LocalizationService.OmnichannelMergeErrorNotFound),
            nameof(LocalizationService.OmnichannelMergeErrorInvalid),
        ];
        ResourceManager rm = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);
        CultureInfo info = CultureInfo.GetCultureInfo(culture);

        foreach (string key in keys)
        {
            string? value = rm.GetString(key, info);
            Assert.False(string.IsNullOrWhiteSpace(value), $"{culture} resource '{key}' is missing or empty.");
        }

        Assert.Equal(culture == "en" ? "Merge customers" : "Gộp khách hàng", rm.GetString(nameof(LocalizationService.OmnichannelMergeCustomerButton), info));
    }

    [Fact]
    public async Task Merge_MoreThanTenSources_ReturnsInvalid_AndNeverCallsTheSocket()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.ChannelContacts.MergeChannelContactsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            Guid[] ten = [.. Enumerable.Range(0, 10).Select(static _ => Guid.CreateVersion7())];
            Assert.Equal(OpStatus.Ok, await f.Session.MergeOmnichannelCustomersAsync(ChannelSessionFixture.RoomA, ten).ConfigureAwait(true));
            _ = await f.Socket.ChannelContacts.Received(1).MergeChannelContactsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            Guid[] eleven = [.. ten, Guid.CreateVersion7()];
            Assert.Equal(OpStatus.Invalid, await f.Session.MergeOmnichannelCustomersAsync(ChannelSessionFixture.RoomA, eleven).ConfigureAwait(true));
            _ = await f.Socket.ChannelContacts.Received(1).MergeChannelContactsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MergeCustomers_Confirm_SendsMergeContactsWithCurrentAsTarget()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            Guid other = Guid.CreateVersion7();
            _ = f.Socket.ChannelContacts.MergeChannelContactsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            Assert.Equal(OpStatus.Ok, await f.Session.MergeOmnichannelCustomersAsync(ChannelSessionFixture.RoomA, [other]).ConfigureAwait(true));
            _ = await f.Socket.ChannelContacts.Received(1).MergeChannelContactsAsync(
                ChannelSessionFixture.ContactA,
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == other),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, await f.Session.MergeOmnichannelCustomersAsync(ChannelSessionFixture.RoomA, []).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await f.Session.MergeOmnichannelCustomersAsync(Guid.CreateVersion7(), [other]).ConfigureAwait(true));
        }

        // The view model flow: pick, continue to the confirm step, confirm.
        MergeFlow flow = new(OpStatus.Ok, 3);
        flow.Vm.OpenMergeCustomerCommand.Execute(null);
        flow.Vm.ToggleMergeCandidateCommand.Execute(flow.Vm.MergeCandidates[0]);
        await flow.Vm.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(flow.Vm.IsConfirming);
        await flow.Vm.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await flow.Session.Received(1).MergeOmnichannelCustomersAsync(
            MergeFlow.CurrentRoom,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == MergeFlow.Candidate(0)),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.False(flow.Vm.IsOpen);
    }

    [Fact]
    public void MergeCustomers_CandidatesExcludeCurrentContact_AndCapAtTen()
    {
        MergeFlow flow = new(OpStatus.Ok, 12);
        flow.Vm.OpenMergeCustomerCommand.Execute(null);

        Assert.Equal(12, flow.Vm.MergeCandidates.Count);
        Assert.DoesNotContain(flow.Vm.MergeCandidates, c => c.ContactId == MergeFlow.CurrentContact);
        foreach (OmnichannelMergeCandidateViewModel candidate in flow.Vm.MergeCandidates)
        {
            flow.Vm.ToggleMergeCandidateCommand.Execute(candidate);
        }

        Assert.Equal(10, flow.Vm.SelectedCount);
        Assert.True(flow.Vm.CanConfirmMerge);
        flow.Vm.MergeSearchText = "khach 03";
        _ = Assert.Single(flow.Vm.MergeCandidates);
    }

    [Fact]
    public async Task MergeCustomers_Forbidden_ShowsLocalizedError()
    {
        MergeFlow flow = new(OpStatus.Forbidden, 2);
        flow.Vm.OpenMergeCustomerCommand.Execute(null);
        flow.Vm.ToggleMergeCandidateCommand.Execute(flow.Vm.MergeCandidates[0]);
        await flow.Vm.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
        await flow.Vm.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(flow.Vm.IsOpen);
        Assert.True(flow.Vm.HasError);
        Assert.Equal(flow.Loc.OmnichannelMergeErrorForbidden, flow.Vm.ErrorText);
    }

    private sealed class MergeFlow
    {
        public static readonly Guid CurrentRoom = Guid.Parse("01930000-0000-7000-8000-00000000a001");
        public static readonly Guid CurrentContact = Guid.Parse("01930000-0000-7000-8000-00000000a002");
        public static readonly Guid Account = Guid.Parse("01930000-0000-7000-8000-00000000a003");

        public MergeFlow(OpStatus result, int others)
        {
            this.Loc = new LocalizationService();
            this.Session = Substitute.For<IOmnichannelWorkspaceSession>();
            _ = this.Session.MergeOmnichannelCustomersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(result);
            List<ConversationRoomItem> rooms = [Room(CurrentRoom, CurrentContact, "Khach hien tai")];
            for (int i = 0; i < others; i++)
            {
                rooms.Add(Room(Guid.CreateVersion7(), Candidate(i), $"Khách {i:00}"));
            }

            rooms.Add(Room(Guid.CreateVersion7(), Candidate(0), "Khách 00"));
            IActiveRoomContext context = Substitute.For<IActiveRoomContext>();
            _ = context.ActiveRoomId.Returns(CurrentRoom);
            _ = context.ActiveRoom.Returns(rooms[0]);
            this.Vm = new OmnichannelMergeViewModel(this.Session, this.Loc, context, () => true, () => rooms);
        }

        public LocalizationService Loc { get; }

        public IOmnichannelWorkspaceSession Session { get; }

        public OmnichannelMergeViewModel Vm { get; }

        public static Guid Candidate(int index) => Guid.Parse($"01930000-0000-7000-8000-0000000b{index:0000}");

        private static ConversationRoomItem Room(Guid room, Guid contact, string title)
            => new()
            {
                RoomId = room,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = title,
                ChannelContactId = contact,
                ChannelAccountId = Account,
                LastSeq = 1,
            };
    }
}
