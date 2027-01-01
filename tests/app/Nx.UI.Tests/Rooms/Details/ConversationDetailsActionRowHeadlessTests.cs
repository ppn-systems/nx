// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

/// <summary>Headless checks of the details-pane quick-action row and the notification-level row at the details pane width.</summary>
[Collection("Headless")]
public sealed class ConversationDetailsActionRowHeadlessTests
{
    [Theory]
    [InlineData(DetailsPaneWidths.Panel)]
    [InlineData(DetailsPaneWidths.LegacyMinimum)]
    public async Task GroupRoom_ActionRow_HasOneBell_OneLine_AndSeparateNotifyLevelRow(double paneWidth)
        => await RunAsync(isDirect: false, paneWidth, Verify).ConfigureAwait(true);

    [Theory]
    [InlineData(DetailsPaneWidths.Panel)]
    [InlineData(DetailsPaneWidths.LegacyMinimum)]
    public async Task DirectRoom_ActionRow_HasOneBell_OneLine_AndSeparateNotifyLevelRow(double paneWidth)
        => await RunAsync(isDirect: true, paneWidth, Verify).ConfigureAwait(true);

    private static void Verify(WorkspaceViewModel vm, ConversationDetailsView view)
    {
        List<Button> quick = [.. view.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.GetVisualAncestors().OfType<RoomQuickActionsView>().Any())];
        Assert.Equal(5, quick.Count);

        Assert.DoesNotContain(quick, b => IsBoundTo(b, vm.Room.RoomActions.NotifyLevel.OpenCommand));
        // Icon resources are not loaded in the headless host, so the bell is identified by its command; the AXAML
        // guard in ConversationInfoPanelGuardTests pins that only the mute button carries a bell glyph.
        _ = Assert.Single(quick, b => IsBoundTo(b, vm.Room.MuteDialog.OpenOrUnmuteCommand));

        _ = Assert.Single(quick.Select(b => b.Bounds.Y).Distinct());

        Button row = view.GetVisualDescendants().OfType<Button>().Single(b => IsBoundTo(b, vm.Room.RoomActions.NotifyLevel.OpenCommand));
        Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == vm.L.NotifyLevelRowTitle);
        Assert.DoesNotContain(quick, b => ReferenceEquals(b, row));
    }

    private static bool IsBoundTo(Button b, object command) => ReferenceEquals(b.Command, command);

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(bool isDirect, double paneWidth, Action<WorkspaceViewModel, ConversationDetailsView> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                FakeWorkspaceSession fake = new(time);
                await using (fake.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        IReadOnlyList<ConversationRoomItem> rooms = await fake.LoadRoomsAsync().ConfigureAwait(true);
                        if (isDirect)
                        {
                            ConversationRoomItem room = rooms.First(r => r.Section == WorkspaceSection.InternalChat && r.Kind == ConversationKind.Direct);
                            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                        }
                        else
                        {
                            // A group the caller created: they are its Owner, i.e. the worst case with Manage visible.
                            await vm.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                            vm.CreateGroupDialog.Candidates[0].IsSelected = true;
                            vm.CreateGroupDialog.Name = "Nhóm kiểm thử";
                            await vm.CreateGroupDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                        }

                        Assert.True(isDirect || vm.Room.CanManageActiveRoom, "The fake must offer a group room the caller manages.");
                        ConversationDetailsView view = new() { DataContext = vm, Width = paneWidth };
                        Window window = HeadlessWindows.Track(new Window { Width = paneWidth, Height = 900, Content = view });
                        window.Show();
                        try
                        {
                            Pump();
                            body(vm, view);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
