// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;

using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.Preferences;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>Pins the removal of the per-user "send read receipts" toggle (the organization switch replaces it).</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ReadReceiptsPreferenceRemovedTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void UserPreferences_HasNoSendReadReceiptsProperty()
        => Assert.Null(typeof(UserPreferences).GetProperty("SendReadReceipts"));

    [Fact]
    public void WorkspacePreferences_HasNoSendReadReceiptsProperty()
        => Assert.Null(typeof(WorkspacePreferences).GetProperty("SendReadReceipts"));

    [Fact]
    public void SettingsView_HasNoReadReceiptsRow_AndNoDanglingSeparator()
    {
        string axaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "ui", "Nx.UI.Components", "Views", "SettingsModalView.axaml"));

        Assert.DoesNotContain("SendReadReceipts", axaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SettingsReadReceiptsLabel", axaml, StringComparison.Ordinal);

        int start = axaml.IndexOf("SettingsShowOnlineLabel", StringComparison.Ordinal);
        int end = axaml.IndexOf("<!-- 4. Sync & Backup -->", start, StringComparison.Ordinal);
        string card = axaml[start..end];
        int rows = card.Split("<ToggleSwitch", StringSplitOptions.None).Length - 1;
        int separators = card.Split("<Border Height=\"1\"", StringSplitOptions.None).Length - 1;

        Assert.Equal(3, rows);
        Assert.Equal(rows - 1, separators);
    }

    [Fact]
    public void ResxKey_SettingsReadReceiptsLabel_IsGoneInBothCultures()
    {
        string resources = Path.Combine(FindRepoRoot(), "ui", "Nx.UI.Core", "Resources");
        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            Assert.DoesNotContain("name=\"SettingsReadReceiptsLabel\"", File.ReadAllText(Path.Combine(resources, file)), StringComparison.Ordinal);
        }

        Assert.Null(typeof(LocalizationService).GetProperty("SettingsReadReceiptsLabel"));
    }

    [Fact]
    public async Task LegacyPreferencesJsonWithSendReadReceipts_StillDeserializes()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-prefs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"ShowOnlineStatus\":false,\"SendReadReceipts\":false,\"SendTypingIndicator\":false,\"AutoRestoreDrafts\":false,\"EnableEmojiShortcuts\":true,\"EnableMentionSuggestions\":false}").ConfigureAwait(true);
            JsonFileUserPreferencesStore store = new(path);

            UserPreferences loaded = await store.LoadAsync().ConfigureAwait(true);

            Assert.False(loaded.ShowOnlineStatus);
            Assert.False(loaded.SendTypingIndicator);
            Assert.False(loaded.AutoRestoreDrafts);
            Assert.True(loaded.EnableEmojiShortcuts);
            Assert.False(loaded.EnableMentionSuggestions);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SelectRoom_WithUnread_AlwaysSendsMarkRead()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-00000000f100"),
            DisplayName = "Tôi",
        });
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh",
            LastSeq = 9,
            LastReadSeq = 4,
            UnreadCount = 5,
            LastActivityAtUtc = s_now,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

            await session.Received(1).MarkReadAsync(s_room, 9, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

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
