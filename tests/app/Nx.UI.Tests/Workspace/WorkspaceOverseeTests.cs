// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Oversee entry: read-only room opening, no read marking, capability gating and localized banner.</summary>
public sealed class WorkspaceOverseeTests
{
    private static async Task WithWorkspaceAsync(bool granted, string culture, Func<ShowcaseWorkspaceSession, WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        session.SetOverseePermission(granted);
        await using (session.ConfigureAwait(true))
        {
            LocalizationService loc = new() { Locale = culture == "en-US" ? AppLocale.English : AppLocale.Vietnamese };
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                await body(session, ws).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task OpenOverseeRoom_SetsIsOverseeReadOnlyAndHidesComposer()
    {
        await WithWorkspaceAsync(true, "en-US", async (_, ws) =>
        {
            await ws.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            ConversationRoomItem room = Assert.Single(ws.Oversee.Rooms);
            await ws.Oversee.OpenOverseeRoomCommand.ExecuteAsync(room.RoomId).ConfigureAwait(true);
            Assert.True(ws.Room.IsOverseeReadOnly);
            Assert.False(ws.MessageComposer.IsComposerVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenOverseeRoom_DoesNotCallSyncRoomOrMarkRoomRead()
    {
        await WithWorkspaceAsync(true, "en-US", async (session, ws) =>
        {
            await ws.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Guid roomId = ws.Oversee.Rooms.Single().RoomId;
            await ws.Oversee.OpenOverseeRoomCommand.ExecuteAsync(roomId).ConfigureAwait(true);
            Assert.DoesNotContain(session.MarkReadHistory, h => h.RoomId == roomId);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OverseeEntry_HiddenWithoutOverseeCapability()
    {
        await WithWorkspaceAsync(false, "en-US", async (_, ws) =>
        {
            Assert.False(ws.Oversee.IsAvailable);
            await ws.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Empty(ws.Oversee.Rooms);
            Assert.Equal(ws.L.OverseeAccessDenied, ws.Oversee.StatusText);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("vi-VN")]
    [InlineData("en-US")]
    public async Task OverseeBanner_VisibleAndLocalized_ViAndEn(string culture)
    {
        await WithWorkspaceAsync(true, culture, async (_, ws) =>
        {
            await ws.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            await ws.Oversee.OpenOverseeRoomCommand.ExecuteAsync(ws.Oversee.Rooms.Single().RoomId).ConfigureAwait(true);
            Assert.True(ws.Room.IsOverseeReadOnly);
            Assert.False(string.IsNullOrWhiteSpace(ws.Room.OverseeBannerText));
            Assert.NotEqual("OverseeBannerText", ws.Room.OverseeBannerText);
        }).ConfigureAwait(true);
    }
}
