// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Contacts;

public sealed class ContactsAndStrangersTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly SynchronousUIDispatcher _dispatcher = new();
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task ContactsWorkspace_FriendsSortSearch_GroupInvites_StrangersFilterAndPrivacy_WorkEndToEnd()
    {
        ShowcaseWorkspaceSession session = new(_time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, _dispatcher, _loc, new InMemoryFilePickerService(), _time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);

                // 1. Default InternalChat sidebar hides stranger 1-1 rooms behind StrangersSummaryRow.
                Assert.True(vm.ConversationList.ShowStrangersSummaryRow);
                Assert.Equal(1, vm.ConversationList.StrangersSummaryUnreadCount);
                Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.Title == "Vương Bảo");
                Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.Title == "Thảo Hiền");

                // 2. Contacts section: 6 friends grouped alphabetically, 2 incoming requests, 1 group invitation.
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                Assert.True(vm.Navigation.IsContactsSection);
                Assert.Equal(6, vm.Contacts.Friends.TotalFriendsCount);
                Assert.Equal(2, vm.Contacts.Requests.IncomingRequestsCount);
                Assert.Equal(1, vm.Contacts.Requests.OutgoingRequestsCount);
                Assert.Equal(1, vm.Contacts.Requests.GroupInvitationsCount);
                Assert.Equal(3, vm.PendingContactsBadgeCount);
                Assert.Equal("A", vm.Contacts.Friends.FriendGroups[0].Letter);

                vm.Contacts.Friends.ToggleFriendsSortCommand.Execute(null);
                Assert.Equal("T", vm.Contacts.Friends.FriendGroups[0].Letter);

                vm.Contacts.Friends.FriendsSearchQuery = "quoc bao";
                _time.Advance(FriendsListViewModel.FriendsSearchDebounce);
                await vm.Contacts.Friends.FriendsSearchSettled.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                ContactAlphaGroupViewModel singleGroup = Assert.Single(vm.Contacts.Friends.FriendGroups);
                FriendContactItemViewModel foundFriend = Assert.Single(singleGroup.Items);
                Assert.Equal("Trần Quốc Bảo", foundFriend.DisplayName);
                vm.Contacts.Friends.FriendsSearchQuery = string.Empty;

                // 3. Strangers filter pill shows Vương Bảo & Thảo Hiền; accepting Vương Bảo's request promotes him out of Strangers.
                await vm.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.ConversationList.IsStrangersFilterActive);
                Assert.Equal(2, vm.ConversationList.Conversations.Count);
                Assert.Equal("Vương Bảo", vm.Room.ActiveRoomTitle);
                Assert.True(vm.Room.Relationship.ShowStrangerBanner);
                Assert.True(vm.Room.Relationship.IsActivePeerPendingIncoming);

                await vm.Room.Relationship.AcceptStrangerRequestCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(vm.Room.Relationship.ShowStrangerBanner);
                Assert.Equal(7, vm.Contacts.Friends.TotalFriendsCount);
                Assert.Equal(2, vm.PendingContactsBadgeCount);

                await vm.ClearStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(vm.ConversationList.IsStrangersFilterActive);
                Assert.Contains(vm.ConversationList.Conversations, c => c.Title == "Vương Bảo");
                Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.Title == "Thảo Hiền");

                // 4. Blocked stranger message shows localized notice banner.
                await vm.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
                ConversationListItemViewModel thaoHienRow = Assert.Single(vm.ConversationList.Conversations, c => c.Title == "Thảo Hiền");
                await vm.SelectRoomAsync(thaoHienRow.RoomId).ConfigureAwait(true);
                Guid thaoHienPeerId = Guid.Parse("01930000-0000-7000-8000-000000000108");
                session.SetColleagueAllowStrangerMessages(thaoHienPeerId, false);
                vm.MessageComposer.ComposerText = "Xin chào Thảo Hiền";
                await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(_loc.StrangerMessageBlockedNotice, vm.Room.Relationship.StrangerBannerText);

                // 5. Accept pending group invitation adds room to workspace.
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                vm.Contacts.SelectSubTabCommand.Execute(ContactsSubTab.GroupInvitations);
                await vm.Contacts.Requests.GroupInvitations[0].AcceptCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(0, vm.Contacts.Requests.GroupInvitationsCount);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
                Assert.Contains(vm.ConversationList.Conversations, c => c.Title == "Kế hoạch Quý mới");

                // 6. Privacy setting AllowStrangerMessages syncs with workspace session.
                InMemoryUserPreferencesStore prefsStore = new();
                SettingsViewModel settings = new(
                    _loc,
                    prefsStore,
                    new SimulatedStorageUsageService(_time),
                    _time,
                    static () => 0,
                    static () => Task.CompletedTask,
                    new InMemoryStartupRegistrationService());
                settings.PreferencesChanged += p => _ = vm.SetAllowStrangerMessagesPreferenceAsync(p.AllowStrangerMessages);
                settings.AllowStrangerMessages = false;

                UserPreferences saved = await prefsStore.LoadAsync().ConfigureAwait(true);
                Assert.False(saved.AllowStrangerMessages);
                Assert.False(session.AllowStrangerMessages);
            }
        }
    }
}
