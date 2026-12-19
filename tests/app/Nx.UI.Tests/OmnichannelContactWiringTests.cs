// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Resources;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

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
            _ = f.Socket.UpdateChannelContactAsync(ChannelSessionFixture.ContactA, "Lan Anh", "0901234567", Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            ConversationRoomItem? changed = null;
            f.Session.OmnichannelConversationChanged += room => changed = room;

            OpStatus status = await f.Session
                .UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, " Lan Anh ", " 0901234567 ")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await f.Socket.Received(1).UpdateChannelContactAsync(ChannelSessionFixture.ContactA, "Lan Anh", "0901234567", Arg.Any<CancellationToken>()).ConfigureAwait(true);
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
            _ = f.Socket.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(refusal);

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
            _ = await f.Socket.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        ChannelSessionFixture g = ChannelSessionFixture.Create(OmnichannelPermissions.Handle);
        await using (g.ConfigureAwait(true))
        {
            g.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));

            Assert.Equal(OpStatus.Invalid, await g.Session.UpdateOmnichannelCustomerInfoAsync(ChannelSessionFixture.RoomA, "  ", "1").ConfigureAwait(true));
            _ = await g.Socket.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadContact_CallsGetContactAndReturnsPhone()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.GetChannelContactAsync(ChannelSessionFixture.ContactA, Arg.Any<CancellationToken>()).Returns(new GetChannelContactOutcome(
                OpStatus.Ok,
                new ChannelContactSnapshot(ChannelSessionFixture.ContactA, "Lan", "Lan Zalo", "+84901234567", Guid.Empty, [], 1)));

            (OpStatus status, string phone) = await f.Session.LoadOmnichannelContactAsync(ChannelSessionFixture.RoomA).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal("+84901234567", phone);
            _ = await f.Socket.Received(1).GetChannelContactAsync(ChannelSessionFixture.ContactA, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadContact_TypedForbidden_IsReturned()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            f.PushConversation(ChannelSessionFixture.Conv(ChannelSessionFixture.RoomA, ChannelSessionFixture.ContactA));
            _ = f.Socket.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new GetChannelContactOutcome(OpStatus.Forbidden, null));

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

            f.PushContact(new ChannelContactSnapshot(ChannelSessionFixture.ContactA, "Lan Anh", "Lan", "0987654321", Guid.Empty, [], 2));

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
            vm.BeginEditCustomerInfoCommand.Execute(null);
            Assert.True(vm.IsEditingCustomerInfo);
            vm.EditCustomerNameInput = "Lan Anh";
            vm.EditCustomerHandleInput = "0987654321";

            await vm.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("Lan Anh", vm.ActiveRoomTitle);
            Assert.Equal("0987654321", vm.DetailsCustomerHandle);
            Assert.False(vm.IsEditingCustomerInfo);
            Assert.False(vm.HasOmnichannelError);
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
            string titleBefore = vm.ActiveRoomTitle;
            string initialsBefore = vm.ActiveRoomInitials;
            string handleBefore = vm.DetailsCustomerHandle;
            vm.BeginEditCustomerInfoCommand.Execute(null);
            vm.EditCustomerNameInput = "Tên mới";
            vm.EditCustomerHandleInput = "không-hợp-lệ";

            await vm.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(titleBefore, vm.ActiveRoomTitle);
            Assert.Equal(initialsBefore, vm.ActiveRoomInitials);
            Assert.Equal(handleBefore, vm.DetailsCustomerHandle);
            Assert.Equal(loc.Get(expectedKey), vm.OmnichannelErrorText);
            Assert.True(vm.IsEditingCustomerInfo);
            Assert.Equal(titleBefore, vm.Conversations.First(c => c.RoomId == ChannelVmFixture.Room).Title);
        }
    }

    [Fact]
    public async Task NoHandlePermission_DisablesSaveCustomerInfo()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CanEditCustomerInfo);
            vm.BeginEditCustomerInfoCommand.Execute(null);
            Assert.False(vm.IsEditingCustomerInfo);
            vm.EditCustomerNameInput = "Tên mới";
            Assert.False(vm.CanSaveCustomerInfo);
            Assert.False(vm.SaveCustomerInfoCommand.CanExecute(null));

            await vm.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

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
            Assert.Equal("+84911112222", vm.DetailsCustomerHandle);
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

            Assert.Equal("Lan Anh", vm.ActiveRoomTitle);
            Assert.Equal("0987654321", vm.DetailsCustomerHandle);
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
}
