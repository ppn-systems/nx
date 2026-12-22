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

namespace Nx.UI.Tests.Shell;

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

            _ = await session.Received(1).MarkReadAsync(s_room, 9, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }
}
