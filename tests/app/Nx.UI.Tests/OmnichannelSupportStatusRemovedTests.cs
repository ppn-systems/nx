// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[Collection("Headless")]
public sealed class OmnichannelSupportStatusRemovedTests
{
    private static readonly string[] s_removedKeys =
    [
        "OmnichannelStatusHeader",
        "OmnichannelStatusOpen",
        "OmnichannelStatusPending",
        "OmnichannelStatusResolved",
    ];

    [Fact]
    public void DetailsView_HasNoSupportStatusSection()
    {
        string axaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "ui", "Nx.UI.Components", "Views", "ConversationDetailsView.axaml"));

        foreach (string forbidden in s_removedKeys.Concat(["ActiveOmnichannelStateText", "SetOmnichannelState"]))
        {
            Assert.DoesNotContain(forbidden, axaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ResxKeys_AreGoneInBothCultures()
    {
        string resources = Path.Combine(FindRepoRoot(), "ui", "Nx.UI.Core", "Resources");
        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            string text = File.ReadAllText(Path.Combine(resources, file));
            foreach (string key in s_removedKeys)
            {
                Assert.DoesNotContain($"name=\"{key}\"", text, StringComparison.Ordinal);
            }
        }

        foreach (string key in s_removedKeys)
        {
            Assert.Null(typeof(LocalizationService).GetProperty(key));
        }
    }

    [Fact]
    public void WorkspaceViewModel_HasNoStatusCommandsOrText()
    {
        Assert.DoesNotContain(
            typeof(WorkspaceViewModel).GetMembers(),
            m => m.Name.StartsWith("SetOmnichannelState", StringComparison.Ordinal) || m.Name == "ActiveOmnichannelStateText");
    }

    [Fact]
    public void LegacyCachedRoomPayload_WithOmniState_StillDeserializes()
    {
        Guid roomId = Guid.NewGuid();
        string json = JsonSerializer.Serialize(new ConversationRoomItem { RoomId = roomId, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, Title = "Khách cũ", CustomerHandle = "0901234567" }, LocalStoreJsonContext.Default.ConversationRoomItem);
        json = json.TrimEnd('}') + ",\"OmniState\":2}";

        ConversationRoomItem? room = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem);

        Assert.NotNull(room);
        Assert.Equal(roomId, room.RoomId);
        Assert.Equal("Khách cũ", room.Title);
        Assert.Equal("0901234567", room.CustomerHandle);
    }

    [Fact]
    public async Task FormerlyPendingAndResolvedConversations_StillAppearAndAreSelectable()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession inner = new(time);
        await using (inner.ConfigureAwait(true))
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(inner.Account);
            _ = session.LoadRoomsAsync(Arg.Any<System.Threading.CancellationToken>()).Returns(await inner.LoadRoomsAsync().ConfigureAwait(true));
            _ = session.LoadContactsAsync(Arg.Any<System.Threading.CancellationToken>()).Returns(await inner.LoadContactsAsync().ConfigureAwait(true));

            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                ConversationRoomItem pending = NewRoom("Khách chờ", time);
                ConversationRoomItem resolved = NewRoom("Khách xong", time);
                session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(pending);
                session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(resolved);

                Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == pending.RoomId);
                Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == resolved.RoomId);
            }
        }
    }

    private static ConversationRoomItem NewRoom(string title, TimeProvider time)
        => new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = title,
            LastSeq = 1,
            UnreadCount = 1,
            LastActivityAtUtc = time.GetUtcNow(),
        };

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
