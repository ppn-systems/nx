// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Performance;

[Collection("Headless")]
public sealed class PerformanceMeasurementHeadlessTests
{
    private static readonly string[] s_lists = ["chats", "messages", "contacts", "customers"];

    // What the probe counts on: a frame's callback comes before the layout of that frame.
    [Fact]
    public Task AFrameCallback_RunsBeforeTheLayoutOfItsFrame()
        => PerformanceScene.RunAsync(scene =>
        {
            Border box = new() { Width = 10, Height = 10 };
            Window window = HeadlessWindows.Track(new Window { Width = 100, Height = 100, Content = box });
            window.Show();
            scene.Settle();
            bool? wasValid = null;

            box.Height = 20;
            window.RequestAnimationFrame(_ => wasValid = box.IsMeasureValid);
            PerformanceScene.Draw(window);

            Assert.False(wasValid);
            Assert.True(box.IsMeasureValid);
            window.Close();
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("messages")]
    [InlineData("chats")]
    [InlineData("contacts")]
    [InlineData("customers")]
    public Task AScrolledList_CountsUnderItsOwnKeyAndNoOther(string list)
        => PerformanceScene.RunAsync(async scene =>
        {
            if (list == "contacts")
            {
                await scene.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            }
            else if (list == "customers")
            {
                await scene.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
            }

            scene.Settle();
            ScrollViewer scroller = list switch
            {
                "messages" => scene.ScrollerOf<ListBox>("TimelineListBox"),
                "chats" => scene.ScrollerOf<ListBox>("ConversationsListBox"),
                "contacts" => scene.ScrollerOf<ContactsView>(),
                _ => scene.ScrollerOf<CustomerSectionView>(),
            };
            scene.Start();

            scene.Scroll(scroller);
            scene.Frame();
            scene.Scroll(scroller);
            scene.Frame();
            Dictionary<string, string> numbers = scene.Stop();

            Assert.Equal(
                s_lists.Select(name => name == list ? "2" : "0"),
                s_lists.Select(name => numbers[name + ".frames"]));
        }, height: list == "customers" ? 300 : 420);

    [Fact]
    public Task FramesWhileTheSettingsAreOpen_CountNowhere()
        => PerformanceScene.RunAsync(scene =>
        {
            scene.Start();
            scene.Shell.Settings.OpenAt(SettingsSection.Performance);

            scene.Frame(3_000);
            scene.Frame(3_000);
            scene.Shell.Settings.CloseCommand.Execute(null);
            // The gap that ends with the first frame after them began under them.
            scene.Frame(3_000);
            scene.Frame(40);
            Dictionary<string, string> numbers = scene.Stop();

            Assert.Equal(("40", "0"), (numbers["other.worst_ms"], numbers["other.over_700ms"]));
            return Task.CompletedTask;
        });

    // The control of the two tests below: a room that opens is counted, also the same one again on a phone.
    [Theory]
    [InlineData(1200)]
    [InlineData(380)]
    public Task AnOpenedRoom_CountsOnce_AlsoTheSameRoomAgainOnAPhone(int width)
        => PerformanceScene.RunAsync(
            async scene =>
            {
                Guid room = scene.Vm.ConversationList.Conversations.First(r => r.RoomId != scene.Vm.Room.ActiveRoomId).RoomId;
                scene.Start();

                await scene.Vm.SelectRoomAsync(room).ConfigureAwait(true);
                scene.Settle();
                if (scene.Shell.IsCompactLayout)
                {
                    scene.Vm.BackToConversationListCommand.Execute(null);
                    scene.Settle();
                    scene.Vm.Navigation.IsMobileConversationOpen = true;
                    scene.Settle();
                }

                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(
                    (scene.Shell.IsCompactLayout ? "2" : "1", "0"),
                    (numbers["room.count"], numbers["room_waited.count"]));
            },
            width);

    // A computer that slept with the app in front: a gap longer than a whole run is no frame.
    [Fact]
    public Task AGapLongerThanARun_IsNoFrame()
    {
        SleepingTime time = new();
        return PerformanceScene.RunAsync(
            scene =>
            {
                scene.Start();
                scene.Frame(40);

                // The run's own timer has not fired yet when the first frame after the sleep comes.
                time.Slept = TimeSpan.FromHours(1);
                scene.Frame();

                Assert.Equal("40", scene.Stop()["other.worst_ms"]);
                return Task.CompletedTask;
            },
            clock: time);
    }

    [Fact]
    public Task AFrameOfTheMeasurement_AllocatesNothing()
        => PerformanceScene.RunAsync(scene =>
        {
            scene.Start();
            _ = Measure(scene, 1_000);

            long allocated = Measure(scene, 40_000);

            Assert.Equal(0, allocated);
            return Task.CompletedTask;
        });

    // The clock of a test allocates when it is moved, so it stands still here.
    private static long Measure(PerformanceScene scene, int frames)
    {
        Nx.UI.ViewModels.Performance.PerformanceMeasurement measurement = scene.Shell.Performance.Measurement!;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < frames; i++)
        {
            measurement.Moved(Nx.UI.ViewModels.Performance.PerformanceList.Messages);
            measurement.Frame();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // The words of the report, on a phone and on a computer, in both languages.
    [Theory]
    [InlineData("Maker Model", 380)]
    [InlineData(null, 1200)]
    public Task TheCopiedText_HasOnlyKeysOfTheList_AndIsTheSameInBothLanguages(string? device, int width)
        => PerformanceScene.RunAsync(
            async scene =>
            {
                Guid[] rooms = [.. scene.Vm.ConversationList.Conversations.Select(static c => c.RoomId)];
                scene.Start();
                foreach (Guid room in rooms.Take(3))
                {
                    await scene.Vm.SelectRoomAsync(room).ConfigureAwait(true);
                    scene.Settle();
                }

                scene.Shell.Performance.StopCommand.Execute(null);
                string first = await CopyAsync(scene).ConfigureAwait(true);
                scene.Shell.ToggleLocaleCommand.Execute(null);
                scene.Shell.Settings.OpenAt(SettingsSection.Performance);
                scene.Settle();
                string second = await CopyAsync(scene).ConfigureAwait(true);

                Assert.Equal(first, second);
                Dictionary<string, string> numbers = PerformanceRecorderTests.Parse(first);
                Assert.Equal(Nx.UI.ViewModels.Performance.PerformanceReport.Keys.Where(k => device is not null || k != "device"), numbers.Keys);
                Assert.Equal(ClientBrand.BuildVersion, numbers["app"]);
                Assert.Equal("Test System 1", numbers["os"]);
                Assert.Equal(device, numbers.GetValueOrDefault("device"));
                Assert.NotEqual("0", numbers["room.count"]);
                Assert.All(
                    numbers.Where(static n => n.Key is not ("app" or "device" or "os")),
                    static n => Assert.True(double.TryParse(n.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _), n.Key));
                Assert.DoesNotContain(Environment.MachineName, first, StringComparison.OrdinalIgnoreCase);
            },
            width,
            deviceName: device,
            operatingSystem: "Test System 1");

    // The page with numbers, at phone and desktop width; NX_TEST_PICTURES saves its pictures.
    [Theory]
    [InlineData(360, 740)]
    [InlineData(1320, 860)]
    public Task ThePage_ShowsTheNumbersAndItsButtons(int width, int height)
        => PerformanceScene.RunAsync(
            async scene =>
            {
                scene.Shell.Settings.IsPhone = width < 600;
                scene.Start();
                await scene.Vm.SelectRoomAsync(scene.Vm.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
                scene.Settle();
                scene.Shell.Performance.StopCommand.Execute(null);
                scene.Shell.Settings.OpenAt(SettingsSection.Performance);
                scene.Settle();

                Button[] buttons = [.. scene.View.GetVisualDescendants().OfType<Button>()
                    .Where(static b => b.Name?.StartsWith("Performance", StringComparison.Ordinal) == true && b.IsEffectivelyVisible)];
                Assert.Equal(["PerformanceStartButton", "PerformanceStopButton", "PerformanceCopyButton"], buttons.Select(static b => b.Name));
                Assert.All(buttons, b => Assert.InRange(b.Bounds.Width, 1, width));
                ViewPictures.Save(TopLevel.GetTopLevel(scene.View) as Window ?? throw new InvalidOperationException(), $"performance-{width}");
            },
            width,
            height,
            deviceName: width < 600 ? "Maker Model" : null,
            operatingSystem: "Test System 1");

    private static async Task<string> CopyAsync(PerformanceScene scene)
    {
        scene.Clipboard.ClipboardText = null;
        await scene.Shell.Performance.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
        return Assert.IsType<string>(scene.Clipboard.ClipboardText);
    }

    /// <summary>A clock whose timestamps can leap ahead of its timers, as after a sleep.</summary>
    private sealed class SleepingTime : Microsoft.Extensions.Time.Testing.FakeTimeProvider
    {
        public TimeSpan Slept { get; set; }

        public override long GetTimestamp() => base.GetTimestamp() + (long)(this.Slept.TotalSeconds * this.TimestampFrequency);
    }
}
