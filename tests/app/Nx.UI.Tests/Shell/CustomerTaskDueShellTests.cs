// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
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
    private readonly INotificationService _sound = Substitute.For<INotificationService>();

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

    private CustomerTask DueTask(ConversationRoomItem room)
        => new(Guid.CreateVersion7(), Guid.CreateVersion7(), room.RoomId, FollowUpKind.Call, "Ghi chú kín", _time.GetUtcNow(), 1, null);

    private AppShellViewModel CreateShell()
    {
        _ = _account.Session.CustomerCareClient.Returns(_care);
        return new(
            new SynchronousUIDispatcher(),
            Substitute.For<IServerConnectionGateway>(),
            new LocalizationService(),
            new InMemoryUserPreferencesStore(),
            new SimulatedStorageUsageService(_time),
            new InMemoryStartupRegistrationService(),
            _sound,
            new InMemoryScreenCaptureService(),
            new InMemoryClipboardService(),
            new InMemoryFilePickerService(),
            _time,
            desktopNotifier: _notifier);
    }
}
