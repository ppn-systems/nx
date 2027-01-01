// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Shell.Platform;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Customers.Record;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.CustomerCare;

[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class CustomerCareCardHeadlessTests
{
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e202");
    private static readonly Guid s_otherContact = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_group = Guid.Parse("01930000-0000-7000-8000-00000000e203");
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000e204");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private readonly LocalizationService _loc = new();
    private IWorkspaceSession? _session;
    private IReadOnlyList<ConversationRoomItem> _rooms = [];

    [Fact]
    public Task WithoutADeal_TheCardOffersOneButton_AndOpeningShowsTheSteps() => this.RunAsync(async (vm, view) =>
    {
        Assert.True(view.Button("CareOpenDealButton").IsEffectivelyVisible);
        Assert.True(view.Button("CareAddTaskButton").IsEffectivelyVisible);
        Assert.True(view.Button("CareHistoryButton").IsEffectivelyVisible);
        Assert.False(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Button("CareAddNeedButton").IsEffectivelyVisible);

        view.Press("CareOpenDealButton");

        Assert.Equal($"open {ChannelVmFixture.Contact} {ChannelVmFixture.Room}", this._care.Calls[^1]);
        Assert.Equal(["Bước hiện tại Mới", "Bước Báo giá"], view.StepNames());
        Assert.False(view.Button("CareOpenDealButton").IsEffectivelyVisible);
        Assert.True(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.True(view.Button("CareAddNeedButton").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AStep_MovesAtOnce_AndComesBackWhenTheServerRefuses() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        this._care.Refusal = OpStatus.Forbidden;

        view.Press(view.Steps()[1]);

        Assert.Equal(["Bước Mới", "Bước hiện tại Báo giá"], view.StepNames());

        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Bước hiện tại Mới", "Bước Báo giá"], view.StepNames());
        Assert.Equal(this._loc.Get("CareForbidden"), view.Text("CareNotice"));
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task TheNeed_IsTypedInPlace_TheAmountGroups_AndAStaleSaveKeepsWhatWasTyped() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        view.Box("CareNeedBox").Text = "Khóa học buổi tối";
        view.Box("CareNeedAmountBox").Text = "5000000";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("5.000.000", view.Box("CareNeedAmountBox").Text);
        Assert.Equal(200, view.Box("CareNeedBox").MaxLength);

        this._care.Refusal = OpStatus.Stale;
        this._care.Current = Deal() with { Need = "Của người khác", Version = 4 };
        view.Press("CareSaveNeedButton");

        Assert.Equal("update 1 Khóa học buổi tối 5000000", this._care.Calls[^1]);
        Assert.Equal("Khóa học buổi tối", view.Box("CareNeedBox").Text);
        Assert.Equal(this._loc.Get("CareStale"), view.Text("CareNotice"));

        // The next save goes against the deal the server answered with.
        this._care.Refusal = OpStatus.Ok;
        this._care.Deals[0] = this._care.Current;
        view.Press("CareSaveNeedButton");

        Assert.Equal("update 4 Khóa học buổi tối 5000000", this._care.Calls[^1]);
        Assert.Equal("Khóa học buổi tối", vm.CustomerCare.NeedText);
        Assert.True(view.Button("CareEditNeedButton").IsEffectivelyVisible);
        Assert.False(view.Box("CareNeedBox").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task AnOrder_AsksTheAmountOnly_AndReopensFromTheHistory() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareWonButton");
        Assert.Equal("7.000.000", view.Box("CareWonAmountBox").Text);
        Assert.Equal(this._loc.Get("CareOrderLabel"), AutomationProperties.GetName(view.Box("CareWonAmountBox")));
        Assert.Contains(
            view.View.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == this._loc.Get("CareOrderLabel") && !view.Box("CareWonAmountBox").IsVisualAncestorOf(t));
        view.Box("CareWonAmountBox").Text = "";
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.Button("CareConfirmWonButton").IsEffectivelyEnabled);
        view.Box("CareWonAmountBox").Text = "8000000";
        Dispatcher.UIThread.RunJobs();

        view.Press("CareConfirmWonButton");

        Assert.Equal("win 1 8000000", this._care.Calls[^1]);
        Assert.True(view.Button("CareOpenDealButton").IsEffectivelyVisible);
        view.Press("CareHistoryButton");
        Button reopen = view.Buttons(this._loc.Get("CareReopen")).Single();
        view.Press(reopen);

        Assert.Equal("reopen 2", this._care.Calls[^1]);
        Assert.NotEmpty(view.Steps());
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Amount = 7_000_000 });

    [Fact]
    public Task NotBuying_IsFiveReasons_AndNotNowOpensTheTaskInThirtyDays() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareLostButton");
        Assert.Equal(5, vm.CustomerCare.Reasons.Count);

        view.Press(view.Buttons(this._loc.Get("CareReasonNotNow")).Single());

        Assert.Equal("lose 1 NotNow", this._care.Calls[^1]);
        Assert.True(vm.CustomerCare.TaskForm.IsOpen);
        Assert.Equal(new DateTime(2027, 1, 17), vm.CustomerCare.TaskForm.Own.Date);
        Assert.Equal(TimeSpan.FromHours(9), vm.CustomerCare.TaskForm.Own.Time);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task ATask_TakesOneTapForTheTime_AndFinishingItOffersTheNext() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        CustomerTaskFormView form = view.Form();
        Assert.Equal(["Chiều nay", "Sáng mai", "3 ngày", "Tuần sau"], vm.CustomerCare.TaskForm.Times.Select(static t => t.Label));
        view.Press(view.Buttons("Gặp").Single());
        form.FindControl<TextBox>("CareTaskNoteBox")!.Text = "Mang báo giá";

        view.Press(view.Buttons("Sáng mai").Single());

        Assert.Equal(
            new CustomerTaskDraft(FollowUpKind.Meet, "Mang báo giá", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), Guid.Empty),
            this._care.Draft);
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        Assert.Contains("9:00", view.Text("CareTaskText"), StringComparison.Ordinal);

        view.Press("CareFinishTaskButton");

        Assert.Equal("finish 1", this._care.Calls.Last(static c => c.StartsWith("finish", StringComparison.Ordinal)));
        Assert.True(vm.CustomerCare.TaskForm.IsOpen);
        Assert.True(vm.CustomerCare.TaskForm.IsOfferingNext);
        view.Press(view.Buttons(this._loc.Get("CareTaskNoNext")).Single());
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        Assert.True(view.Button("CareAddTaskButton").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ATimeThatPassed_IsNotOffered_AndAnOwnTimeInThePastIsRefused() => this.RunAsync(async (vm, view) =>
    {
        this._time.Advance(TimeSpan.FromHours(5.5));
        view.Press("CareAddTaskButton");

        Assert.Equal(["Sáng mai", "3 ngày", "Tuần sau"], vm.CustomerCare.TaskForm.Times.Select(static t => t.Label));

        vm.CustomerCare.TaskForm.Own.Date = new DateTime(2026, 12, 18);
        vm.CustomerCare.TaskForm.Own.Time = TimeSpan.FromHours(8);
        Dispatcher.UIThread.RunJobs();
        view.Press(view.Buttons(this._loc.Get("CareSave")).Single());

        Assert.Null(this._care.Draft);
        Assert.Equal(this._loc.Get("CareTaskTimePast"), view.Form().FindControl<TextBlock>("CareTaskRefusal")!.Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ATimeAfterTheReplyWindow_SaysTheMessageCannotBeSent() => this.RunAsync(
        async (vm, view) =>
        {
            view.Press("CareAddTaskButton");
            TextBlock notice = view.Form().FindControl<TextBlock>("CareTaskFormWindowNotice")!;
            vm.CustomerCare.TaskForm.Own.Date = new DateTime(2026, 12, 18);
            vm.CustomerCare.TaskForm.Own.Time = TimeSpan.FromHours(11);
            Dispatcher.UIThread.RunJobs();
            Assert.False(notice.IsEffectivelyVisible);

            vm.CustomerCare.TaskForm.Own.Time = TimeSpan.FromHours(13);
            Dispatcher.UIThread.RunJobs();

            Assert.True(notice.IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        channel: ChannelKind.FacebookPage,
        replyDeadline: s_now.AddHours(2));

    [Fact]
    public Task AnAnswerForTheCustomerBefore_IsDropped() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        view.Press(view.Steps()[1]);

        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(view.Steps());
        Assert.True(view.Button("CareOpenDealButton").IsEffectivelyVisible);
    }, deal: Deal());

    [Fact]
    public Task AReadThatEndsAfterTheCustomerChanged_IsDropped() => this.RunAsync(async (vm, view) =>
    {
        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        TaskCompletionSource hold = new();
        this._care.HoldLoad = hold;
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(view.Steps());
        Assert.True(view.Button("CareOpenDealButton").IsEffectivelyVisible);
    }, deal: Deal());

    [Fact]
    public Task PushedChanges_UpdateTheCard_AndKeepWhatIsBeingTyped() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareEditNeedButton");
        view.Box("CareNeedBox").Text = "Đang gõ dở";
        Dispatcher.UIThread.RunJobs();

        this._care.PushDeal(Deal() with { Need = "Đổi từ nơi khác", Amount = 9_000_000, StageId = FakeCustomerCareClient.Quoting, Version = 2 });
        this._care.PushTask(ChannelVmFixture.Contact, OpenTask(s_now.AddHours(1)));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Đang gõ dở", view.Box("CareNeedBox").Text);
        Assert.Equal("9.000.000", view.Box("CareNeedAmountBox").Text);
        Assert.Equal(["Bước Mới", "Bước hiện tại Báo giá"], view.StepNames());
        Assert.StartsWith("Gọi", view.Text("CareTaskText"), StringComparison.Ordinal);

        // An older copy changes nothing.
        this._care.PushDeal(Deal() with { StageId = FakeCustomerCareClient.New, Version = 1 });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Bước Mới", "Bước hiện tại Báo giá"], view.StepNames());
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Need = "Cũ" });

    [Fact]
    public Task AnOpenTask_TurnsRedWhenItsTimeComes_WithoutAnyEvent() => this.RunAsync(async (vm, view) =>
    {
        TextBlock text = view.View.FindControl<TextBlock>("CareTaskText")!;
        Assert.DoesNotContain("overdue", text.Classes);

        this._time.Advance(TimeSpan.FromHours(1));

        // The timer ticks on another thread and posts back.
        Stopwatch waited = Stopwatch.StartNew();
        while (!text.Classes.Contains("overdue") && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(10).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Contains("overdue", text.Classes);
        Assert.StartsWith(this._loc.Get("CareTaskOverdueName"), AutomationProperties.GetName(text), StringComparison.Ordinal);
    }, task: OpenTask(s_now.AddMinutes(30)));

    [Fact]
    public Task WithoutTheHandlePermission_TheCardIsReadOnly() => this.RunAsync(
        async (vm, view) =>
        {
            Assert.True(vm.CustomerCare.IsVisible);
            Assert.All(view.Steps(), static s => Assert.False(s.IsEffectivelyEnabled));
            foreach (string name in (string[])["CareWonButton", "CareLostButton", "CareFinishTaskButton", "CareEditNeedButton", "CareAddNeedButton", "CareAddTaskButton"])
            {
                Assert.False(view.Button(name).IsEffectivelyVisible, name);
            }

            Assert.True(view.View.FindControl<TextBlock>("CareNeedText")!.IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        deal: Deal() with { Need = "Chỉ xem" },
        task: OpenTask(s_now.AddHours(1)),
        permissions: [OmnichannelPermissions.Read]);

    [Fact]
    public Task WithoutTheReadPermission_ThereIsNoCard() => this.RunAsync(
        async (vm, view) =>
        {
            Assert.False(vm.CustomerCare.IsVisible);
            Assert.Empty(this._care.Calls);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        permissions: []);

    [Fact]
    public Task AGroupAndAnInternalConversation_HaveNoCard() => this.RunAsync(async (vm, view) =>
    {
        await vm.SelectRoomAsync(s_group).ConfigureAwait(true);
        Assert.False(vm.CustomerCare.IsVisible);

        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        Assert.True(vm.CustomerCare.IsVisible);

        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
        await vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
        Assert.False(vm.CustomerCare.IsVisible);
    });

    [Fact]
    public Task AReadThatFails_IsSaid_AndCanBeTriedAgain() => this.RunAsync(
        async (vm, view) =>
        {
            Assert.True(view.Button("CareRetryButton").IsEffectivelyVisible);
            Assert.False(view.Button("CareOpenDealButton").IsEffectivelyVisible);

            this._care.LoadStatus = OpStatus.Ok;
            view.Press("CareRetryButton");

            Assert.False(view.Button("CareRetryButton").IsEffectivelyVisible);
            Assert.True(view.Button("CareOpenDealButton").IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        loadStatus: OpStatus.Unavailable);

    [Fact]
    public Task TheOverviewPane_HoldsOneLineOfCareUnderTheIdentity() => this.RunAsync(async (vm, view) =>
    {
        OverviewPaneView pane = new() { DataContext = vm };
        Window window = new() { Width = 320, Height = 900, Content = new ScrollViewer { Content = pane } };
        _ = window.Themed();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Empty(pane.GetVisualDescendants().OfType<CustomerCareCardView>());
            CustomerCareLineView card = pane.GetVisualDescendants().OfType<CustomerCareLineView>().Single();
            IdentityCardView identity = pane.GetVisualDescendants().OfType<IdentityCardView>().Single();
            StackPanel stack = (StackPanel)identity.Parent!;
            Assert.Equal(stack.Children.IndexOf(identity) + 1, stack.Children.IndexOf(card));
            Assert.True(card.IsEffectivelyVisible);

            Button line = card.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "CustomerCareLine");
            Assert.Equal(vm.CustomerCare.LineName, AutomationProperties.GetName(line));
            vm.Navigation.IsCompactLayout = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(line.Bounds.Height >= 44, $"{line.Bounds.Height} high");
            _ = line.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(WorkspaceSection.Crm, vm.Navigation.ActiveSection);
            Assert.True(vm.Customers.Record.IsOpen);
        }
        finally
        {
            window.Close();
        }

        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task TheListRow_NamesItsStepAndBell_AndTurnsRedByTheClockAlone() => this.RunAsync(async (vm, view) =>
    {
        ConversationListView list = new() { DataContext = vm };
        Window window = new() { Width = 320, Height = 600, Content = list };
        _ = window.Themed();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            string?[] Names() =>
            [
                .. list.GetVisualDescendants().OfType<Control>()
                    .Where(static c => c.IsEffectivelyVisible)
                    .Select(static c => AutomationProperties.GetName(c)),
            ];
            Assert.Contains("Bước Mới", Names());
            Assert.Contains(this._loc.Get("CareListTaskToday"), Names());

            this._time.Advance(TimeSpan.FromHours(1));
            await WaitAsync(() => Names().Contains(this._loc.Get("CareListTaskOverdue"))).ConfigureAwait(true);

            Assert.Contains(this._loc.Get("CareListTaskOverdue"), Names());
            PathIcon bell = list.GetVisualDescendants().OfType<PathIcon>()
                .Single(i => i.IsEffectivelyVisible && i.Parent is Panel panel
                    && AutomationProperties.GetName(panel) == this._loc.Get("CareListTaskOverdue"));
            Assert.True(window.TryFindResource("Nx.Danger", window.ActualThemeVariant, out object? danger));
            Assert.Same(danger, bell.Foreground);
            // The bell already means a muted conversation: the task wears the clock.
            Assert.True(window.TryFindResource("Nx.Icon.Clock", window.ActualThemeVariant, out object? clock));
            Assert.Same(clock, bell.Data);
        }
        finally
        {
            window.Close();
        }
    }, roomStage: FakeCustomerCareClient.New, roomDue: s_now.AddMinutes(30));

    [Fact]
    public Task AnArchivedStep_ReadsTheRowsOfTheListAgain() => this.RunAsync(async (vm, view) =>
    {
        ConversationListView list = new() { DataContext = vm };
        Window window = new() { Width = 320, Height = 600, Content = list };
        _ = window.Themed();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            string?[] Names() => [.. list.GetVisualDescendants().OfType<Control>().Where(static c => c.IsEffectivelyVisible).Select(static c => AutomationProperties.GetName(c))];
            CustomerDealStage old = new(FakeCustomerCareClient.New, "Mới", 0xFF3B82F6, 0, false);
            CustomerDealStage next = new(FakeCustomerCareClient.Quoting, "Báo giá", 0xFF22C55E, 1, false);
            this._session!.ClearReceivedCalls();

            // A step renamed moves no deal: the rows stay as they are.
            this._care.PushStages(old with { Name = "Tiếp nhận" }, next);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Bước Tiếp nhận", Names());
            _ = this._session!.DidNotReceive().LoadRoomsAsync(Arg.Any<CancellationToken>());

            // The server moved the deal; until the rows are read the archived step keeps its name.
            IReadOnlyList<ConversationRoomItem> moved = [this._rooms[0] with { OpenDealStageId = FakeCustomerCareClient.Quoting }, .. this._rooms.Skip(1)];
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> read = new();
            _ = this._session!.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(read.Task);
            this._care.PushStages(old with { IsArchived = true }, next);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Bước Mới", Names());

            read.SetResult(moved);
            await WaitAsync(() => Names().Contains("Bước Báo giá")).ConfigureAwait(true);

            Assert.Contains("Bước Báo giá", Names());
        }
        finally
        {
            window.Close();
        }
    }, roomStage: FakeCustomerCareClient.New);

    [Fact]
    public Task RenamedSteps_AndAnotherLanguage_ReachTheOpenCard() => this.RunAsync(async (vm, view) =>
    {
        this._care.PushStages(new CustomerDealStage(FakeCustomerCareClient.New, "Tiếp nhận", 0xFF3B82F6, 0, false));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Bước hiện tại Tiếp nhận"], view.StepNames());

        this._loc.Locale = AppLocale.English;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([this._loc.Format("CareStepCurrentFormat", "Tiếp nhận")], view.StepNames());
        Assert.StartsWith(this._loc.Get("CareKindCall"), view.Text("CareTaskText"), StringComparison.Ordinal);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal(), task: OpenTask(s_now.AddHours(1)));

    [Fact]
    public Task AnArchivedStep_ReadsTheDealAgain_AndSavesAgainstTheMovedOne() => this.RunAsync(async (vm, view) =>
    {
        // The server moved the deal and says only that the steps changed.
        this._care.Deals[0] = Deal() with { StageId = FakeCustomerCareClient.Quoting, Version = 2 };
        this._care.PushStages(
            new CustomerDealStage(FakeCustomerCareClient.New, "Mới", 0xFF3B82F6, 0, true),
            new CustomerDealStage(FakeCustomerCareClient.Quoting, "Báo giá", 0xFF22C55E, 1, false));
        await WaitAsync(() => view.Steps().Count == 1).ConfigureAwait(true);

        Assert.Equal(["Bước hiện tại Báo giá"], view.StepNames());
        view.Press("CareWonButton");
        view.Box("CareWonAmountBox").Text = "1000";
        Dispatcher.UIThread.RunJobs();
        view.Press("CareConfirmWonButton");
        Assert.Equal("win 2 1000", this._care.Calls[^1]);
    }, deal: Deal());

    [Fact]
    public Task AnotherLanguage_ReachesTheOpenTaskForm() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        string before = vm.CustomerCare.TaskForm.Times[0].Label;

        this._loc.Locale = AppLocale.English;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(this._loc.Get("CareTimeAfternoon"), vm.CustomerCare.TaskForm.Times[0].Label);
        Assert.NotEqual(before, vm.CustomerCare.TaskForm.Times[0].Label);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARightTakenAway_TurnsTheOpenCardReadOnly() => this.RunAsync(async (vm, view) =>
    {
        Assert.True(view.Button("CareWonButton").IsEffectivelyVisible);
        OmnichannelPermissionSet read = OmnichannelPermissionSet.Create(OmnichannelPermissions.Read);
        _ = this._session!.OmnichannelPermissions.Returns(read);

        this._session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(read);
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Button("CareAddTaskButton").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task AReconnect_ReadsTheCustomerAgain() => this.RunAsync(async (vm, view) =>
    {
        this._care.Deals.Add(Deal());
        Assert.Empty(view.Steps());

        ((ISessionConnectionWorkspaceSession)this._session!).ConnectionStateChanged +=
            Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
        await WaitAsync(() => view.Steps().Count > 0).ConfigureAwait(true);

        Assert.Equal(2, view.Steps().Count);
    });

    [Fact]
    public Task AMergeThatGivesTheConversationAnotherContact_ReadsThatContact() => this.RunAsync(async (vm, view) =>
    {
        this._care.Deals.Add(Deal() with { ContactId = s_otherContact });
        Assert.Empty(view.Steps());
        ConversationRoomItem merged = this._rooms[0] with { ChannelContactId = s_otherContact };

        this._session!.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(merged);
        await WaitAsync(() => view.Steps().Count > 0).ConfigureAwait(true);

        Assert.Equal(2, view.Steps().Count);
    });

    [Fact]
    public Task WhoMayAssign_GivesTheTaskToAColleague() => this.RunAsync(
        async (vm, view) =>
        {
            Guid colleague = Guid.CreateVersion7();
            DirectoryStub.Answers(this._session!, [new ConversationMemberItem { MemberId = colleague, DisplayName = "Bình", RoleLabel = "Tư vấn" }]);
            view.Press("CareAddTaskButton");

            view.Press(view.Form().FindControl<Button>("CareTaskMemberButton")!);
            await WaitAsync(() => vm.CustomerCare.TaskForm.Members.Count > 0).ConfigureAwait(true);
            view.Press(view.Buttons("Bình").Single());
            view.Press(view.Buttons("Sáng mai").Single());

            Assert.Equal(colleague, this._care.Draft!.MemberId);
        },
        permissions: [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign]);

    [Fact]
    public Task WhoMayNotAssign_HasNoMemberChoice() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");

        Assert.False(view.Form().FindControl<Button>("CareTaskMemberButton")!.IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task AnOpenTaskAfterTheReplyWindow_SaysSoOnTheCard() => this.RunAsync(
        async (vm, view) =>
        {
            Assert.True(view.View.FindControl<TextBlock>("CareTaskWindowNotice")!.IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        task: OpenTask(s_now.AddHours(3)),
        channel: ChannelKind.FacebookPage,
        replyDeadline: s_now.AddHours(2));

    [Fact]
    public Task Escape_LeavesTheEditor_AndTheCaretStaysBehindTheDigitTyped() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        TextBox amount = view.Box("CareNeedAmountBox");
        Assert.True(amount.Focus(NavigationMethod.Tab));
        amount.CaretIndex = 1;
        view.Window.KeyTextInput("5");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("15.234.567", amount.Text);
        Assert.Equal(2, amount.CaretIndex);

        view.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(amount.IsEffectivelyVisible);
        Assert.True(view.Button("CareAddNeedButton").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Amount = 1_234_567 });

    [Fact]
    public Task TheHeader_FoldsTheCard_ToTheStepAndTheNextTask() => this.RunAsync(async (vm, view) =>
    {
        Assert.Equal(this._loc.Get("CareSectionTitle"), AutomationProperties.GetName(view.Button("CareSectionButton")));
        Assert.True(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Folded.IsEffectivelyVisible);

        view.Press("CareSectionButton");

        Assert.False(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Button("CareHistoryButton").IsEffectivelyVisible);
        Assert.True(view.Folded.IsEffectivelyVisible);
        Assert.Equal($"Mới · {view.Text("CareTaskText")}", view.FoldedText());
        Assert.Equal($"Mới, {AutomationProperties.GetName(view.View.FindControl<TextBlock>("CareTaskText")!)}", AutomationProperties.GetName(view.Folded));
        TextBlock line = view.View.FindControl<TextBlock>("CareFoldedText")!;
        Assert.Equal(TextWrapping.NoWrap, line.TextWrapping);
        Assert.Equal(TextTrimming.CharacterEllipsis, line.TextTrimming);
        Assert.Null(view.Overdue);

        // A change from elsewhere reaches the folded line, and the task turns red by the clock.
        this._care.PushDeal(Deal() with { StageId = FakeCustomerCareClient.Quoting, Version = 2 });
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Báo giá · Gọi", view.FoldedText(), StringComparison.Ordinal);

        this._time.Advance(TimeSpan.FromHours(2));
        await WaitAsync(() => view.Overdue is not null).ConfigureAwait(true);
        Assert.StartsWith(" · Gọi", view.Overdue!.Text, StringComparison.Ordinal);
        Assert.True(view.Window.TryFindResource("Nx.Danger", view.Window.ActualThemeVariant, out object? danger));
        Assert.Same(danger, view.Overdue.Foreground);

        view.Press("CareSectionButton");
        Assert.True(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Folded.IsEffectivelyVisible);
    }, deal: Deal(), task: OpenTask(s_now.AddHours(1)));

    [Fact]
    public Task FoldedWithOnlyADeal_TheLineIsItsStep() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareSectionButton");

        Assert.Equal("Mới", view.FoldedText());
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task FoldedWithOnlyATask_TheLineIsTheTask_AndTheFoldStaysWithTheNextCustomer() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareSectionButton");

        Assert.StartsWith("Gọi", view.FoldedText(), StringComparison.Ordinal);

        // The next customer has neither: folded as well, and no line.
        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.Room.DetailsDrawer.IsCareExpanded);
        Assert.False(view.Folded.IsEffectivelyVisible);
        Assert.False(view.Button("CareOpenDealButton").IsEffectivelyVisible);
    }, task: OpenTask(s_now.AddHours(1)));

    [Fact]
    public Task Folding_LeavesWhatIsOpen_WithoutSaving() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        view.Box("CareNeedBox").Text = "Chưa lưu";
        view.Press("CareSectionButton");
        view.Press("CareSectionButton");
        Assert.False(view.Box("CareNeedBox").IsEffectivelyVisible);
        view.Press("CareAddNeedButton");
        Assert.Equal(string.Empty, view.Box("CareNeedBox").Text);
        view.Press("CareSectionButton");
        view.Press("CareSectionButton");

        view.Press("CareWonButton");
        view.Press("CareSectionButton");
        view.Press("CareSectionButton");
        Assert.False(view.Box("CareWonAmountBox").IsEffectivelyVisible);

        view.Press("CareLostButton");
        view.Press("CareSectionButton");
        view.Press("CareSectionButton");
        Assert.False(vm.CustomerCare.IsLosing);

        view.Press("CareAddTaskButton");
        view.Press("CareSectionButton");
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);

        Assert.All(this._care.Calls, static c => Assert.StartsWith("deals", c, StringComparison.Ordinal));
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnAnswerThatArrivesFolded_OpensNoForm(bool isFinishing) => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        if (isFinishing)
        {
            this._care.HoldFinish = hold;
            view.Press("CareFinishTaskButton");
        }
        else
        {
            view.Press("CareLostButton");
            view.Press(view.Buttons(this._loc.Get("CareReasonNotNow")).Single());
        }

        view.Press("CareSectionButton");
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal(), task: OpenTask(s_now.AddHours(1)));

    [Fact]
    public Task AReadThatEndsAfterAPush_KeepsTheNewerDeal_AndTheTaskThatArrived() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.HoldLoad = hold;
        this.Reconnect();
        Dispatcher.UIThread.RunJobs();

        this._care.PushDeal(Deal() with { StageId = FakeCustomerCareClient.Quoting, Version = 2 });
        this._care.PushTask(ChannelVmFixture.Contact, OpenTask(s_now.AddHours(1)));
        Dispatcher.UIThread.RunJobs();
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Bước Mới", "Bước hiện tại Báo giá"], view.StepNames());
        Assert.StartsWith("Gọi", view.Text("CareTaskText"), StringComparison.Ordinal);
        view.Press(view.Steps()[0]);
        Assert.Equal($"move 2 {FakeCustomerCareClient.New}", this._care.Calls[^1]);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task ADealPushedWhileTheReadRuns_IsNotThrownAway() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.HoldLoad = hold;
        this.Reconnect();
        Dispatcher.UIThread.RunJobs();

        this._care.PushDeal(Deal());
        Dispatcher.UIThread.RunJobs();
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, view.Steps().Count);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ADealClosedByAColleague_KeepsWhatWasTyped_AndSaysSo() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        view.Box("CareNeedBox").Text = "Đang gõ dở";
        view.Box("CareNeedAmountBox").Text = "5000000";
        Dispatcher.UIThread.RunJobs();

        this._care.PushDeal(Deal() with { Outcome = DealOutcome.Won, Version = 2 });
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.Box("CareNeedBox").IsEffectivelyVisible);
        Assert.Equal(this._loc.Get("CareStale"), view.Text("CareNotice"));

        this._care.PushDeal(Deal() with { Version = 3 });
        Dispatcher.UIThread.RunJobs();
        view.Press("CareAddNeedButton");

        Assert.Equal("Đang gõ dở", view.Box("CareNeedBox").Text);
        Assert.Equal("5.000.000", view.Box("CareNeedAmountBox").Text);
        view.Press("CareSaveNeedButton");
        Assert.Equal("update 3 Đang gõ dở 5000000", this._care.Calls[^1]);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Theory]
    [InlineData("CareWonButton")]
    [InlineData("CareLostButton")]
    public Task ADealClosedByAColleague_IsSaidForAnOrderAndForTheReasons(string open) => this.RunAsync(async (vm, view) =>
    {
        view.Press(open);
        if (open == "CareWonButton")
        {
            view.Box("CareWonAmountBox").Text = "8000000";
            Dispatcher.UIThread.RunJobs();
        }

        this._care.PushDeal(Deal() with { Outcome = DealOutcome.Lost, Version = 2 });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(this._loc.Get("CareStale"), view.Text("CareNotice"));
        if (open == "CareWonButton")
        {
            this._care.PushDeal(Deal() with { Version = 3 });
            Dispatcher.UIThread.RunJobs();
            view.Press(open);
            Assert.Equal("8.000.000", view.Box("CareWonAmountBox").Text);
        }

        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task OurOwnOrder_ToldByAPushBeforeItsAnswer_IsNoChangeOfAColleague() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareWonButton");
        view.Box("CareWonAmountBox").Text = "8000000";
        Dispatcher.UIThread.RunJobs();
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        view.Press("CareConfirmWonButton");

        this._care.PushDeal(Deal() with { Outcome = DealOutcome.Won, Amount = 8_000_000, Version = 2 });
        Dispatcher.UIThread.RunJobs();
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.CustomerCare.HasNotice);
        Assert.False(view.Box("CareWonAmountBox").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task ASaveAfterAColleaguesChange_IsCheckedAgainstTheVersionTheEditorOpenedWith() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareEditNeedButton");
        view.Box("CareNeedBox").Text = "Của tôi";
        Dispatcher.UIThread.RunJobs();
        this._care.PushDeal(Deal() with { Need = "Của đồng nghiệp", Version = 2 });
        Dispatcher.UIThread.RunJobs();

        view.Press("CareSaveNeedButton");

        Assert.Equal("update 1 Của tôi ", this._care.Calls[^1]);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Need = "Cũ" });

    [Fact]
    public Task OurOwnMoveWhileEditing_MovesTheEditorsVersionOn() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareEditNeedButton");
        view.Box("CareNeedBox").Text = "Của tôi";
        Dispatcher.UIThread.RunJobs();
        view.Press(view.Steps()[1]);

        view.Press("CareSaveNeedButton");

        Assert.Equal("update 2 Của tôi ", this._care.Calls[^1]);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Need = "Cũ" });

    [Fact]
    public Task TheTaskForm_DoesNotFollowTheAgentToAnotherCustomer() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        view.Form().FindControl<TextBox>("CareTaskNoteBox")!.Text = "Chỉ của khách này";
        Dispatcher.UIThread.RunJobs();

        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        Assert.Equal(string.Empty, vm.CustomerCare.TaskForm.Note);
        Assert.DoesNotContain(this._care.Calls, static c => c.StartsWith("set", StringComparison.Ordinal));
        view.Press("CareAddTaskButton");
        Assert.Equal(string.Empty, view.Form().FindControl<TextBox>("CareTaskNoteBox")!.Text ?? string.Empty);
    });

    [Fact]
    public Task ATapBesideTheForm_KeepsTheDraft_UntilCancel() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        view.Press(view.Buttons("Gặp").Single());
        view.Form().FindControl<TextBox>("CareTaskNoteBox")!.Text = "Mang báo giá";
        Dispatcher.UIThread.RunJobs();

        view.View.FindControl<Popup>("CareTaskPopup")!.IsOpen = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        view.Press("CareAddTaskButton");

        Assert.Equal("Mang báo giá", view.Form().FindControl<TextBox>("CareTaskNoteBox")!.Text);
        Assert.Equal(FollowUpKind.Meet, vm.CustomerCare.TaskForm.Kinds.Single(static k => k.IsSelected).Value);
        DateTime? preset = vm.CustomerCare.TaskForm.Own.Date;
        vm.CustomerCare.TaskForm.Own.Date = new DateTime(2027, 2, 1);
        view.Press(view.Buttons(this._loc.Get("CareCancel")).Single());
        view.Press("CareAddTaskButton");
        Assert.Equal(string.Empty, vm.CustomerCare.TaskForm.Note);
        Assert.Equal(preset, vm.CustomerCare.TaskForm.Own.Date);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Theory]
    [InlineData(OpStatus.Stale, "CareStale")]
    [InlineData(OpStatus.Unavailable, "CareWriteFailed")]
    public Task ARefusedTask_KeepsTheNote_SaysSo_AndShowsWhatTheServerHolds(OpStatus refusal, string notice) => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        view.Form().FindControl<TextBox>("CareTaskNoteBox")!.Text = "Gửi hợp đồng";
        Dispatcher.UIThread.RunJobs();
        this._care.Tasks.Add(OpenTask(s_now.AddHours(1)));
        this._care.Refusal = refusal;

        view.Press(view.Buttons("Sáng mai").Single());

        _ = Assert.Single(this._care.Calls, static c => c.StartsWith("set", StringComparison.Ordinal));
        Assert.True(vm.CustomerCare.TaskForm.IsOpen);
        Assert.Equal("Gửi hợp đồng", vm.CustomerCare.TaskForm.Note);
        Assert.Equal(this._loc.Get(notice), view.Text("CareNotice"));
        Assert.StartsWith("Gọi", view.Text("CareTaskText"), StringComparison.Ordinal);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ARefusedFinish_SaysSo_AndReadsTheTaskAgain() => this.RunAsync(async (vm, view) =>
    {
        this._care.Refusal = OpStatus.Stale;
        this._care.Tasks[0] = this._care.Tasks[0] with { Kind = FollowUpKind.Meet, Version = 2 };

        view.Press("CareFinishTaskButton");

        Assert.Equal(this._loc.Get("CareStale"), view.Text("CareNotice"));
        Assert.StartsWith("Gặp", view.Text("CareTaskText"), StringComparison.Ordinal);
        Assert.False(vm.CustomerCare.TaskForm.IsOpen);
        await Task.CompletedTask.ConfigureAwait(true);
    }, task: OpenTask(s_now.AddHours(1)));

    [Fact]
    public Task AWriteUnderWay_IsNotSentAgainAfterGoingAwayAndBack() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        view.Press("CareOpenDealButton");
        await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        Dispatcher.UIThread.RunJobs();

        view.Press("CareOpenDealButton");

        _ = Assert.Single(this._care.Calls, static c => c.StartsWith("open", StringComparison.Ordinal));
        Assert.Equal(this._loc.Get("CareBusy"), view.Text("CareNotice"));

        // Its answer arrives for a card that left and came back: the card reads again.
        hold.SetResult();
        await WaitAsync(() => view.Steps().Count > 0).ConfigureAwait(true);
        Assert.Equal(2, view.Steps().Count);
    });

    [Fact]
    public Task ATaskSavedWhileAMoveRuns_IsSaid_AndTheFormStays() => this.RunAsync(async (vm, view) =>
    {
        TaskCompletionSource hold = new();
        this._care.Hold = hold;
        view.Press(view.Steps()[1]);
        view.Press("CareAddTaskButton");

        view.Press(view.Buttons("Sáng mai").Single());

        Assert.Equal(this._loc.Get("CareBusy"), view.Text("CareNotice"));
        Assert.True(vm.CustomerCare.TaskForm.IsOpen);
        Assert.Null(this._care.Draft);
        hold.SetResult();
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.CustomerCare.HasNotice);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Theory]
    [InlineData("5.000.000", "5.000.000")]
    [InlineData("5,000,000", "5.000.000")]
    [InlineData("5 000 000", "5.000.000")]
    [InlineData("5000000đ", "5.000.000")]
    [InlineData("45.000.000\u00A0₫", "45.000.000")]
    [InlineData("45.000.000 ₫", "45.000.000")]
    [InlineData("5,000,000.00", null)]
    [InlineData("5000000,50", null)]
    [InlineData("5.5", null)]
    [InlineData("1.000.00", null)]
    [InlineData("12345678901234", null)]
    public Task APastedAmount_IsTakenWhole_OrLeavesTheOldOneAndSaysWhy(string pasted, string? taken) => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        TextBox box = view.Box("CareNeedAmountBox");
        await view.Window.Clipboard!.SetTextAsync(pasted).ConfigureAwait(true);
        box.SelectAll();

        box.Paste();
        await WaitAsync(() => vm.CustomerCare.HasNotice || box.Text != "7.000").ConfigureAwait(true);

        Assert.Equal(taken ?? "7.000", box.Text);
        Assert.Equal(taken is null ? this._loc.Get("CareAmountRefused") : string.Empty, vm.CustomerCare.Notice);
    }, deal: Deal() with { Amount = 7_000 });

    [Fact]
    public Task AFullAmountField_TakesNoFurtherDigit() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        TextBox box = view.Box("CareNeedAmountBox");
        Assert.True(box.Focus(NavigationMethod.Tab));
        box.ClearSelection();
        box.CaretIndex = 0;

        view.Window.KeyTextInput("9");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("1.234.567.890.123", box.Text);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Amount = 1_234_567_890_123 });

    [Fact]
    public Task ATaskForTomorrow_SaysSo_AndBecomesTodayAtMidnight() => this.RunAsync(async (vm, view) =>
    {
        DateTime due = new(2026, 12, 19, 9, 0, 0, DateTimeKind.Unspecified);
        Assert.EndsWith(this._loc.Format("CareDueTomorrowFormat", due), view.Text("CareTaskText"), StringComparison.Ordinal);

        this._time.Advance(TimeSpan.FromHours(14));
        await WaitAsync(() => view.Text("CareTaskText").EndsWith(this._loc.Format("CareDueTodayFormat", due), StringComparison.Ordinal)).ConfigureAwait(true);

        Assert.EndsWith(this._loc.Format("CareDueTodayFormat", due), view.Text("CareTaskText"), StringComparison.Ordinal);
    }, task: OpenTask(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)));

    [Fact]
    public Task AOneTapTimeThatPassedWhileTheFormStood_IsRefusedAtTheSave() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddTaskButton");
        Button afternoon = view.Buttons("Chiều nay").Single();
        this._time.Advance(TimeSpan.FromHours(6));

        view.Press(afternoon);

        Assert.Null(this._care.Draft);
        Assert.Equal(this._loc.Get("CareTaskTimePast"), view.Form().FindControl<TextBlock>("CareTaskRefusal")!.Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task ATimeTheClocksSkip_IsCalledSkipped() => this.RunAsync(async (vm, view) =>
    {
        this._time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        view.Press("CareAddTaskButton");
        vm.CustomerCare.TaskForm.Own.Date = new DateTime(2027, 3, 28);
        vm.CustomerCare.TaskForm.Own.Time = new TimeSpan(2, 30, 0);
        Dispatcher.UIThread.RunJobs();

        view.Press(view.Buttons(this._loc.Get("CareSave")).Single());

        Assert.Null(this._care.Draft);
        Assert.Equal(this._loc.Get("CareTaskTimeSkipped"), view.Form().FindControl<TextBlock>("CareTaskRefusal")!.Text);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    private void Reconnect()
        => ((ISessionConnectionWorkspaceSession)this._session!).ConnectionStateChanged +=
            Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

    private static async Task WaitAsync(Func<bool> done)
    {
        Stopwatch waited = Stopwatch.StartNew();
        Dispatcher.UIThread.RunJobs();
        while (!done() && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(10).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static CustomerDeal Deal()
        => new(Guid.Parse("01930000-0000-7000-8000-00000000d101"), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 1);

    private static CustomerTask OpenTask(DateTimeOffset due)
        => new(Guid.Parse("01930000-0000-7000-8000-00000000d201"), ChannelVmFixture.Contact, ChannelVmFixture.Room, FollowUpKind.Call, string.Empty, due, 1, null);

    [Theory]
    [InlineData("Gói 150 nhân sự", true)]
    [InlineData("", true)]
    [InlineData("Gói 150 nhân sự", false)]
    public Task TheRestingCard_SaysNoAmount_OpenOrFolded(string need, bool canEdit)
    {
        this._care.Deals.Add(Closed(DealOutcome.Won, 85_000_000));
        return this.RunAsync(
            async (vm, view) =>
            {
                AssertNoAmount(view);

                view.Press("CareSectionButton");
                Assert.False(vm.Room.DetailsDrawer.IsCareExpanded);
                AssertNoAmount(view);
                await Task.CompletedTask.ConfigureAwait(true);
            },
            deal: Deal() with { Need = need, Amount = 45_000_000, StageId = FakeCustomerCareClient.Quoting },
            permissions: canEdit ? null : [OmnichannelPermissions.Read]);
    }

    [Fact]
    public Task ACustomerWithOnlyClosedDeals_HasNoAmountOnTheRestingCard()
    {
        this._care.Deals.Add(Closed(DealOutcome.Won, 85_000_000));
        this._care.Deals.Add(Closed(DealOutcome.Lost, 7_000_000));
        return this.RunAsync(async (vm, view) =>
        {
            AssertNoAmount(view);
            view.Press("CareSectionButton");
            AssertNoAmount(view);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    // What the eye reads and what a screen reader says: no grouped digits, no sign, no word of the currency.
    private static void AssertNoAmount(Card view)
    {
        List<Control> shown = [.. view.View.GetVisualDescendants().OfType<Control>().Where(static c => c.IsEffectivelyVisible)];
        IEnumerable<string?> said = shown.Select(static c => AutomationProperties.GetName(c))
            .Concat(shown.OfType<TextBlock>().Select(static t => t.Inlines is { Count: > 0 } runs
                ? string.Concat(runs.OfType<Run>().Select(static r => r.Text))
                : t.Text));

        Assert.All(said.Where(static t => !string.IsNullOrEmpty(t)), static t =>
        {
            Assert.DoesNotMatch("[0-9]{1,3}([.,\\s][0-9]{3})+|[0-9]{5,}", t);
            foreach (string word in (string[])["₫", "đồng", "triệu", "Giá trị"])
            {
                Assert.DoesNotContain(word, t, StringComparison.Ordinal);
            }
        });
    }

    [Fact]
    public Task AnAmountWithoutANeed_IsOfferedAsAnEmptyDeal_AndTheEditorHoldsTheAmount() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");

        Assert.Equal("45.000.000", view.Box("CareNeedAmountBox").Text);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Amount = 45_000_000 });

    [Fact]
    public Task WhileTheNeedIsEdited_TheOutcomeButtonsAreAway() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareEditNeedButton");

        Assert.False(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.False(view.Button("CareLostButton").IsEffectivelyVisible);

        view.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.Button("CareWonButton").IsEffectivelyVisible);
        Assert.True(view.Button("CareLostButton").IsEffectivelyVisible);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Need = "Cũ" });

    [Theory]
    [InlineData("Chỉ nhu cầu", null, true)]
    [InlineData("", 45_000_000L, false)]
    [InlineData("", null, false)]
    public Task TheDealShowsItsNeed_OrOffersToAddOne(string need, long? amount, bool needRow)
        => this.RunAsync(
            async (vm, view) =>
            {
                Assert.Equal(needRow, view.Button("CareEditNeedButton").IsEffectivelyVisible);
                Assert.Equal(!needRow, view.Button("CareAddNeedButton").IsEffectivelyVisible);
                await Task.CompletedTask.ConfigureAwait(true);
            },
            deal: Deal() with { Need = need, Amount = amount });

    [Fact]
    public Task ATapOnTheNeed_PutsTheCaretAtItsEnd() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareEditNeedButton");

        TextBox need = view.Box("CareNeedBox");
        Assert.True(need.IsFocused);
        Assert.Equal("Cũ".Length, need.CaretIndex);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Need = "Cũ", Amount = 45_000_000 });

    [Fact]
    public Task AddingTheNeed_StartsInTheNeedField() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");

        Assert.True(view.Box("CareNeedBox").IsFocused);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task AFewTypedDigits_SuggestAmounts_AndOneIsTakenByKeyboard() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        Assert.Empty(Suggested(view, "CareNeedSuggestions"));
        TextBox box = view.Box("CareNeedAmountBox");
        box.Text = "45";
        Dispatcher.UIThread.RunJobs();

        List<Button> suggested = Suggested(view, "CareNeedSuggestions");
        Assert.Equal(["450.000\u00A0₫", "4.500.000\u00A0₫", "45.000.000\u00A0₫"], suggested.Select(static b => (string?)b.Content));
        Assert.Equal(["450.000 đồng", "4.500.000 đồng", "45.000.000 đồng"], suggested.Select(static b => AutomationProperties.GetName(b)));

        // What was typed stays until one is taken.
        Assert.Equal("45", box.Text);
        view.Press(suggested[0]);

        Assert.Equal("450.000", box.Text);
        Assert.True(box.IsFocused);
        Assert.Equal("450.000".Length, box.CaretIndex);
        Assert.Empty(Suggested(view, "CareNeedSuggestions"));
        Assert.All(this._care.Calls, static c => Assert.StartsWith("deals", c, StringComparison.Ordinal));
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task APickedSuggestion_IsForgottenOnceTheTextChanges() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        TextBox box = view.Box("CareNeedAmountBox");
        box.Text = "45";
        Dispatcher.UIThread.RunJobs();
        view.Press(Suggested(view, "CareNeedSuggestions")[0]);
        Assert.Empty(Suggested(view, "CareNeedSuggestions"));

        box.Text = "45.000";
        Dispatcher.UIThread.RunJobs();
        box.Text = "450.000";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("450.000.000\u00A0₫", Assert.Single(Suggested(view, "CareNeedSuggestions")).Content);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task APickedSuggestion_IsForgottenWhenTheEditorCloses() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        view.Box("CareNeedAmountBox").Text = "45";
        Dispatcher.UIThread.RunJobs();
        view.Press(Suggested(view, "CareNeedSuggestions")[0]);

        // A colleague takes the editor away: what was typed stays, and is offered suggestions when it opens again.
        this._care.PushDeal(Deal() with { Outcome = DealOutcome.Won, Version = 2 });
        Dispatcher.UIThread.RunJobs();
        this._care.PushDeal(Deal() with { Version = 3 });
        Dispatcher.UIThread.RunJobs();
        view.Press("CareAddNeedButton");

        Assert.Equal("450.000", view.Box("CareNeedAmountBox").Text);
        Assert.Equal("450.000.000\u00A0₫", Assert.Single(Suggested(view, "CareNeedSuggestions")).Content);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task APushThatLeavesTheSuggestionsAsTheyAre_KeepsTheKeyboardOnOne() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");
        view.Box("CareNeedAmountBox").Text = "45";
        Dispatcher.UIThread.RunJobs();
        Button suggested = Suggested(view, "CareNeedSuggestions")[1];
        Assert.True(suggested.Focus(NavigationMethod.Tab));

        this._care.PushDeal(Deal() with { Need = "Đổi từ nơi khác", Version = 2 });
        Dispatcher.UIThread.RunJobs();

        Assert.Same(suggested, Suggested(view, "CareNeedSuggestions")[1]);
        Assert.True(suggested.IsFocused);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Fact]
    public Task AnAmountTheFieldWasFilledWith_SuggestsNothing() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareAddNeedButton");

        Assert.Empty(Suggested(view, "CareNeedSuggestions"));
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal() with { Amount = 500_000 });

    [Fact]
    public Task InTheOrder_EnterOnASuggestionTakesIt_AndOnlyEnterInTheFieldConfirms() => this.RunAsync(async (vm, view) =>
    {
        view.Press("CareWonButton");
        TextBox box = view.Box("CareWonAmountBox");
        box.Text = "45";
        Dispatcher.UIThread.RunJobs();

        view.Press(Suggested(view, "CareWonSuggestions")[1]);

        Assert.Equal("4.500.000", box.Text);
        Assert.True(box.IsFocused);
        Assert.DoesNotContain(this._care.Calls, static c => c.StartsWith("win", StringComparison.Ordinal));

        view.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("win 1 4500000", this._care.Calls[^1]);
        await Task.CompletedTask.ConfigureAwait(true);
    }, deal: Deal());

    [Theory]
    [InlineData("CareAddNeedButton", "CareNeedAmountBox", "CareExpectedLabel")]
    [InlineData("CareWonButton", "CareWonAmountBox", "CareOrderLabel")]
    public Task TheAmountField_ShowsItsLabelAndTheSignInItsFrame_AndAsksForTheNumberKeyboard(string open, string name, string label)
        => this.RunAsync(
            async (vm, view) =>
            {
                view.Press(open);
                TextBox box = view.Box(name);
                Assert.Equal(TextInputContentType.Digits, TextInputOptions.GetContentType(box));
                Assert.Equal("45.000.000", box.Text);
                Assert.Equal(this._loc.Get(label), AutomationProperties.GetName(box));
                Assert.Contains(
                    view.View.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.IsEffectivelyVisible && t.Text == this._loc.Get(label) && !box.IsVisualAncestorOf(t) && Top(view, t) < Top(view, box));
                TextBlock sign = Assert.Single(box.GetVisualParent()!.GetVisualChildren().OfType<TextBlock>());
                Assert.Equal("₫", sign.Text);
                Assert.True(sign.IsEffectivelyVisible);
                Assert.True(Left(view, sign) >= Left(view, box) + box.Bounds.Width);
                Assert.NotNull(box.FindAncestorOfType<Border>());
                await Task.CompletedTask.ConfigureAwait(true);
            },
            deal: Deal() with { Amount = 45_000_000 });

    [Fact]
    public Task TheHistory_ShowsAWonAmountAtTheRight_ALostOneInTheGreyLine_AndTheTotalAboveIt()
    {
        this._care.Deals.Add(Closed(DealOutcome.Won, 85_000_000));
        this._care.Deals.Add(Closed(DealOutcome.Won, 5_000_000));
        this._care.Deals.Add(Closed(DealOutcome.Lost, 7_000_000));
        return this.RunAsync(async (vm, view) =>
        {
            TextBlock bought = view.View.FindControl<TextBlock>("CareBoughtText")!;
            Assert.True(bought.IsEffectivelyVisible);
            Assert.Equal("Đã mua 2 lần", bought.Text);
            Assert.True(Top(view, bought) < Top(view, view.Button("CareHistoryButton")));

            view.Press("CareHistoryButton");

            ItemsControl list = view.View.FindControl<ItemsControl>("CareHistoryList")!;
            List<TextBlock> texts = [.. list.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible)];
            TextBlock won = texts.Single(static t => t.Text == "85.000.000\u00A0₫");
            Assert.Equal(FontWeight.SemiBold, won.FontWeight);
            Assert.Equal("85.000.000 đồng", AutomationProperties.GetName(won));
            Assert.Equal(Left(view, list) + list.Bounds.Width, Left(view, won) + won.Bounds.Width, 1.0);
            Assert.Contains(texts, static t => t.Text == "Giá · 7.000.000\u00A0₫");
            Assert.DoesNotContain(texts, static t => t.Text == "7.000.000\u00A0₫");

            view.Press("CareSectionButton");
            Assert.False(bought.IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(0, 2, "")]
    [InlineData(1, 0, "Đã mua 1 lần")]
    [InlineData(3, 16, "Đã mua 3 lần")]
    [InlineData(3, 17, "")]
    public Task TheTotal_IsSaidOnlyWhenTheCardHoldsEveryClosedDeal(int won, int lost, string expected)
    {
        for (int i = 0; i < won; i++)
        {
            this._care.Deals.Add(Closed(DealOutcome.Won, 2_000_000));
        }

        for (int i = 0; i < lost; i++)
        {
            this._care.Deals.Add(Closed(DealOutcome.Lost, 9_000_000));
        }

        return this.RunAsync(async (vm, view) =>
        {
            Assert.Equal(expected, vm.CustomerCare.BoughtText);
            Assert.Equal(expected.Length > 0, view.View.FindControl<TextBlock>("CareBoughtText")!.IsEffectivelyVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    [Fact]
    public Task AFullPageStaysUnsaid_AfterOneOfItsDealsIsReopened_AndTheNextCustomerStartsAgain()
    {
        for (int i = 0; i < 20; i++)
        {
            this._care.Deals.Add(Closed(DealOutcome.Won, 2_000_000));
        }

        this._care.Deals.Add(Closed(DealOutcome.Won, 3_000_000) with { ContactId = s_otherContact });
        return this.RunAsync(async (vm, view) =>
        {
            this._care.PushDeal(this._care.Deals[0] with { Outcome = DealOutcome.Open, ClosedAtUtc = null, Version = 5 });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, vm.CustomerCare.BoughtText);

            await vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Đã mua 1 lần", vm.CustomerCare.BoughtText);
        });
    }

    [Fact]
    public Task ADealPushedBeforeTheHistoryIsRead_IsNoTotal() => this.RunAsync(
        async (vm, view) =>
        {
            this._care.PushDeal(Closed(DealOutcome.Won, 2_000_000));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(string.Empty, vm.CustomerCare.BoughtText);
            await Task.CompletedTask.ConfigureAwait(true);
        },
        loadStatus: OpStatus.Unavailable);

    [Fact]
    public Task ADealClosedWhileTheCardIsOpen_ThatFillsThePage_TakesTheTotalAway()
    {
        for (int i = 0; i < 19; i++)
        {
            this._care.Deals.Add(Closed(DealOutcome.Won, 2_000_000));
        }

        return this.RunAsync(async (vm, view) =>
        {
            Assert.Equal("Đã mua 19 lần", vm.CustomerCare.BoughtText);

            this._care.PushDeal(Closed(DealOutcome.Won, 2_000_000));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(string.Empty, vm.CustomerCare.BoughtText);
            await Task.CompletedTask.ConfigureAwait(true);
        });
    }

    // The details panel is 320 wide on the desktop; a small phone is 360.
    [Theory]
    [InlineData(320, false)]
    [InlineData(360, true)]
    public Task LongValues_AtNarrowWidths_LeaveEveryAmountWholeOnOneLine(int width, bool compact)
    {
        this._care.Deals.Add(Closed(DealOutcome.Won, 9_999_999_999_999));
        return this.RunAsync(
            async (vm, view) =>
            {
                vm.Navigation.IsCompactLayout = compact;
                view.Window.Width = width;
                view.Press("CareHistoryButton");
                List<TextBlock> amounts = [.. view.View.GetVisualDescendants().OfType<TextBlock>()
                    .Where(static t => t.IsEffectivelyVisible && t.Text == "9.999.999.999.999\u00A0₫")];
                _ = Assert.Single(amounts);
                Assert.All(amounts, amount => AssertWholeOnOneLine(view, amount, width));

                view.Press("CareEditNeedButton");
                TextBox box = view.Box("CareNeedAmountBox");
                Assert.True(Left(view, box) + box.Bounds.Width <= width);
                box.Text = "999999";
                Dispatcher.UIThread.RunJobs();
                Button suggested = Assert.Single(Suggested(view, "CareNeedSuggestions"));
                Assert.True(Left(view, suggested) + suggested.Bounds.Width <= width);
                await Task.CompletedTask.ConfigureAwait(true);
            },
            deal: Deal() with { Need = string.Concat(Enumerable.Repeat("nhu cầu ", 25)), Amount = 9_999_999_999_999 });
    }

    private static void AssertWholeOnOneLine(Card view, TextBlock amount, int width)
    {
        _ = Assert.Single(amount.TextLayout.TextLines);
        Assert.Equal(TextWrapping.NoWrap, amount.TextWrapping);
        Assert.True(amount.Bounds.Width >= amount.TextLayout.Width - 0.5);
        Assert.True(Left(view, amount) >= 0 && Left(view, amount) + amount.Bounds.Width <= width);
    }

    private static double Left(Card view, Visual visual) => visual.TranslatePoint(default, view.View)!.Value.X;

    private static double Top(Card view, Visual visual) => visual.TranslatePoint(default, view.View)!.Value.Y;

    private static List<Button> Suggested(Card view, string name)
        => [.. view.View.FindControl<ItemsControl>(name)!.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];

    private static CustomerDeal Closed(DealOutcome outcome, long amount)
        => new(
            Guid.CreateVersion7(), ChannelVmFixture.Contact, FakeCustomerCareClient.New, string.Empty, amount, outcome,
            outcome == DealOutcome.Lost ? DealLostReason.Price : DealLostReason.None, s_now.AddDays(-30), 2);

    private Task RunAsync(
        Func<WorkspaceViewModel, Card, Task> test,
        CustomerDeal? deal = null,
        CustomerTask? task = null,
        string[]? permissions = null,
        ChannelKind channel = ChannelKind.ZaloPersonal,
        DateTimeOffset? replyDeadline = null,
        OpStatus loadStatus = OpStatus.Ok,
        Guid roomStage = default,
        DateTimeOffset? roomDue = null)
        => SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            if (deal is not null)
            {
                this._care.Deals.Add(deal);
            }

            if (task is not null)
            {
                this._care.Tasks.Add(task);
            }

            this._care.LoadStatus = loadStatus;
            IWorkspaceSession session = this.CreateSession(
                permissions ?? [OmnichannelPermissions.Read, OmnichannelPermissions.Handle], channel, replyDeadline, roomStage, roomDue);
            this._session = session;
            WorkspaceViewModel vm = new(session, new UIDispatcher(), this._loc, new FakeFilePickerService(), this._time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
                CustomerCareCardView view = new() { DataContext = vm };
                Window window = new() { Width = 320, Height = 900, Content = view };
                _ = window.Themed();
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    await test(vm, new Card(window, view)).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None);

    private IWorkspaceSession CreateSession(
        string[] permissions, ChannelKind channel, DateTimeOffset? replyDeadline, Guid roomStage, DateTimeOffset? roomDue)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(permissions), withConnection: true);
        ConversationRoomItem Customer(Guid room, Guid contact, string title) => new()
        {
            RoomId = room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = channel,
            Title = title,
            ChannelContactId = contact,
            ReplyDeadlineUtc = replyDeadline,
            LastSeq = 1,
            LastActivityAtUtc = s_now,
        };
        IReadOnlyList<ConversationRoomItem> rooms = this._rooms =
        [
            Customer(ChannelVmFixture.Room, ChannelVmFixture.Contact, "Lan") with { OpenDealStageId = roomStage, TaskDueUtc = roomDue },
            Customer(s_other, s_otherContact, "Minh"),
            Customer(s_group, Guid.NewGuid(), "Nhóm") with { IsGroup = true },
            new() { RoomId = s_internal, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.Direct, Title = "Đồng nghiệp", LastSeq = 1, LastActivityAtUtc = s_now },
        ];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.CustomerCareClient.Returns(this._care);
        return session;
    }

    // What a member does with the card: every press goes through the focused control and the keyboard.
    private sealed record Card(Window Window, CustomerCareCardView View)
    {
        public CustomerTaskFormView Form()
            => (CustomerTaskFormView)this.View.FindControl<Popup>("CareTaskPopup")!.Child!;

        public Grid Folded => this.View.FindControl<Grid>("CareFoldedLine")!;

        private List<Run> FoldedRuns => [.. this.View.FindControl<TextBlock>("CareFoldedText")!.Inlines!.OfType<Run>()];

        public Run? Overdue => this.FoldedRuns[2].Text is { Length: > 0 } ? this.FoldedRuns[2] : null;

        public string FoldedText() => string.Concat(this.FoldedRuns.Select(static r => r.Text));

        public Button Button(string name) => this.View.FindControl<Button>(name)!;

        public TextBox Box(string name) => this.View.FindControl<TextBox>(name)!;

        public string Text(string name) => this.View.FindControl<TextBlock>(name)!.Text ?? string.Empty;

        public List<Button> Steps()
            => [.. this.View.FindControl<ItemsControl>("CareSteps")!.GetVisualDescendants().OfType<Button>()];

        public IEnumerable<string?> StepNames() => this.Steps().Select(static b => AutomationProperties.GetName(b));

        public IEnumerable<Button> Buttons(string content)
        {
            Control[] roots = this.View.FindControl<Popup>("CareTaskPopup")!.IsOpen
                ? [this.Form(), this.View]
                : [this.View];
            return roots.SelectMany(static r => r.GetVisualDescendants().OfType<Button>())
                .Where(b => Equals(b.Content, content) && b.IsEffectivelyVisible);
        }

        public void Press(string name) => this.Press(this.View.FindControl<Button>(name)!);

        public void Press(Button button)
        {
            Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, button.Name ?? button.Content?.ToString());
            TopLevel top = TopLevel.GetTopLevel(button)!;
            Assert.True(button.Focus(NavigationMethod.Tab));
            top.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            top.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
