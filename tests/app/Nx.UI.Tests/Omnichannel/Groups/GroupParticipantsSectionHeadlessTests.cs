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

namespace Nx.UI.Tests.Omnichannel.Groups;

/// <summary>Headless check that the participants section stays hidden when the session offers no participant client.</summary>
[Collection("Headless")]
public sealed class GroupParticipantsSectionHeadlessTests
{
    [Fact]
    public async Task Section_IsHidden_WhenNoClient()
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
                        ConversationRoomItem room = rooms.First(r => r.Section == WorkspaceSection.Omnichannel);
                        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

                        ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                        Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 900, Content = view });
                        window.Show();
                        try
                        {
                            for (int i = 0; i < 12; i++)
                            {
                                Dispatcher.UIThread.RunJobs();
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                            }

                            Control section = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "GroupParticipantsSection");
                            Assert.False(vm.Room.GroupParticipants.IsVisible);
                            Assert.False(section.IsEffectivelyVisible);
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
