// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[Collection("Headless")]
public sealed class OmnichannelDetailsAndToolbarTests
{
    [Fact]
    public async Task Omnichannel_MultiAssigneeAddRemoveAndUnassignAll_PersistAcrossSession()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.True(vm.Room.IsGroupOrChannel);
                _ = Assert.IsType<Nx.UI.ViewModels.Workspace.Timeline.GroupWelcomeEntryViewModel>(vm.MessageTimeline.TimelineEntries[0]);

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                Assert.True(vm.Room.IsOmnichannelRoom);
                Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries, e => e is Nx.UI.ViewModels.Workspace.Timeline.GroupWelcomeEntryViewModel);
                Assert.True(vm.Room.DetailsDrawer.IsAssigneeExpanded);
                Assert.True(vm.Room.DetailsDrawer.IsCustomerChannelsExpanded);
                vm.Room.DetailsDrawer.ToggleAssigneeCommand.Execute(null);
                Assert.False(vm.Room.DetailsDrawer.IsAssigneeExpanded);
                vm.Room.DetailsDrawer.ToggleAssigneeCommand.Execute(null);
                Assert.True(vm.Room.DetailsDrawer.IsAssigneeExpanded);
                await vm.CustomerInfo.OmnichannelAssignment.OpenPickerCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.CustomerInfo.OmnichannelAssignment.Candidates.Count >= 4);

                // First conversation (Zalo) starts with 2 co-assignees.
                Assert.Equal(2, vm.CustomerInfo.OmnichannelAssignment.AssignedAgents.Count);
                Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);

                // Select Anh Tuan Kiet (initially assigned to 1 colleague) -> claim adds self as 2nd co-assignee.
                ConversationListItemViewModel fbConv = vm.ConversationList.Conversations.First(c => c.ChannelBadgeText == "M");
                await vm.SelectRoomAsync(fbConv.RoomId).ConfigureAwait(true);
                _ = Assert.Single(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents);
                Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);

                await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(2, vm.CustomerInfo.OmnichannelAssignment.AssignedAgents.Count);
                Assert.Contains(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents, a => a.MemberId == session.Account.MemberId);
                Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);

                // Toggle a 3rd colleague from multi-select picker.
                await vm.CustomerInfo.OmnichannelAssignment.OpenPickerCommand.ExecuteAsync(null).ConfigureAwait(true);
                OmnichannelAssigneeOptionViewModel thirdCandidate = vm.CustomerInfo.OmnichannelAssignment.Candidates.First(c => !c.IsSelected);
                await thirdCandidate.SelectCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(3, vm.CustomerInfo.OmnichannelAssignment.AssignedAgents.Count);

                // Remove one individual assignee via X button.
                Guid removedId = vm.CustomerInfo.OmnichannelAssignment.AssignedAgents[0].MemberId;
                await vm.CustomerInfo.OmnichannelAssignment.AssignedAgents[0].RemoveCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(2, vm.CustomerInfo.OmnichannelAssignment.AssignedAgents.Count);
                Assert.DoesNotContain(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents, a => a.MemberId == removedId);

                // Unassign all.
                await vm.CustomerInfo.OmnichannelAssignment.UnassignAllCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Empty(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents);
                Assert.False(vm.CustomerInfo.OmnichannelAssignment.HasAssignee);

                // Verify persistence in session catalog.
                IReadOnlyList<ConversationRoomItem> reloaded = await session.LoadRoomsAsync().ConfigureAwait(true);
                ConversationRoomItem savedRoom = reloaded.First(r => r.RoomId == fbConv.RoomId);
                Assert.Empty(savedRoom.AssigneeMemberIds);
                Assert.Equal(string.Empty, savedRoom.AssigneeName);
            }
        }
    }

    [Fact]
    public async Task Omnichannel_OrganizationLabels_AreSeparateFromPersonalLabels_AndStaySynchronized()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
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
    public async Task Omnichannel_CopyAndEditCustomerInfo_UpdateStateAndClipboard()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        InMemoryClipboardService clipboard = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(
                session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                new InMemoryFilePickerService(),
                time,
                clipboardTextWriter: text => clipboard.SetTextAsync(text));
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.True(vm.Room.IsGroupOrChannel);
                _ = Assert.IsType<Nx.UI.ViewModels.Workspace.Timeline.GroupWelcomeEntryViewModel>(vm.MessageTimeline.TimelineEntries[0]);

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                await vm.CustomerInfo.CopyCustomerHandleCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.CustomerInfo.IsCustomerHandleCopied);
                Assert.Equal(vm.CustomerInfo.DetailsCustomerHandle, clipboard.ClipboardText);

                vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                Assert.True(vm.CustomerInfo.IsEditingCustomerInfo);
                vm.CustomerInfo.EditCustomerNameInput = "Minh Tam Co.";
                vm.CustomerInfo.EditCustomerHandleInput = "Zalo: 0909 111 222";
                await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.False(vm.CustomerInfo.IsEditingCustomerInfo);
                Assert.Equal("Minh Tam Co.", vm.Room.ActiveRoomTitle);
                Assert.Equal("Zalo: 0909 111 222", vm.CustomerInfo.DetailsCustomerHandle);
            }
        }
    }

    [Fact]
    public async Task Omnichannel_QuickReplySearchAndCrud_UpdatesToolbarFlyoutAndComposerAutocomplete()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.True(vm.Room.IsGroupOrChannel);
                _ = Assert.IsType<Nx.UI.ViewModels.Workspace.Timeline.GroupWelcomeEntryViewModel>(vm.MessageTimeline.TimelineEntries[0]);

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                int originalCount = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count;
                vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
                Assert.True(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);

                vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "lichhen";
                vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "Appointment";
                vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "We confirmed your demo slot at 14:00.";
                await vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.False(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
                Assert.Equal(originalCount + 1, vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count);

                // Search filter inside toolbar flyout.
                vm.MessageComposer.QuickReplyLibrary.QuickReplySearchQuery = "lichhen";
                _ = Assert.Single(vm.MessageComposer.QuickReplyLibrary.FilteredQuickReplyEntries);
                Assert.True(vm.MessageComposer.QuickReplyLibrary.HasFilteredQuickReplies);
                vm.MessageComposer.QuickReplyLibrary.QuickReplySearchQuery = string.Empty;

                // Slash autocomplete picks up the new quick reply immediately.
                vm.MessageComposer.ComposerText = "/lich";
                Assert.True(vm.MessageComposer.Autocomplete.HasSuggestions);
                Assert.Contains(vm.MessageComposer.Autocomplete.Suggestions, s => string.Equals(s.TriggerToken, "/lichhen", StringComparison.Ordinal));

                // Edit and insert into composer.
                QuickReplyEntryViewModel added = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.First(q => q.Shortcut == "/lichhen");
                added.EditCommand.Execute(null);
                Assert.True(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
                vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "Updated demo slot at 15:30.";
                await vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

                QuickReplyEntryViewModel edited = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.First(q => q.Shortcut == "/lichhen");
                edited.InsertCommand.Execute(null);
                Assert.Equal("Updated demo slot at 15:30.", vm.MessageComposer.ComposerText);

                // Delete template.
                await edited.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(originalCount, vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count);
            }
        }
    }

    [Fact]
    public async Task Omnichannel_CompactSvgToolbarAndDetailsDrawer_RenderCleanlyInBothModes()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;

        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: false,
                    clipboardService: new InMemoryClipboardService());

                await using (shell.ConfigureAwait(true))
                {
                    ShowcaseWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                        Window window = new()
                        {
                            Width = 1440,
                            Height = 900,
                            RequestedThemeVariant = ThemeVariant.Dark,
                            Content = new AppShellView { DataContext = shell },
                        };

                        try
                        {
                            window.Show();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            using WriteableBitmap? replyFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(replyFrame);

                            shell.ActiveWorkspace.MessageComposer.SetInternalNoteModeCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

                            using WriteableBitmap? noteFrame = window.CaptureRenderedFrame();
                            Assert.NotNull(noteFrame);
                            Assert.True(shell.ActiveWorkspace.MessageComposer.IsInternalNoteMode);

                            shell.ActiveWorkspace.ConversationList.ActiveLabels.OpenManageModalCommand.Execute(null);
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                            Assert.True(shell.ActiveWorkspace.ConversationList.OmnichannelLabels.IsModalOpen);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            default).ConfigureAwait(true);
    }

    [Fact]
    public async Task OmnichannelConversationChanged_NewRoom_AppearsInOmnichannelSection()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession inner = new(time);
        await using (inner.ConfigureAwait(true))
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(inner.Account);
            _ = session.LoadRoomsAsync(Arg.Any<System.Threading.CancellationToken>())
                .Returns(await inner.LoadRoomsAsync().ConfigureAwait(true));
            _ = session.LoadContactsAsync(Arg.Any<System.Threading.CancellationToken>())
                .Returns(await inner.LoadContactsAsync().ConfigureAwait(true));

            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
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
                session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(fresh);

                Assert.Equal(before + 1, vm.ConversationList.Conversations.Count);
                Assert.Contains(vm.ConversationList.Conversations, c => c.RoomId == fresh.RoomId);
            }
        }
    }
}
