// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CustomerTaskDueShellTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero));
    private readonly DesktopAccount _account = new("scope-care", Guid.Parse("01930000-0000-7000-8000-000000000001"));
    private readonly FakeDesktopNotifier _notifier = new();
    private readonly FakeCustomerCareClient _care = new();
    private readonly INotificationSoundPlayer _sound = Substitute.For<INotificationSoundPlayer>();

    [Theory]
    [InlineData(false, true, false, 1, false)]
    [InlineData(false, true, true, 1, false)]
    [InlineData(false, false, false, 0, false)]
    [InlineData(true, true, false, 0, true)]
    [InlineData(true, true, true, 0, false)]
    [InlineData(true, false, false, 0, false)]
    public async Task ADueTask_IsToldUnderTheRulesOfMessages(bool inFront, bool enabled, bool locked, int notifications, bool toast)
    {
        ConversationRoomItem room = _account.AddRoom("Chị Lan", customer: true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.Settings.EnableNotifications = enabled;
            shell.IsWorkspaceLocked = locked;
            shell.SetAppInFront(inFront);

            _care.PushDue(this.DueTask(room));

            Assert.Equal(notifications, _notifier.Created.Count);
            Assert.Equal(toast, shell.Toast.IsVisible);
            if (notifications > 0)
            {
                Assert.Equal(("Chị Lan", "Đến hạn công việc · Gọi"), Assert.Single(Assert.Single(_notifier.Created).Shown));
            }

            if (toast)
            {
                Assert.Contains("Chị Lan", shell.Toast.Subtitle, StringComparison.Ordinal);
                _sound.Received(1).PlayNotificationSound();
            }
        }
    }

    [Fact]
    public async Task AClickOnTheNotification_OpensTheCustomer()
    {
        ConversationRoomItem room = _account.AddRoom("Chị Lan", customer: true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            _care.PushDue(this.DueTask(room));

            _notifier.Click(Assert.Single(_notifier.Created));

            Assert.Equal(room.RoomId, shell.ActiveWorkspace!.Room.ActiveRoomId);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADueTask_HasANotificationOfItsOwnBesideAMessageAndAReminder(bool isReminder)
    {
        ConversationRoomItem room = _account.AddRoom("Chị Lan", customer: true);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            _account.Receive(room, _time.GetUtcNow(), isDueReminder: isReminder);

            _care.PushDue(this.DueTask(room));

            Assert.Equal(2, _notifier.Created.Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADueTaskOfAConversationOutsideThePage_OpensIt(bool fromTheOperatingSystem)
    {
        ConversationRoomItem old = OutsideThePage();
        this.Answers(old.RoomId, OpStatus.Ok, old);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(!fromTheOperatingSystem);
            _care.PushDue(this.DueTask(old));
            shell.Settings.OpenAt(SettingsSection.General);
            shell.ActiveWorkspace!.MessageTimeline.PhotoViewer.IsOpen = true;

            await this.TapAsync(shell, fromTheOperatingSystem).ConfigureAwait(true);

            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            Assert.False(shell.Settings.IsOpen);
            Assert.False(workspace.MessageTimeline.PhotoViewer.IsOpen);
            Assert.Equal(WorkspaceSection.Omnichannel, workspace.Navigation.ActiveSection);
            Assert.Equal(old.RoomId, workspace.Room.ActiveRoomId);
            Assert.Contains(workspace.ConversationList.Conversations, c => c.RoomId == old.RoomId);
            Assert.False(workspace.ActionBanner.HasText);
        }
    }

    [Theory]
    [InlineData(false, OpStatus.NotFound, "Không còn mở được cuộc trò chuyện này.")]
    [InlineData(true, OpStatus.NotFound, "Không còn mở được cuộc trò chuyện này.")]
    [InlineData(true, OpStatus.Forbidden, "Không còn mở được cuộc trò chuyện này.")]
    [InlineData(false, OpStatus.Unavailable, "Chưa mở được cuộc trò chuyện. Hãy kiểm tra kết nối.")]
    [InlineData(true, OpStatus.Unavailable, "Chưa mở được cuộc trò chuyện. Hãy kiểm tra kết nối.")]
    public async Task ADueTaskOfAConversationThatCannotBeHad_SaysSo_AndOpensNothing(bool fromTheOperatingSystem, OpStatus status, string said)
    {
        ConversationRoomItem gone = OutsideThePage();
        this.Answers(gone.RoomId, status, null);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(!fromTheOperatingSystem);
            _care.PushDue(this.DueTask(gone));

            await this.TapAsync(shell, fromTheOperatingSystem).ConfigureAwait(true);

            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            Assert.Equal(said, workspace.ActionBanner.Text);
            Assert.Equal(Guid.Empty, workspace.Room.ActiveRoomId);
            Assert.DoesNotContain(workspace.ConversationList.Conversations, c => c.RoomId == gone.RoomId);
        }
    }

    [Fact]
    public async Task AnAnswerThatComesAfterTheMemberOpenedAnotherRoom_LeavesThatRoomOpen()
    {
        ConversationRoomItem open = _account.AddRoom("Anh Minh", customer: true);
        ConversationRoomItem old = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _account.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(old.RoomId, Arg.Any<CancellationToken>()).Returns(answer.Task);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            Task opening = shell.OpenPushTargetAsync(new ConversationPushTarget(_account.Session.Account.OrganizationId, old.RoomId));
            Assert.Equal(WorkspaceSection.Omnichannel, workspace.Navigation.ActiveSection);
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);
            answer.SetResult((OpStatus.Ok, old));
            await opening.ConfigureAwait(true);

            Assert.Equal(open.RoomId, workspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task AnAnswerThatComesAfterTheAccountIsGone_OpensAndSaysNothing()
    {
        ConversationRoomItem old = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _account.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(old.RoomId, Arg.Any<CancellationToken>()).Returns(answer.Task);
        AppShellViewModel shell = this.CreateShell();
        Task opening;
        WorkspaceViewModel workspace;
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            workspace = shell.ActiveWorkspace!;
            opening = shell.OpenPushTargetAsync(new ConversationPushTarget(_account.Session.Account.OrganizationId, old.RoomId));
        }

        answer.SetResult((OpStatus.NotFound, null));
        await opening.ConfigureAwait(true);

        Assert.False(workspace.ActionBanner.HasText);
        Assert.Equal(Guid.Empty, workspace.Room.ActiveRoomId);
    }

    [Fact]
    public async Task OfTwoConversationsAskedFor_OnlyTheNewestIsOpened_AndTheOlderSaysNothing()
    {
        ConversationRoomItem first = OutsideThePage();
        ConversationRoomItem second = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> firstAnswer = this.Holds(first);
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> secondAnswer = this.Holds(second);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            Task older = this.TapToastAsync(shell, first);
            Task newer = this.TapToastAsync(shell, second);
            firstAnswer.SetResult((OpStatus.NotFound, null));
            await older.ConfigureAwait(true);
            Assert.False(workspace.ActionBanner.HasText);
            secondAnswer.SetResult((OpStatus.Ok, second));
            await newer.ConfigureAwait(true);

            Assert.Equal(second.RoomId, workspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task AnAnswerThatComesAfterTheMemberChangedSection_IsDropped()
    {
        ConversationRoomItem old = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = this.Holds(old);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            Task opening = shell.OpenPushTargetAsync(new ConversationPushTarget(_account.Session.Account.OrganizationId, old.RoomId));
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            answer.SetResult((OpStatus.Ok, old));
            await opening.ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.Contacts, workspace.Navigation.ActiveSection);
            Assert.Equal(Guid.Empty, workspace.Room.ActiveRoomId);
        }
    }

    [Fact]
    public async Task AnAnswerThatComesAfterThePhoneWentBackToTheList_IsDropped()
    {
        ConversationRoomItem open = _account.AddRoom("Anh Minh", customer: true);
        ConversationRoomItem old = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = this.Holds(old);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            workspace.SetCompactLayout(true);
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);

            Task opening = this.TapToastAsync(shell, old);
            workspace.BackToConversationListCommand.Execute(null);
            answer.SetResult((OpStatus.Ok, old));
            await opening.ConfigureAwait(true);

            Assert.Equal(open.RoomId, workspace.Room.ActiveRoomId);
            Assert.False(workspace.Navigation.IsMobileConversationOpen);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerThatComesAfterALaterTapOnTheOpenRoom_IsDropped(bool fromTheList)
    {
        ConversationRoomItem open = _account.AddRoom("Anh Minh", customer: true);
        ConversationRoomItem old = OutsideThePage();
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = this.Holds(old);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await workspace.SelectRoomAsync(open.RoomId).ConfigureAwait(true);

            Task opening = this.TapToastAsync(shell, old);
            if (fromTheList)
            {
                // The row is picked again: the selection is let go first, as when the list is shown anew.
                workspace.ConversationList.SelectedConversation = null;
                workspace.ConversationList.SelectedConversation = workspace.ConversationList.Conversations.Single(c => c.RoomId == open.RoomId);
            }
            else
            {
                await shell.OpenPushTargetAsync(new ConversationPushTarget(_account.Session.Account.OrganizationId, open.RoomId)).ConfigureAwait(true);
            }

            answer.SetResult((OpStatus.Ok, old));
            await opening.ConfigureAwait(true);

            Assert.Equal(open.RoomId, workspace.Room.ActiveRoomId);
        }
    }

    // A customer added by hand has no conversation: the notification and the toast open their record.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADueTaskOfACustomerWithoutAConversation_OpensTheirRecord(bool fromTheOperatingSystem)
    {
        AppShellViewModel shell = this.CreateCareShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(!fromTheOperatingSystem);
            CustomerTask task = this.DueTaskByHand();
            _care.Names[task.ContactId] = "Chị Mai";
            _care.PushDue(task);
            shell.Settings.OpenAt(SettingsSection.General);

            await this.TapAsync(shell, fromTheOperatingSystem).ConfigureAwait(true);

            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            Assert.False(shell.Settings.IsOpen);
            Assert.True(workspace.Navigation.IsCrmSection);
            Assert.Equal((task.ContactId, false), (workspace.Customers.Record.ContactId, workspace.Customers.Record.HasConversation));
            Assert.Equal("Chị Mai", workspace.Customers.Record.Name);
        }
    }

    [Theory]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.Unavailable)]
    public async Task ATapForACustomerTheMemberCannotHave_OpensTheCustomers_AndSaysNothingAboutThem(OpStatus status)
    {
        AppShellViewModel shell = this.CreateCareShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            _care.LoadStatus = status;

            await shell.OpenPushTargetAsync(new CustomerPushTarget(_account.Session.Account.OrganizationId, Guid.CreateVersion7())).ConfigureAwait(true);

            WorkspaceViewModel workspace = shell.ActiveWorkspace!;
            Assert.True(workspace.Navigation.IsCrmSection);
            Assert.False(workspace.Customers.Record.IsOpen);
            Assert.False(workspace.ActionBanner.HasText);
        }
    }

    [Fact]
    public async Task ATapForACustomer_WithoutTheRightToReadCustomers_LeavesTheAppWhereItIs()
    {
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);

            await shell.OpenPushTargetAsync(new CustomerPushTarget(_account.Session.Account.OrganizationId, Guid.CreateVersion7())).ConfigureAwait(true);

            Assert.False(shell.ActiveWorkspace!.Navigation.IsCrmSection);
        }
    }

    [Fact]
    public async Task EachCustomerWithoutAConversation_HasANotificationOfItsOwn()
    {
        AppShellViewModel shell = this.CreateCareShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(_account.Session).ConfigureAwait(true);
            shell.SetAppInFront(false);
            CustomerTask first = this.DueTaskByHand();
            _care.PushDue(first);
            _care.PushDue(this.DueTaskByHand());

            Assert.Equal(2, _notifier.Created.Count);
            _notifier.Click(_notifier.Created[0]);
            Assert.Equal(first.ContactId, shell.ActiveWorkspace!.Customers.Record.ContactId);
        }
    }

    private AppShellViewModel CreateCareShell()
    {
        _ = _account.Session.OmnichannelPermissions.Returns(FakeWorkspaceData.AllPermissions);
        return this.CreateShell();
    }

    private CustomerTask DueTaskByHand()
    {
        CustomerTask task = new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty, FollowUpKind.Call, "Ghi chú kín", _time.GetUtcNow(), 1, null);
        _care.Tasks.Add(task);
        return task;
    }

    private Task TapToastAsync(AppShellViewModel shell, ConversationRoomItem room)
    {
        _care.PushDue(this.DueTask(room));
        return shell.Toast.OpenCommand.ExecuteAsync(null);
    }

    private TaskCompletionSource<(OpStatus, ConversationRoomItem?)> Holds(ConversationRoomItem room)
    {
        TaskCompletionSource<(OpStatus, ConversationRoomItem?)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _account.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(answer.Task);
        return answer;
    }

    private static ConversationRoomItem OutsideThePage() => new()
    {
        RoomId = Guid.CreateVersion7(),
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        Title = "Chị Hoa",
    };

    private void Answers(Guid roomId, OpStatus status, ConversationRoomItem? room)
        => _account.Session.CustomerConversations.MakeOmnichannelConversationKnownAsync(roomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, room)));

    private async Task TapAsync(AppShellViewModel shell, bool fromTheOperatingSystem)
    {
        if (fromTheOperatingSystem)
        {
            _notifier.Click(Assert.Single(_notifier.Created));
        }
        else
        {
            await shell.Toast.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    private CustomerTask DueTask(ConversationRoomItem room)
        => new(Guid.CreateVersion7(), Guid.CreateVersion7(), room.RoomId, FollowUpKind.Call, "Ghi chú kín", _time.GetUtcNow(), 1, null);

    private AppShellViewModel CreateShell()
    {
        _ = _account.Session.CustomerCareClient.Returns(_care);
        return new(
            new FakeSynchronousUIDispatcher(),
            Substitute.For<IServerConnectionGateway>(),
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            _sound,
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            desktopNotifier: _notifier);
    }
}
