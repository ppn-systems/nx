// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Shell.Push;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell.Notifications;
using Xunit;

namespace Nx.UI.Tests.Shell;

public sealed class PushTargetTests
{
    private const string Organization = "01930000-0000-7000-8000-000000000001";
    private const string Room = "01930000-0000-7000-8000-000000000002";

    [Fact]
    public void Parse_ReadsTheChatAndTheAnnouncementPayload()
    {
        Dictionary<string, string> chat = new()
        {
            ["v"] = "1",
            ["kind"] = "chat",
            ["organization"] = Organization,
            ["room"] = Room,
            ["seq"] = "7",
            ["reason"] = "1",
        };
        Dictionary<string, string> announcement = new()
        {
            ["v"] = "1",
            ["kind"] = "announcement",
            ["organization"] = Organization,
            ["reason"] = "6",
        };

        Assert.Equal(new RoomPushTarget(Guid.Parse(Organization), Guid.Parse(Room)), Parse(chat));
        Assert.Equal(new AnnouncementPushTarget(Guid.Parse(Organization)), Parse(announcement));
    }

    [Theory]
    [InlineData(Room, true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public void Parse_ReadsTheConversationPayload_OnlyWithAConversation(string? conversation, bool isTarget)
    {
        Dictionary<string, string?> values = new()
        {
            ["v"] = "1",
            ["kind"] = "conversation",
            ["organization"] = Organization,
            ["conversation"] = conversation,
            ["reason"] = "7",
        };

        PushTarget? target = PushTarget.Parse(key => values.GetValueOrDefault(key));

        Assert.Equal(isTarget ? new ConversationPushTarget(Guid.Parse(Organization), Guid.Parse(Room)) : null, target);
    }

    [Theory]
    [InlineData(Room, true)]
    [InlineData(null, false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public void Parse_ReadsTheCustomerPayload_OnlyWithAContact(string? contact, bool isTarget)
    {
        Dictionary<string, string?> values = new()
        {
            ["v"] = "1",
            ["kind"] = "customer",
            ["organization"] = Organization,
            ["contact"] = contact,
            ["reason"] = "11",
        };

        PushTarget? target = PushTarget.Parse(key => values.GetValueOrDefault(key));

        Assert.Equal(isTarget ? new CustomerPushTarget(Guid.Parse(Organization), Guid.Parse(Room)) : null, target);
    }

    [Theory]
    [InlineData(null, "chat", Organization, Room)]
    [InlineData("2", "chat", Organization, Room)]
    [InlineData("1", null, Organization, Room)]
    [InlineData("1", "customer", Organization, Room)]
    [InlineData("1", "chat", null, Room)]
    [InlineData("1", "chat", "", Room)]
    [InlineData("1", "chat", "not-an-id", Room)]
    [InlineData("1", "chat", "00000000-0000-0000-0000-000000000000", Room)]
    [InlineData("1", "chat", Organization, null)]
    [InlineData("1", "chat", Organization, "")]
    [InlineData("1", "chat", Organization, "0193")]
    [InlineData("1", "chat", Organization, "00000000-0000-0000-0000-000000000000")]
    [InlineData("1", "announcement", null, null)]
    public void Parse_GivesNoTargetForAnythingElse(string? version, string? kind, string? organization, string? room)
    {
        Dictionary<string, string?> values = new() { ["v"] = version, ["kind"] = kind, ["organization"] = organization, ["room"] = room };

        Assert.Null(PushTarget.Parse(key => values.GetValueOrDefault(key)));
    }

    [Fact]
    public void Relay_KeepsTheNewestTargetUntilTheShellConnects_ThenDeliversOnTheDispatcher()
    {
        PushTapRelay relay = new();
        QueuedUIDispatcher dispatcher = new();
        List<PushTarget> opened = [];
        Guid newest = Guid.CreateVersion7();
        relay.Submit(Chat(Guid.CreateVersion7()));
        relay.Submit(Chat(newest));
        relay.Submit(new Dictionary<string, string> { ["from"] = "another app" });

        relay.Connect(dispatcher, opened.Add);
        Assert.Empty(opened);
        dispatcher.RunAll();

        Assert.Equal([new RoomPushTarget(Guid.Parse(Organization), newest)], opened);

        Guid later = Guid.CreateVersion7();
        relay.Submit(Chat(later));
        dispatcher.RunAll();

        Assert.Equal(new RoomPushTarget(Guid.Parse(Organization), later), opened[^1]);
        Assert.Equal(2, opened.Count);
    }

    private static Dictionary<string, string> Chat(Guid room)
        => new() { ["v"] = "1", ["kind"] = "chat", ["organization"] = Organization, ["room"] = room.ToString("D") };

    private static PushTarget? Parse(Dictionary<string, string> values) => PushTarget.Parse(key => values.GetValueOrDefault(key));
}
