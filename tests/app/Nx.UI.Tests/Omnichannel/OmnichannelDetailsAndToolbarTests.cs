// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[Collection("Headless")]
public sealed class OmnichannelDetailsAndToolbarTests
{
    [Fact]
    public async Task Omnichannel_OrganizationLabels_AreSeparateFromPersonalLabels_AndStaySynchronized()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);

                // Internal Chat uses personal labels.
                Assert.Same(vm.ConversationList.Labels, vm.ConversationList.ActiveLabels);
                Assert.False(vm.ConversationList.ActiveLabels.IsOrganizationScoped);

                // Switch to Omnichannel -> ActiveLabels switches to organization-shared labels.
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Assert.Same(vm.ConversationList.OmnichannelLabels, vm.ConversationList.ActiveLabels);
                Assert.True(vm.ConversationList.ActiveLabels.IsOrganizationScoped);
                Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries, e => e is Nx.UI.ViewModels.Workspace.Timeline.Rows.GroupWelcomeEntryViewModel);
                Assert.Contains(vm.ConversationList.OmnichannelLabels.Items, l => l.Name == "VIP");
                Assert.DoesNotContain(vm.ConversationList.OmnichannelLabels.Items, l => l.Name == "Communicate");

                // Select Anh Tuan Kiet and toggle "VIP" via QuickRoomLabels (header label picker).
                ConversationListItemViewModel fbConv = vm.ConversationList.Conversations.First(c => c.ChannelBadgeText == "M");
                await vm.SelectRoomAsync(fbConv.RoomId).ConfigureAwait(true);
                int initialAssigned = vm.Room.QuickLabels.Items.Count(q => q.IsAssigned);

                QuickLabelAssignmentItemViewModel vipToggle = vm.Room.QuickLabels.Items.First(q => q.Name == "VIP");
                Assert.False(vipToggle.IsAssigned);
                await vipToggle.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

                // Verify QuickRoomLabels, OmnichannelLabels, and sidebar list row all synced.
                Assert.Equal(initialAssigned + 1, vm.Room.QuickLabels.Items.Count(q => q.IsAssigned));
                Assert.True(vm.Room.QuickLabels.Items.First(q => q.Name == "VIP").IsAssigned);
                Assert.Contains(fbConv.RoomId, vm.ConversationList.OmnichannelLabels.Items.First(l => l.Name == "VIP").RoomIds);

                // Create a brand new organization label via ActiveLabels -> immediately appears in QuickRoomLabels.
                vm.ConversationList.ActiveLabels.StartCreateLabelCommand.Execute(null);
                vm.ConversationList.ActiveLabels.DraftName = "Enterprise Plus";
                await vm.ConversationList.ActiveLabels.SaveLabelCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Contains(vm.Room.QuickLabels.Items, q => q.Name == "Enterprise Plus");

                // Filtering by VIP shows both Omnichannel customers.
                vm.ConversationList.OmnichannelLabels.Items.First(l => l.Name == "VIP").IsFilterChecked = true;
                Assert.True(vm.ConversationList.ActiveLabels.HasActiveFilter);
                Assert.Equal(2, vm.ConversationList.Conversations.Count);
            }
        }
    }

    [Fact]
    public async Task OmnichannelConversationChanged_NewRoom_AppearsInOmnichannelSection()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession inner = new(time);
        await using (inner.ConfigureAwait(true))
        {
            IWorkspaceSession session = TestSessions.Substitute();
            _ = session.Account.Returns(inner.Account);
            _ = session.LoadRoomsAsync(Arg.Any<System.Threading.CancellationToken>())
                .Returns(await inner.LoadRoomsAsync().ConfigureAwait(true));
            _ = session.Contacts.LoadContactsAsync(Arg.Any<System.Threading.CancellationToken>())
                .Returns(await inner.Contacts.LoadContactsAsync().ConfigureAwait(true));

            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                int before = vm.ConversationList.Conversations.Count;

                ConversationRoomItem fresh = new()
                {
                    RoomId = Guid.NewGuid(),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    Title = "Khách mới",
                    LastSeq = 1,
                    UnreadCount = 1,
                    LastActivityAtUtc = time.GetUtcNow(),
                };
                session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(fresh);

                Assert.Equal(before + 1, vm.ConversationList.Conversations.Count);
                Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == fresh.RoomId);
            }
        }
    }
}
