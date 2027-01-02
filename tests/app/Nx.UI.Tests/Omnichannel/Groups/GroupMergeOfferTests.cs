// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Groups;

/// <summary>A group is never offered for a customer merge, and neither is a contact that has one.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class GroupMergeOfferTests
{
    private static readonly Guid s_group = Guid.Parse("01930000-0000-7000-8000-00000000e2a1");
    private static readonly Guid s_direct = Guid.Parse("01930000-0000-7000-8000-00000000e2a2");
    private static readonly Guid s_mixedDirect = Guid.Parse("01930000-0000-7000-8000-00000000e2a3");
    private static readonly Guid s_mixedGroup = Guid.Parse("01930000-0000-7000-8000-00000000e2a4");
    private static readonly Guid s_groupContact = Guid.Parse("01930000-0000-7000-8000-00000000e3a1");
    private static readonly Guid s_directContact = Guid.Parse("01930000-0000-7000-8000-00000000e3a2");
    private static readonly Guid s_mixedContact = Guid.Parse("01930000-0000-7000-8000-00000000e3a3");

    [Fact]
    public async Task Candidates_LeaveOutGroups_AndContactsThatHaveOne()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PushOthers(session);

            vm.CustomerInfo.OmnichannelMerge.OpenMergeCustomerCommand.Execute(null);

            Assert.Equal(s_directContact, Assert.Single(vm.CustomerInfo.OmnichannelMerge.MergeCandidates).ContactId);
        }
    }

    [Fact]
    public async Task OpenGroupOrMixedContact_OffersNoMerge_AndADirectConversationOffersItAgain()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PushOthers(session);
            foreach (Guid refused in new[] { s_group, s_mixedDirect, s_mixedGroup })
            {
                await vm.SelectRoomAsync(refused).ConfigureAwait(true);
                vm.CustomerInfo.OmnichannelMerge.OpenMergeCustomerCommand.Execute(null);

                Assert.False(vm.CustomerInfo.CanMergeCustomer);
                Assert.False(vm.CustomerInfo.OmnichannelMerge.IsOpen);
                Assert.False(vm.CustomerInfo.CustomerChannels.ShowLinkHint);
            }

            await vm.SelectRoomAsync(s_direct).ConfigureAwait(true);
            vm.CustomerInfo.OmnichannelMerge.OpenMergeCustomerCommand.Execute(null);

            Assert.True(vm.CustomerInfo.CanMergeCustomer);
            Assert.True(vm.CustomerInfo.OmnichannelMerge.IsOpen);
        }
    }

    [Fact]
    public async Task MergeButton_IsGoneOnAnOpenGroup_BackOnADirectConversation_AndGoneWithoutTheRight()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
                IReadOnlyList<ConversationRoomItem> rooms =
                [
                    Room(ChannelVmFixture.Room, ChannelVmFixture.Contact, isGroup: false),
                    Room(s_group, s_groupContact, isGroup: true),
                ];
                _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
                _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));

                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1280, Height = 820, Content = view });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                        Assert.True(MergeButton(view, vm).IsEffectivelyVisible);

                        await vm.SelectRoomAsync(s_group).ConfigureAwait(true);
                        Assert.False(MergeButton(view, vm).IsVisible);

                        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                        Assert.True(MergeButton(view, vm).IsEffectivelyVisible);

                        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Empty);
                        session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Empty);
                        Assert.False(MergeButton(view, vm).IsVisible);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static Button MergeButton(AppShellView view, WorkspaceViewModel vm)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        CustomerMergeView merge = Assert.Single(view.GetVisualDescendants().OfType<CustomerMergeView>());
        return Assert.Single(
            merge.GetVisualDescendants().OfType<Button>(),
            b => ReferenceEquals(b.Command, vm.CustomerInfo.OmnichannelMerge.OpenMergeCustomerCommand));
    }

    private static void PushOthers(IWorkspaceSession session)
    {
        foreach (ConversationRoomItem room in new[]
        {
            Room(s_group, s_groupContact, isGroup: true),
            Room(s_direct, s_directContact, isGroup: false),
            Room(s_mixedDirect, s_mixedContact, isGroup: false),
            Room(s_mixedGroup, s_mixedContact, isGroup: true),
        })
        {
            session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(room);
        }
    }

    private static ConversationRoomItem Room(Guid roomId, Guid contactId, bool isGroup) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = "Lan",
        ChannelContactId = contactId,
        IsGroup = isGroup,
        LastSeq = 1,
        LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
    };
}
