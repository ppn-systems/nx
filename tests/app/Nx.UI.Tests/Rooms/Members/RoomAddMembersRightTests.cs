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
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms.Members;

/// <summary>
/// Who is offered "add members", at every way to the dialog, and what a group of an organization unit says and locks
/// instead. The rule is the server's <c>RoomAuthorizer.CanAddMembers</c>, with closed and oversee.
/// </summary>
[Collection("Headless")]
public sealed class RoomAddMembersRightTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");

    [Theory]
    [InlineData("owner with the permission", true)]
    [InlineData("moderator with the permission", true)]
    [InlineData("owner without the permission", false)]
    [InlineData("moderator without the permission", false)]
    [InlineData("member", false)]
    [InlineData("administrator, public channel", true)]
    [InlineData("administrator, private channel", false)]
    [InlineData("unit group", false)]
    [InlineData("closed", false)]
    public Task TheEntries_AndTheCommand_FollowTheServersRule(string who, bool may)
        => RunAsync(1320, 840, async scene =>
        {
            switch (who)
            {
                case "moderator with the permission":
                    scene.Change(r => r with { MyRole = RoomMemberRole.Moderator });
                    break;
                case "owner without the permission":
                    scene.Session.SetCanManageRoomMembers(false);
                    break;
                case "moderator without the permission":
                    scene.Change(r => r with { MyRole = RoomMemberRole.Moderator });
                    scene.Session.SetCanManageRoomMembers(false);
                    break;
                case "member":
                    scene.Change(r => r with { MyRole = RoomMemberRole.Member });
                    break;
                case "administrator, public channel":
                    scene.Session.SetOrganizationAdmin(true);
                    scene.Session.SetCanManageRoomMembers(false);
                    scene.Change(r => r with { Kind = ConversationKind.PublicChannel, MyRole = RoomMemberRole.Member });
                    break;
                case "administrator, private channel":
                    scene.Session.SetOrganizationAdmin(true);
                    scene.Change(r => r with { MyRole = RoomMemberRole.Member });
                    break;
                case "unit group":
                    scene.Session.SetOrganizationAdmin(true);
                    scene.Change(r => r with { Kind = ConversationKind.PublicChannel, ManagedUnitKind = OrganizationUnitKind.Class });
                    break;
                case "closed":
                    scene.Change(r => r with { IsClosed = true });
                    break;
                default:
                    break;
            }

            await scene.OpenRoomAsync().ConfigureAwait(true);
            Assert.Equal(may, scene.Vm.Room.CanAddMembers);

            // The header, the quick actions and the welcome card; the members pane is a page of the drawer.
            Assert.Equal(may ? 2 : 0, scene.AddButtons());
            Assert.Equal(may, scene.InviteLink());
            scene.Vm.Room.DetailsDrawer.OpenMembersCommand.Execute(null);
            Pump();
            Assert.Equal(may ? 2 : 0, scene.AddButtons());
            Assert.Equal(who == "unit group", scene.Shows(scene.Vm.L.ManagedRoomMembersNotice));

            await scene.Vm.Room.AddMembersDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(may, scene.Vm.Room.AddMembersDialog.IsOpen);
        });

    [Fact]
    public async Task AnOverseenRoom_OffersNothing_EvenToAnOwner()
    {
        ConversationRoomItem owned = EmptyListSession.Chat("Phòng 1", 1) with { Kind = ConversationKind.PrivateChannel, MyRole = RoomMemberRole.Owner };
        EmptyListSession list = new("chat.room.manage_members", PermissionNames.ComplianceOverseeRead);
        list.Served(owned with { IsOverseeReadOnly = true });
        WorkspaceViewModel vm = list.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(owned.RoomId).ConfigureAwait(true);

            Assert.True(vm.Room.IsOverseeReadOnly);
            Assert.False(vm.Room.CanAddMembers);
            await vm.Room.AddMembersDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(vm.Room.AddMembersDialog.IsOpen);
            // Only oversee stands in the way.
            Assert.True(vm.Room.MayAddMembers(owned));
        }
    }

    [Fact]
    public async Task AnotherRoomOpened_HasItsOwnRights_WhileItsMembersAreStillLoading()
    {
        ConversationRoomItem owned = EmptyListSession.Chat("Phòng 1", 1) with { MyRole = RoomMemberRole.Owner };
        ConversationRoomItem unit = EmptyListSession.Chat("Lớp 7C", 2) with { MyRole = RoomMemberRole.Owner, ManagedUnitKind = OrganizationUnitKind.Class };
        EmptyListSession list = new("chat.room.manage_members");
        list.Served(owned, unit);
        TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new();
        _ = list.Session.LoadMembersAsync(unit.RoomId, Arg.Any<CancellationToken>()).Returns(members.Task);
        WorkspaceViewModel vm = list.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(owned.RoomId).ConfigureAwait(true);
            Assert.True(vm.Room.CanAddMembers);
            Assert.False(vm.Room.IsManagedRoom);

            Task opening = vm.SelectRoomAsync(unit.RoomId);

            Assert.False(opening.IsCompleted);
            Assert.False(vm.Room.CanAddMembers);
            Assert.True(vm.Room.IsManagedRoom);
            members.SetResult([]);
            await opening.ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OrganizationUnitKind.None, true)]
    [InlineData(OrganizationUnitKind.Class, false)]
    public async Task ARoomOpenedFromTheCacheAlone_HasItsRights(OrganizationUnitKind unit, bool may)
    {
        ConversationRoomItem room = EmptyListSession.Chat("Phòng 1", 1) with { MyRole = RoomMemberRole.Owner, ManagedUnitKind = unit };
        EmptyListSession list = new("chat.room.manage_members");
        list.Stored(room);
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> server = list.Holds();
        WorkspaceViewModel vm = list.Create();
        await using (vm.ConfigureAwait(true))
        {
            Task loading = vm.InitializeAsync();

            Assert.False(loading.IsCompleted);
            Assert.Equal(room.RoomId, vm.Room.ActiveRoomId);
            Assert.Equal(may, vm.Room.CanAddMembers);
            Assert.Equal(!may, vm.Room.IsManagedRoom);
            server.SetResult([room]);
            await loading.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task APermissionLost_WhileTheOpenedRoomStillLoads_TakesTheInviteLinkAway()
    {
        ConversationRoomItem first = EmptyListSession.Chat("Phòng 1", 1) with { MyRole = RoomMemberRole.Owner };
        ConversationRoomItem second = EmptyListSession.Chat("Phòng 2", 2) with { MyRole = RoomMemberRole.Owner };
        EmptyListSession list = new("chat.room.manage_members");
        list.Served(first, second);
        TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new();
        WorkspaceViewModel vm = list.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(second.RoomId).ConfigureAwait(true);
            await vm.SelectRoomAsync(first.RoomId).ConfigureAwait(true);
            _ = list.Session.LoadMembersAsync(second.RoomId, Arg.Any<CancellationToken>()).Returns(members.Task);
            Task opening = vm.SelectRoomAsync(second.RoomId);
            Assert.False(opening.IsCompleted);
            Assert.NotNull(vm.MessageTimeline.TimelineEntries.OfType<GroupWelcomeEntryViewModel>().Single().InviteCommand);

            ServerAccountDescriptor account = list.Session.Account with { EffectivePermissions = new HashSet<string>() };
            _ = list.Session.Account.Returns(account);
            list.Session.OrganizationProfile.OrganizationProfileChanged += Raise.Event<Action>();

            Assert.False(vm.Room.CanAddMembers);
            Assert.Null(vm.MessageTimeline.TimelineEntries.OfType<GroupWelcomeEntryViewModel>().Single().InviteCommand);
            members.SetResult([]);
            await opening.ConfigureAwait(true);
        }
    }

    [Fact]
    public Task AnotherRoomOpened_ClosesTheDialogOfTheRoomLeft()
        => RunAsync(1320, 840, async scene =>
        {
            Guid other = Guid.Parse("01930000-0000-7000-8000-000000001004");
            scene.Session.ChangeRoomElsewhere(other, r => r with { MyRole = RoomMemberRole.Owner });
            await scene.OpenRoomAsync().ConfigureAwait(true);
            await scene.Vm.Room.AddMembersDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(scene.Vm.Room.AddMembersDialog.IsOpen);

            await scene.Vm.SelectRoomAsync(other).ConfigureAwait(true);

            Assert.True(scene.Vm.Room.CanAddMembers);
            Assert.False(scene.Vm.Room.AddMembersDialog.IsOpen);
        });

    [Theory]
    [InlineData("role")]
    [InlineData("permission")]
    [InlineData("organization role")]
    [InlineData("closed")]
    public Task TheRightLost_ClosesTheDialog_AndTheWelcomeCardFollows(string how)
        => RunAsync(1320, 840, async scene =>
        {
            if (how == "organization role")
            {
                scene.Session.SetOrganizationAdmin(true);
                scene.Change(r => r with { Kind = ConversationKind.PublicChannel, MyRole = RoomMemberRole.Member });
            }

            await scene.OpenRoomAsync().ConfigureAwait(true);
            Assert.True(scene.InviteLink());
            await scene.Vm.Room.AddMembersDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(scene.Vm.Room.AddMembersDialog.IsOpen);

            Set(scene, how, false);
            Pump();

            Assert.False(scene.Vm.Room.AddMembersDialog.IsOpen);
            Assert.False(scene.InviteLink());
            Assert.Equal(0, scene.AddButtons());

            Set(scene, how, true);
            Pump();

            Assert.True(scene.InviteLink());
            Assert.Equal(2, scene.AddButtons());

            static void Set(Scene scene, string how, bool may)
            {
                switch (how)
                {
                    case "role":
                        scene.Change(r => r with { MyRole = may ? RoomMemberRole.Owner : RoomMemberRole.Member });
                        break;
                    case "permission":
                        scene.Session.SetCanManageRoomMembers(may);
                        break;
                    case "organization role":
                        scene.Session.SetOrganizationAdmin(may);
                        break;
                    case "closed":
                    default:
                        scene.Change(r => r with { IsClosed = !may });
                        break;
                }
            }
        });

    [Theory]
    [InlineData(OrganizationUnitKind.None, true)]
    [InlineData(OrganizationUnitKind.Team, false)]
    public Task AUnitGroup_OffersNoRemovalAndNoRoleChange(OrganizationUnitKind unit, bool offered)
        => RunAsync(1320, 840, async scene =>
        {
            scene.Change(r => r with { ManagedUnitKind = unit });
            await scene.OpenRoomAsync().ConfigureAwait(true);

            List<RoomMemberEntryViewModel> others = [.. scene.Vm.Room.RoomMembers.Entries.Where(e => e.MemberId != scene.Session.Account.MemberId)];
            Assert.NotEmpty(others);
            Assert.All(others, e => Assert.Equal(offered, e.CanManageTarget));
            Assert.All(others, e => Assert.Equal(offered, e.CanPromoteToAdmin || e.CanDemoteToMember));
        });

    [Theory]
    [InlineData(1320, 840)]
    [InlineData(390, 844)]
    public Task AUnitGroup_LocksItsName_AndStillSavesItsTopic(int width, int height)
        => RunAsync(width, height, async scene =>
        {
            scene.Change(r => r with { ManagedUnitKind = OrganizationUnitKind.Class, Title = "Lớp 7C" });
            await scene.OpenRoomAsync().ConfigureAwait(true);
            EditRoomProfileDialogViewModel edit = scene.Vm.Room.EditRoomProfileDialog;

            await scene.Vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            TextBox name = scene.Named<TextBox>("GroupNameBox");
            Assert.True(name.IsReadOnly);
            Assert.Contains("locked", name.Classes);
            Assert.Equal(scene.Vm.L.ManagedRoomNameNotice, Avalonia.Automation.AutomationProperties.GetHelpText(name));
            Assert.True(scene.Named<TextBlock>("GroupNameLockedLine").IsEffectivelyVisible);

            edit.Topic = "Chủ đề một";
            await edit.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.False(edit.IsOpen);
            Assert.Equal(("Lớp 7C", "Chủ đề một"), await scene.NameAndTopicAsync().ConfigureAwait(true));

            // Renamed in the portal while the dialog is open: it shows the new name and sends exactly it.
            await scene.Vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            edit.Topic = "Chủ đề hai";
            scene.Change(r => r with { Title = "Lớp 8C" });
            Pump();
            Assert.Equal("Lớp 8C", edit.Name);
            edit.Name = "Tên gõ vào";
            await edit.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(("Lớp 8C", "Chủ đề hai"), await scene.NameAndTopicAsync().ConfigureAwait(true));
        });

    [Fact]
    public Task AnOrdinaryGroup_KeepsItsNameEditable()
        => RunAsync(1320, 840, async scene =>
        {
            await scene.OpenRoomAsync().ConfigureAwait(true);
            await scene.Vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Assert.False(scene.Named<TextBox>("GroupNameBox").IsReadOnly);
            Assert.False(scene.Named<TextBlock>("GroupNameLockedLine").IsEffectivelyVisible);
        });

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(int width, int height, Func<Scene, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        await body(new Scene(view, shell)).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(AppShellView view, AppShellViewModel shell)
    {
        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        public FakeWorkspaceSession Session => (FakeWorkspaceSession)this.Vm.Session;

        public void Change(Func<ConversationRoomItem, ConversationRoomItem> change)
        {
            this.Session.ChangeRoomElsewhere(s_room, change);
            Pump();
        }

        public async Task OpenRoomAsync()
        {
            await this.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            Pump();
            if (this.Vm.Navigation.IsCompactLayout || !this.Vm.Navigation.IsDetailsPaneOpen)
            {
                this.Vm.ToggleDetailsPaneCommand.Execute(null);
            }

            Pump();
        }

        public int AddButtons()
            => view.GetVisualDescendants().OfType<Button>()
                .Count(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, this.Vm.Room.AddMembersDialog.OpenCommand));

        public bool InviteLink()
        {
            GroupWelcomeEntryViewModel card = this.Vm.MessageTimeline.TimelineEntries.OfType<GroupWelcomeEntryViewModel>().Single();
            bool shown = view.GetVisualDescendants().OfType<Button>()
                .Any(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, card));
            Assert.Equal(card.InviteCommand is not null, shown);
            return shown;
        }

        public bool Shows(string text)
            => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

        public T Named<T>(string name)
            where T : Control
            => view.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        public async Task<(string, string)> NameAndTopicAsync()
        {
            ConversationRoomItem room = (await this.Session.LoadRoomsAsync().ConfigureAwait(true)).Single(r => r.RoomId == s_room);
            return (room.Title, room.Topic);
        }
    }
}
