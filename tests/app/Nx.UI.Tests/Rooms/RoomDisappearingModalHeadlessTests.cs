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
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>Headless checks of the disappearing-messages row and its radio modal.</summary>
[Collection("Headless")]
public sealed class RoomDisappearingModalHeadlessTests
{
    [Fact]
    public async Task DetailsPane_ShowsOneRow_WithTitleAndCurrentValue_AndNoChips()
    {
        await RunAsync((vm, details, modal, showcase) =>
        {
            _ = showcase;
            _ = modal;
            Button row = RowButton(details, vm);
            List<string?> texts = [.. row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)];
            Assert.Contains(vm.L.DisappearingMessagesLabel, texts);
            Assert.Contains(vm.Room.RoomActions.DisappearingText, texts);
            Assert.DoesNotContain(
                details.GetVisualDescendants().OfType<Button>(),
                b => b.CommandParameter is int seconds && seconds is 86400 or 604800 or 2592000);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Row_OpensModalWithCurrentValueChecked_CancelSendsNothing()
    {
        await RunAsync(async (vm, details, modal, showcase) =>
        {
            _ = showcase;
            RowButton(details, vm).Command!.Execute(null);
            Pump();

            Assert.True(vm.Room.RoomActions.Disappearing.IsOpen);
            List<RadioButton> radios = [.. modal.GetVisualDescendants().OfType<RadioButton>()];
            Assert.Equal(4, radios.Count);
            RadioButton checkedRadio = Assert.Single(radios, r => r.IsChecked == true);
            Assert.Equal(vm.Room.RoomActions.DisappearingText, checkedRadio.Content);

            Button cancel = modal.GetVisualDescendants().OfType<Button>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == vm.L.CancelButton));
            cancel.Command!.Execute(null);
            Pump();

            Assert.False(vm.Room.RoomActions.Disappearing.IsOpen);
            Assert.Equal(0, vm.Room.RoomActions.DisappearingSeconds);
            Assert.Equal(0, (await StoredAsync(showcase, vm).ConfigureAwait(true)).DisappearingSeconds);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SelectingAnotherRadio_ThenConfirm_SendsOnceWithThatValue()
    {
        await RunAsync(async (vm, details, modal, showcase) =>
        {
            _ = details;
            vm.Room.RoomActions.Disappearing.OpenCommand.Execute(null);
            Pump();
            DisappearingOptionViewModel target = vm.Room.RoomActions.Disappearing.Options.First(o => o.Seconds == 86400 && !o.IsSelected);
            RadioButton radio = modal.GetVisualDescendants().OfType<RadioButton>().First(r => ReferenceEquals(r.DataContext, target));
            radio.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.Equal(86400, vm.Room.RoomActions.Disappearing.SelectedSeconds);
            Assert.Equal(0, (await StoredAsync(showcase, vm).ConfigureAwait(true)).DisappearingSeconds);

            Button confirm = modal.GetVisualDescendants().OfType<Button>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == vm.L.ConfirmAcceptButton));
            await vm.Room.RoomActions.Disappearing.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = confirm;
            Pump();

            Assert.Equal(86400, (await StoredAsync(showcase, vm).ConfigureAwait(true)).DisappearingSeconds);
            Assert.Equal(86400, vm.Room.RoomActions.DisappearingSeconds);
        }).ConfigureAwait(true);
    }

    private static async Task<ConversationRoomItem> StoredAsync(ShowcaseWorkspaceSession showcase, WorkspaceViewModel vm)
        => (await showcase.LoadRoomsAsync().ConfigureAwait(true)).First(r => r.RoomId == vm.Room.ActiveRoomId);

    private static Button RowButton(ConversationDetailsView details, WorkspaceViewModel vm)
        => details.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, vm.Room.RoomActions.Disappearing.OpenCommand));

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, RoomDisappearingModalView, ShowcaseWorkspaceSession, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
                        ConversationRoomItem room = rooms.First(r => r.Section == WorkspaceSection.InternalChat && r.Kind != ConversationKind.Direct);
                        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                        ConversationDetailsView details = new() { DataContext = vm };
                        RoomDisappearingModalView modal = new() { DataContext = vm.Room.RoomActions.Disappearing };
                        Grid host = new();
                        host.Children.Add(details);
                        host.Children.Add(modal);
                        Window window = HeadlessWindows.Track(new Window { Width = 420, Height = 900, Content = host });
                        window.Show();
                        try
                        {
                            Pump();
                            await body(vm, details, modal, showcase).ConfigureAwait(true);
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
