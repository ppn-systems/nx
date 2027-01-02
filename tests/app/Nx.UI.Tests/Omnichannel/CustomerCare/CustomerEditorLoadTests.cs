// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.CustomerCare;

/// <summary>
/// The list carries no phone number, and a save sends the phone, an empty one meaning "delete". So the editor of a
/// customer saves only once the details of that customer are loaded.
/// </summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the workspaces are disposed via await using.")]
public sealed class CustomerEditorLoadTests
{
    private const string Phone = "0900000001";
    private const string Typed = "0900000002";
    private const string OtherPhone = "0900000003";

    private static readonly Guid s_stays = Guid.Parse("01930000-0000-7000-8000-00000000e302");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e202");

    [Fact]
    public async Task SlowLoad_SaveWaitsAndThenCarriesTheNumber()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.EditCustomerNameInput = "Lan Anh";

            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            Assert.False(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Empty(h.Saved);
            // The editor joins the load that opening the conversation started.
            TaskCompletionSource<(OpStatus, string)> load = Assert.Single(h.Pending);

            load.SetResult((OpStatus.Ok, Phone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(Phone, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            Assert.Equal("Lan Anh", h.Vm.CustomerInfo.EditCustomerNameInput);
            Assert.True(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((s_other, "Lan Anh", Phone), Assert.Single(h.Saved));
        }
    }

    [Theory]
    [InlineData(OpStatus.Fault)]
    [InlineData(OpStatus.RateLimited)]
    [InlineData(null)]
    public async Task FailedLoad_SendsNothing_AndTryAgainWorks(OpStatus? failure)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.EditCustomerNameInput = "Lan Anh";
            if (failure is { } status)
            {
                h.Pending[0].SetResult((status, string.Empty));
            }
            else
            {
                h.Pending[0].SetException(new TimeoutException());
            }

            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.True(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Empty(h.Saved);

            Task retry = h.Vm.CustomerInfo.RetryCustomerDetailsCommand.ExecuteAsync(null);
            Assert.False(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
            h.Pending[1].SetResult((OpStatus.Ok, Phone));
            await retry.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(Phone, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((s_other, "Lan Anh", Phone), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task OpeningTheEditorAfterAFailedLoad_LoadsAgain()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Pending[0].SetResult((OpStatus.Fault, string.Empty));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            Assert.Equal(2, h.Pending.Count);
            Assert.False(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
        }
    }

    [Theory]
    [InlineData(Typed, Typed)]
    [InlineData("", Phone)]
    public async Task LoadEndingWhileEditing_FillsOnlyAnUntouchedNumber(string typed, string expected)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            // Typed and then erased is untouched: the member never saw a number to erase.
            h.Vm.CustomerInfo.EditCustomerPhoneInput = "1";
            h.Vm.CustomerInfo.EditCustomerPhoneInput = typed;

            h.Pending[0].SetResult((OpStatus.Ok, Phone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(expected, h.Vm.CustomerInfo.EditCustomerPhoneInput);
        }
    }

    [Fact]
    public async Task ShownNumberEmptiedOnPurpose_IsDeleted()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            Assert.Equal(Phone, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            h.Vm.CustomerInfo.EditCustomerPhoneInput = string.Empty;

            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal((s_other, "Mai", string.Empty), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task AnotherConversationOpenedDuringTheLoad_ItsEditorHoldsItsOwnData()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Hold = false;
            await h.Vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            h.Pending[0].SetResult((OpStatus.Ok, OtherPhone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(Phone, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            Assert.Equal(Phone, h.Vm.CustomerInfo.CustomerPhone);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal((ChannelVmFixture.Room, "Lan", Phone), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task SecondEditAfterASave_HoldsTheSavedNumber()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.EditCustomerPhoneInput = Typed;
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            int loads = h.Loads;

            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            Assert.Equal(Typed, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            Assert.True(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            Assert.Equal(loads, h.Loads);
        }
    }

    [Fact]
    public async Task LaterLoadThatFails_EndsTheRightToSave()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Pending[0].SetResult((OpStatus.Fault, string.Empty));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            // What an earlier opening loaded may be old by now.
            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task ReloadWhileEditing_FillsTheUntouchedNumberAgain()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Pending[0].SetResult((OpStatus.Ok, Phone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Task started = h.NextLoadAsync();
            Task reload = h.Vm.SyncWorkspaceAsync();
            try
            {
                await started.ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                Assert.Fail($"reload={reload.Status} {reload.Exception} active={h.Vm.Room.ActiveRoomId} loads={h.Loads} rooms={h.Vm.ConversationList.Conversations.Count} hold={h.Hold}");
            }

            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            h.Pending[1].SetResult((OpStatus.Ok, OtherPhone));
            await reload.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(OtherPhone, h.Vm.CustomerInfo.EditCustomerPhoneInput);
        }
    }

    [Fact]
    public async Task EditorOfACustomerStillLoading_TakesTheRightToSaveOffTheButton()
    {
        // The same name as the other customer, so that no input changes what the button depends on.
        Harness h = await Harness.CreateAsync(otherName: "Lan").ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task first = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Hold = false;
            await h.Vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.CancelEditCustomerInfoCommand.Execute(null);
            bool shown = h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null);
            Assert.True(shown);
            h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecuteChanged += (_, _)
                => shown = h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null);

            // Opening it again joins the request that is still out.
            int loads = h.Loads;
            Task again = h.Vm.SelectRoomAsync(s_other);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            Assert.False(shown);
            Assert.Equal(loads, h.Loads);
            h.Pending[0].SetResult((OpStatus.Ok, Phone));
            await first.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await again.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(null, null, "Mai Anh", Phone)]
    [InlineData("Lan Anh", null, "Lan Anh", Phone)]
    [InlineData(null, Typed, "Mai Anh", Typed)]
    public async Task PushIntoAnOpenEditor_FillsOnlyUntouchedInputs(string? typedName, string? typedPhone, string name, string phone)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(string.Empty).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.EditCustomerNameInput = typedName ?? h.Vm.CustomerInfo.EditCustomerNameInput;
            h.Vm.CustomerInfo.EditCustomerPhoneInput = typedPhone ?? h.Vm.CustomerInfo.EditCustomerPhoneInput;

            // Twice: an input that followed one push still counts as untouched for the next.
            h.Push(s_other, "Mai An", OtherPhone);
            h.Push(s_other, "Mai Anh", Phone);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal((s_other, name, phone), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task PushOfAnotherConversation_LeavesTheOpenEditor()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            h.Push(ChannelVmFixture.Room, "Lan Anh", OtherPhone);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal((s_other, "Mai", Phone), Assert.Single(h.Saved));
        }
    }

    [Fact]
    public async Task MergeWhileALoadIsOut_AsksForTheNewContact_AndTheOldAnswerChangesNothing()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            Task started = h.NextLoadAsync();
            h.Merge(s_other);
            await started.ConfigureAwait(true);
            h.Pending[0].SetResult((OpStatus.Ok, Phone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(2, h.Pending.Count);
            Assert.Equal(string.Empty, h.Vm.CustomerInfo.CustomerPhone);
            Assert.Equal(string.Empty, h.Vm.CustomerInfo.EditCustomerPhoneInput);
            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            // The request for the contact that stays is still out.
            Assert.False(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
        }
    }

    [Fact]
    public async Task OpeningThatEndsAfterAMerge_DoesNotBringBackTheContactItStartedWith()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = h.HoldMembers();
            Task open = h.OpenOtherAsync(Phone);
            h.Merge(s_other);

            members.SetResult([]);
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(Phone, h.Vm.CustomerInfo.CustomerPhone);
            h.Vm.CustomerInfo.EditCustomerNameInput = "Mai Anh";
            Assert.True(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task SaveRefusedAfterTheListMovedTheCustomer_PutsNoOldNumberBack()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Vm.CustomerInfo.EditCustomerPhoneInput = string.Empty;
            TaskCompletionSource<OpStatus> answer = new();
            h.UpdateAnswer = answer.Task;
            Task save = h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);

            h.ListMerged(s_other);
            answer.SetResult(OpStatus.Fault);
            await save.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal(string.Empty, h.Vm.CustomerInfo.CustomerPhone);
        }
    }

    [Fact]
    public async Task ListThatMovedTheCustomer_EndsTheRightToSaveAtOnce()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.OpenOtherAsync(Phone).ConfigureAwait(true);
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            Assert.True(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));

            h.ListMerged(s_other);

            Assert.False(h.Vm.CustomerInfo.SaveCustomerInfoCommand.CanExecute(null));
            Assert.True(h.Vm.CustomerInfo.HasCustomerDetailsLoadFailed);
            await h.Vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Empty(h.Saved);
        }
    }

    [Fact]
    public async Task CancellingAfterTheLoadEnded_ShowsTheLoadedNumber()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
            h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            h.Pending[0].SetResult((OpStatus.Ok, Phone));
            await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            h.Vm.CustomerInfo.CancelEditCustomerInfoCommand.Execute(null);

            Assert.Equal(Phone, h.Vm.CustomerInfo.CustomerPhone);
        }
    }

    [Fact]
    public async Task View_ShowsTheWaitingButton_TheFailureLine_AndTryAgain()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                Harness h = await Harness.CreateAsync().ConfigureAwait(true);
                await using (h.Vm.ConfigureAwait(true))
                {
                    Task open = (await h.OpenOtherHeldAsync().ConfigureAwait(true)).Open;
                    ConversationDetailsView view = new() { DataContext = h.Vm, Width = DetailsPaneWidths.Panel };
                    Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 900, Content = view });
                    window.Show();
                    try
                    {
                        h.Vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                        Render();
                        string line = h.Vm.L.OmnichannelCustomerDetailsLoadFailed;
                        Button save = view.GetVisualDescendants().OfType<Button>()
                            .Single(b => ReferenceEquals(b.Command, h.Vm.CustomerInfo.SaveCustomerInfoCommand));

                        Assert.True(save.IsEffectivelyVisible);
                        Assert.False(save.IsEffectivelyEnabled);
                        Assert.DoesNotContain(Shown(view), t => t == line);

                        h.Pending[0].SetResult((OpStatus.Fault, string.Empty));
                        await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                        Render();

                        Assert.False(save.IsEffectivelyEnabled);
                        Assert.Contains(Shown(view), t => t == line);
                        Button retry = view.GetVisualDescendants().OfType<Button>()
                            .Single(b => ReferenceEquals(b.Command, h.Vm.CustomerInfo.RetryCustomerDetailsCommand));
                        Assert.True(retry.IsEffectivelyVisible);
                        Assert.Contains(Shown(retry), t => t == h.Vm.L.OmnichannelCustomerDetailsRetry);
                        Assert.NotEqual(nameof(LocalizationService.OmnichannelCustomerDetailsRetry), h.Vm.L.OmnichannelCustomerDetailsRetry);
                        Assert.NotEqual(nameof(LocalizationService.OmnichannelCustomerDetailsLoadFailed), line);

                        retry.Command!.Execute(null);
                        h.Pending[1].SetResult((OpStatus.Ok, Phone));
                        Render();

                        Assert.True(save.IsEffectivelyEnabled);
                        Assert.False(retry.IsEffectivelyVisible);
                        Assert.DoesNotContain(Shown(view), t => t == line);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static void Render()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static string?[] Shown(Control root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    private sealed record Held(Task Open);

    // Two customers whose rows carry no phone. A held load ends only when the test ends it.
    private sealed class Harness
    {
        public WorkspaceViewModel Vm { get; private set; } = null!;

        private IWorkspaceSession Session { get; set; } = null!;

        public bool Hold { get; set; }

        public int Loads { get; private set; }

        public List<TaskCompletionSource<(OpStatus, string)>> Pending { get; } = [];

        public List<(Guid Room, string Name, string Phone)> Saved { get; } = [];

        public Task<OpStatus> UpdateAnswer { get; set; } = Task.FromResult(OpStatus.Ok);

        private string _otherPhone = Phone;

        private ConversationRoomItem[] _rooms = [];

        private TaskCompletionSource? _started;

        public static async Task<Harness> CreateAsync(string otherName = "Mai")
        {
            Harness h = new();
            IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            ConversationRoomItem room = Assert.Single(await session.LoadRoomsAsync(CancellationToken.None).ConfigureAwait(true));
            ConversationRoomItem first = room with { ContactName = "Lan", CustomerHandle = string.Empty };
            ConversationRoomItem second = first with { RoomId = s_other, Title = otherName, ContactName = otherName };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, second]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, second]));
            // Without it a sync stops before it reaches the open conversation.
            _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => h.LoadAsync(call.Arg<Guid>()));
            _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    h.Saved.Add((call.ArgAt<Guid>(0), call.ArgAt<string>(1), call.ArgAt<string>(2)));
                    return h.UpdateAnswer;
                });
            h.Session = session;
            h._rooms = [first, second];
            h.Vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
            return h;
        }

        // The next opening stays at its read of the members until the test ends it.
        public TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> HoldMembers()
        {
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = this.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(members.Task);
            return members;
        }

        // Returns once the request is out; the opening itself stays unfinished until the test ends the load.
        public async Task<Held> OpenOtherHeldAsync()
        {
            this.Hold = true;
            Task started = this.NextLoadAsync();
            Task open = this.Vm.SelectRoomAsync(s_other);
            await started.ConfigureAwait(true);
            return new Held(open);
        }

        // What a changed contact does: the session raises the conversation with its new values.
        public void Push(Guid roomId, string name, string phone)
            => this.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(
                _rooms.Single(r => r.RoomId == roomId) with { Title = name, ContactName = name, CustomerHandle = phone });

        // The conversation the server pushes once its customer was merged into another contact.
        public void Merge(Guid roomId)
            => this.Session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Merged(_rooms.Single(r => r.RoomId == roomId)));

        // The same seen only by a reload of the list, which opens nothing again.
        public void ListMerged(Guid roomId)
        {
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(
                [.. _rooms.Select(r => r.RoomId == roomId ? Merged(r) : r)]));
            this.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        }

        private static ConversationRoomItem Merged(ConversationRoomItem room)
            => room with { ChannelContactId = s_stays, CustomerHandle = string.Empty };

        public Task NextLoadAsync()
        {
            _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        public Task OpenOtherAsync(string phone)
        {
            _otherPhone = phone;
            return this.Vm.SelectRoomAsync(s_other);
        }

        private Task<(OpStatus, string)> LoadAsync(Guid roomId)
        {
            this.Loads++;
            if (!this.Hold)
            {
                return Task.FromResult((OpStatus.Ok, roomId == s_other ? _otherPhone : Phone));
            }

            TaskCompletionSource<(OpStatus, string)> load = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this.Pending.Add(load);
            _ = _started?.TrySetResult();
            return load.Task;
        }
    }
}
