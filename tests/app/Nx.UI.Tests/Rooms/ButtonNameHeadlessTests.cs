// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>What a screen reader hears for the buttons whose action depends on the room or the composer mode.</summary>
[Collection("Headless")]
public sealed class ButtonNameHeadlessTests
{
    [Theory]
    [InlineData(ConversationKind.ExternalCustomer)]
    [InlineData(ConversationKind.Direct)]
    [InlineData(ConversationKind.PrivateChannel)]
    public async Task RoomHeaderButtons_AreNamedByWhatTheyDoInThatKindOfRoom(ConversationKind kind)
        => await RunAsync(kind, (vm, timeline, details) =>
        {
            string expected = vm.Room.CanEditActiveRoomInfo ? vm.L.EditRoomInfoButton : vm.Room.ActiveRoomTitle;
            if (kind == ConversationKind.ExternalCustomer)
            {
                expected = vm.L.EditCustomerInfoButton;
            }
            else if (kind == ConversationKind.Direct)
            {
                expected = vm.L.QuickActionViewProfileLabel;
            }

            List<RoomInfoButton> buttons =
            [
                .. timeline.GetVisualDescendants().OfType<RoomInfoButton>(),
                .. details.GetVisualDescendants().OfType<RoomInfoButton>(),
            ];

            Assert.Equal(4, buttons.Count);
            Assert.All(buttons, b => Assert.Equal(expected, Name(b)));
        }).ConfigureAwait(true);

    [Theory]
    [InlineData(true, false, false, "customer")]
    [InlineData(false, false, false, "profile")]
    [InlineData(false, true, true, "room")]
    [InlineData(false, true, false, "Team")]
    public void RoomActionName_FollowsTheKindAndThePermission(bool customer, bool group, bool mayEdit, string expected)
    {
        object?[] values = [customer, group, mayEdit, "Team", "customer", "profile", "room"];

        Assert.Equal(expected, RoomInfoButton.ActionName.Convert(values, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SenderAvatar_SaysItOpensTheirProfile()
        => await RunAsync(ConversationKind.PrivateChannel, (vm, timeline, _) =>
        {
            Button avatar = timeline.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible
                && b.DataContext is MessageEntryViewModel { OpenSenderProfileCommand: { } open } && ReferenceEquals(b.Command, open));

            Assert.Equal($"{vm.L.QuickActionViewProfileLabel}: {((MessageEntryViewModel)avatar.DataContext!).SenderName}", Name(avatar));
        }).ConfigureAwait(true);

    [Fact]
    public async Task ReplyModeSwitch_TellsWhichModeIsOn()
        => await RunAsync(ConversationKind.ExternalCustomer, (vm, timeline, _) =>
        {
            Button Mode(System.Windows.Input.ICommand command) => timeline.GetVisualDescendants().OfType<Button>()
                .Single(b => ReferenceEquals(b.Command, command) && b.Name is "CompactReplyModeCustomer" or "CompactReplyModeNote");
            Button reply = Mode(vm.MessageComposer.SetPublicReplyModeCommand);
            Button note = Mode(vm.MessageComposer.SetInternalNoteModeCommand);
            AutomationPeer replyPeer = ControlAutomationPeer.CreatePeerForElement(reply);
            AutomationPeer notePeer = ControlAutomationPeer.CreatePeerForElement(note);
            Assert.Equal(vm.L.ReplyModeSelected, replyPeer.GetItemStatus());
            Assert.Equal(string.Empty, notePeer.GetItemStatus());

            note.Command!.Execute(null);
            Pump();

            Assert.Equal(string.Empty, replyPeer.GetItemStatus());
            Assert.Equal(vm.L.ReplyModeSelected, notePeer.GetItemStatus());
        }).ConfigureAwait(true);

    [Fact]
    public void ColorSwatch_IsNamedByThePaletteEntry()
    {
        object?[] values = [(byte)3, "red", "purple", "teal", "blue", "orange", "green", "pink", "indigo"];

        Assert.Equal("blue", ManageLabelsDialogView.ColorName.Convert(values, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string? Name(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(ConversationKind kind, Action<WorkspaceViewModel, ConversationTimelineView, ConversationDetailsView> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                FakeWorkspaceSession fake = new(time);
                await using (fake.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time, onOpenMemberProfile: static _ => Task.CompletedTask);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        IReadOnlyList<ConversationRoomItem> rooms = await fake.LoadRoomsAsync().ConfigureAwait(true);
                        ConversationRoomItem room = rooms.First(r => r.Kind == kind);
                        await vm.SwitchSectionCommand.ExecuteAsync(room.Section).ConfigureAwait(true);
                        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                        ConversationTimelineView timeline = new() { DataContext = vm, Width = 900 };
                        ConversationDetailsView details = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                        StackPanel both = new() { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { timeline, details } };
                        Window window = HeadlessWindows.Track(new Window { Width = 900 + DetailsPaneWidths.Panel, Height = 900, Content = both });
                        window.Show();
                        try
                        {
                            Pump();
                            body(vm, timeline, details);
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
