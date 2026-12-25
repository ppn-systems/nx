// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The X of an assignee is offered only to a member who may change the assignees of the open conversation.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the workspaces are disposed via await using.")]
public sealed class AssigneeRemoveButtonHeadlessTests
{
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000f102");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemoveButton_FollowsTheRightToAssign_AlsoWhileThePanelIsOpen(bool mayAssignAtFirst)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                OmnichannelPermissionSet may = OmnichannelPermissionSet.Create(
                    OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign);
                OmnichannelPermissionSet mayNot = OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
                IWorkspaceSession session = ChannelVmFixture.CreateSession(mayAssignAtFirst ? may : mayNot, assignees: [s_colleague]);
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    AssigneeSectionView view = new() { DataContext = vm, Width = 320 };
                    Window window = HeadlessWindows.Track(new Window { Width = 320, Height = 600, Content = view });
                    window.Show();
                    try
                    {
                        vm.Room.DetailsDrawer.IsAssigneeExpanded = true;
                        Render();
                        Button remove = view.GetVisualDescendants().OfType<Button>().Single(
                            b => ReferenceEquals(b.Command, vm.CustomerInfo.OmnichannelAssignment.AssignedAgents.Single().RemoveCommand));
                        Assert.Equal(mayAssignAtFirst, remove.IsEffectivelyVisible);

                        session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(mayAssignAtFirst ? mayNot : may);
                        Render();

                        Assert.Equal(!mayAssignAtFirst, remove.IsEffectivelyVisible);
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

    private static void Render()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}
