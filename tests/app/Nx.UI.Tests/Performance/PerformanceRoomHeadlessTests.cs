// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.UI.Tests.Performance;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PerformanceRoomHeadlessTests
{
    // The frame that finds the rows comes before their layout, so the time runs to the frame after it.
    [Fact]
    public Task TheTimeOfARoom_RunsToTheFrameAfterTheOneThatFindsItsRows()
    {
        PerformanceRooms rooms = new();
        return PerformanceScene.RunAsync(
            async scene =>
            {
                rooms.Answer.SetResult([PerformanceRooms.Message(PerformanceRooms.Second)]);
                scene.Start();

                await scene.Vm.SelectRoomAsync(PerformanceRooms.Second).ConfigureAwait(true);
                scene.Frame(100);
                scene.Frame(700);
                scene.Frame(5_000);
                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(("1", "800"), (numbers["room.count"], numbers["room.worst_ms"]));
            },
            session: rooms.Session);
    }

    [Fact]
    public Task ARoomThatOpenedAcrossASleep_CountsNowhere()
    {
        PerformanceRooms rooms = new();
        return PerformanceScene.RunAsync(
            async scene =>
            {
                scene.Start();
                Task open = scene.Vm.SelectRoomAsync(PerformanceRooms.Second);
                scene.Frame();

                scene.Frame(31_000);
                rooms.Answer.SetResult([PerformanceRooms.Message(PerformanceRooms.Second)]);
                await open.ConfigureAwait(true);
                scene.Settle();
                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(("0", "0"), (numbers["room.count"], numbers["room_waited.count"]));
            },
            session: rooms.Session);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(380)]
    public Task ARoomThatShowedThePlaceholder_CountsOnlyUnderRoomWaited(int width)
    {
        PerformanceRooms rooms = new();
        return PerformanceScene.RunAsync(
            async scene =>
            {
                scene.Start();
                Task open = scene.Vm.SelectRoomAsync(PerformanceRooms.Second);
                scene.Frame(300);
                scene.Frame(300);
                Assert.True(scene.Vm.Room.MessagesLoading.IsShown);

                rooms.Answer.SetResult([PerformanceRooms.Message(PerformanceRooms.Second)]);
                await open.ConfigureAwait(true);
                scene.Settle();
                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(("0", "1"), (numbers["room.count"], numbers["room_waited.count"]));
                // From the opening, over the two frames of the wait.
                Assert.InRange(double.Parse(numbers["room_waited.worst_ms"], System.Globalization.CultureInfo.InvariantCulture), 600, 900);
            },
            width,
            session: rooms.Session);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 300)]
    [InlineData(true, 300)]
    public Task ARoomThatFailedOrHoldsNothing_CountsNowhere_AlsoWhenAMessageComesLater(bool failed, int wait)
    {
        PerformanceRooms rooms = new();
        _ = rooms.Session.LastMessageLoadFailed(PerformanceRooms.Second).Returns(failed);
        return PerformanceScene.RunAsync(
            async scene =>
            {
                scene.Start();
                Task open = scene.Vm.SelectRoomAsync(PerformanceRooms.Second);
                if (wait > 0)
                {
                    scene.Frame(wait);
                }

                rooms.Answer.SetResult([]);
                await open.ConfigureAwait(true);
                scene.Settle();
                scene.Frame(1_000);
                rooms.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(PerformanceRooms.Message(PerformanceRooms.Second));
                scene.Settle();
                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(("0", "0"), (numbers["room.count"], numbers["room_waited.count"]));
            },
            session: rooms.Session);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(380)]
    public Task ARoomLeftBeforeItsMessagesStood_CountsNowhere(int width)
    {
        PerformanceRooms rooms = new();
        return PerformanceScene.RunAsync(
            async scene =>
            {
                scene.Start();
                Task open = scene.Vm.SelectRoomAsync(PerformanceRooms.Second);
                scene.Frame();
                bool isPhone = scene.Shell.IsCompactLayout;
                if (isPhone)
                {
                    scene.Vm.BackToConversationListCommand.Execute(null);
                }
                else
                {
                    await scene.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                }

                scene.Frame();
                rooms.Answer.SetResult([PerformanceRooms.Message(PerformanceRooms.Second)]);
                await open.ConfigureAwait(true);
                scene.Settle();
                Dictionary<string, string> numbers = scene.Stop();

                Assert.Equal(("0", "0"), (numbers["room.count"], numbers["room_waited.count"]));
            },
            width,
            session: rooms.Session);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(380)]
    public Task ARoomOpenedForTheCustomersPanels_CountsNowhere(int width)
        => PerformanceScene.RunAsync(
            async scene =>
            {
                await scene.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
                scene.Vm.Customers.ShowListCommand.Execute(null);
                scene.Settle();
                Guid before = scene.Vm.Room.ActiveRoomId;
                scene.Start();

                // A record that stands on another conversation than the one that is open changes the room.
                for (int i = 0; i < scene.Vm.Customers.Rows.Count && scene.Vm.Room.ActiveRoomId == before; i++)
                {
                    scene.Vm.Customers.OpenCommand.Execute(scene.Vm.Customers.Rows[i]);
                    scene.Settle();
                }

                Dictionary<string, string> numbers = scene.Stop();

                // The positive control: the record did open a conversation behind it.
                Assert.NotEqual(before, scene.Vm.Room.ActiveRoomId);
                Assert.Equal(("0", "0"), (numbers["room.count"], numbers["room_waited.count"]));
            },
            width);
}
