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
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The export of a customer's data, from the menu of the details pane to the packet client, through the real session.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions and view models are disposed via await using.")]
public sealed class CustomerExportTests
{
    private const string Permission = "compliance.export";

    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_secondCustomer = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly Guid s_group = Guid.Parse("01930000-0000-7000-8000-00000000e004");
    private static readonly Guid s_groupContact = Guid.Parse("01930000-0000-7000-8000-00000000e014");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000e012");
    private static readonly Guid s_secondContact = Guid.Parse("01930000-0000-7000-8000-00000000e013");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheMenuEntry_AsksOnceAndSaysTheServerTookIt(bool compact)
        => RunAsync(compact, [Permission], async stage =>
        {
            TaskCompletionSource<(OpStatus, Guid)> answer = new();
            _ = stage.Compliance.CreateDataSubjectRequestAsync(default, default, default, default!, default).ReturnsForAnyArgs(answer.Task);
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);

            stage.ChooseEntry(compact ? "customer-export-menu-phone" : "customer-export-menu-desktop");
            ViewPictures.Save(stage.Window, compact ? "customer-export-phone" : "customer-export-desktop");

            Assert.Equal("Xuất dữ liệu khách", stage.Export.EntryText);
            Assert.True(stage.DialogView.IsEffectivelyVisible);
            Assert.Contains("cổng quản trị", stage.Named<TextBlock>("CustomerExportExplanation").Text, StringComparison.Ordinal);
            Assert.False(stage.Named<TextBlock>("CustomerExportStatus").IsVisible);
            Assert.Empty(stage.Compliance.ReceivedCalls());

            stage.Press(stage.Named<Button>("CustomerExportConfirm"));
            Task sending = stage.Export.ConfirmCommand.ExecutionTask!;

            Assert.False(stage.Named<Button>("CustomerExportConfirm").IsEffectivelyEnabled);
            Assert.Equal("Đang gửi yêu cầu…", stage.Named<TextBlock>("CustomerExportStatus").Text);
            // Neither a second tap nor closing and opening again sends another request.
            await stage.Export.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
            stage.Press(stage.Named<Button>("CustomerExportClose"));
            stage.ChooseEntry();
            Assert.False(stage.Named<Button>("CustomerExportConfirm").IsEffectivelyEnabled);
            await stage.Export.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await stage.Compliance.Received(1)
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.ContactExport, Guid.Empty, s_contact, string.Empty, Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
            _ = Assert.Single(stage.Compliance.ReceivedCalls());

            answer.SetResult((OpStatus.Ok, Guid.Empty));
            await sending.WaitAsync(s_wait).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Đã nhận yêu cầu. Nếu đồng nghiệp đã yêu cầu trước và tệp đang được tạo, chỉ người đó tải được tệp.", stage.Named<TextBlock>("CustomerExportStatus").Text);
            Assert.False(stage.Named<Button>("CustomerExportConfirm").IsEffectivelyVisible);
            Assert.False(stage.Export.ConfirmCommand.CanExecute(null));
        });

    [Theory]
    [InlineData(OpStatus.Forbidden, "Bạn không có quyền xuất dữ liệu khách.")]
    [InlineData(OpStatus.NotFound, "Không tìm thấy khách này.")]
    [InlineData(OpStatus.Conflict, "Dữ liệu của khách này đã được xóa nên không xuất được.")]
    [InlineData(OpStatus.Unavailable, "Không gửi được yêu cầu. Hãy thử lại.")]
    public Task ARefusal_SaysWhy_AndCanBeAskedAgain(OpStatus status, string expected)
        => RunAsync(false, [Permission], async stage =>
        {
            _ = stage.Compliance.CreateDataSubjectRequestAsync(default, default, default, default!, default)
                .ReturnsForAnyArgs((status, Guid.Empty));
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            stage.ChooseEntry();

            stage.Press(stage.Named<Button>("CustomerExportConfirm"));

            Assert.Equal(expected, stage.Named<TextBlock>("CustomerExportStatus").Text);
            Assert.True(stage.Named<Button>("CustomerExportConfirm").IsEffectivelyEnabled);
        });

    [Fact]
    public Task ARateLimit_AndACallThatThrows_AreSaidToo()
        => RunAsync(false, [Permission], async stage =>
        {
            _ = stage.Compliance.CreateDataSubjectRequestAsync(default, default, default, default!, default)
                .ReturnsForAnyArgs(
                    _ => Task.FromResult((OpStatus.RateLimited, Guid.Empty)),
                    _ => Task.FromException<(OpStatus, Guid)>(new InvalidOperationException("lost")));
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            stage.ChooseEntry();

            stage.Press(stage.Named<Button>("CustomerExportConfirm"));
            Assert.Equal(stage.Workspace.L.RateLimitedNotice, stage.Export.StatusText);

            stage.Press(stage.Named<Button>("CustomerExportConfirm"));
            Assert.Equal("Không gửi được yêu cầu. Hãy thử lại.", stage.Export.StatusText);
            Assert.False(stage.Export.IsSending);
        });

    [Fact]
    public Task AnotherCustomer_ClosesTheConfirmation_AndTheFirstAnswerIsNotShownForThem()
        => RunAsync(false, [Permission], async stage =>
        {
            TaskCompletionSource<(OpStatus, Guid)> first = new();
            _ = stage.Compliance.CreateDataSubjectRequestAsync(default, default, default, default!, default)
                .ReturnsForAnyArgs(first.Task, Task.FromResult((OpStatus.Ok, Guid.Empty)));
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            stage.ChooseEntry();
            stage.Press(stage.Named<Button>("CustomerExportConfirm"));
            Task sending = stage.Export.ConfirmCommand.ExecutionTask!;

            await stage.Workspace.SelectRoomAsync(s_secondCustomer).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            Assert.False(stage.Export.IsOpen);

            stage.ChooseEntry();
            first.SetResult((OpStatus.Forbidden, Guid.Empty));
            await sending.WaitAsync(s_wait).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            Assert.False(stage.Export.HasStatusText);

            stage.Press(stage.Named<Button>("CustomerExportConfirm"));
            Assert.True(stage.Export.IsRequested);
            _ = await stage.Compliance.Received(1)
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.ContactExport, Guid.Empty, s_secondContact, string.Empty, Arg.Any<CancellationToken>())
                .ConfigureAwait(true);
        });

    [Fact]
    public Task WithoutTheRight_TheDetailsHaveNoEntry()
        => RunAsync(false, ["compliance.oversee.read"], async stage =>
        {
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);

            Assert.False(stage.Export.CanOffer);
            Assert.False(stage.More.IsVisible);
            stage.Export.OpenCommand.Execute(null);
            Assert.False(stage.Export.IsOpen);
        });

    [Fact]
    public Task TheRightWithoutAnAdministratorsRank_OffersNothing_AndGainingTheRankOffersIt()
        => RunAsync(false, [Permission], async stage =>
        {
            stage.SetAdministrator(false);
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            Assert.False(stage.More.IsVisible);
            stage.Export.OpenCommand.Execute(null);
            Assert.False(stage.Export.IsOpen);

            stage.SetAdministrator(true);

            Assert.True(stage.More.IsVisible);
        });

    [Fact]
    public Task ARightTakenWhileConnected_RemovesTheEntry_AndClosesTheConfirmation()
        => RunAsync(false, [Permission], async stage =>
        {
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            stage.ChooseEntry();
            Assert.True(stage.Export.IsOpen);

            stage.SetPermissions([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]);

            Assert.False(stage.Export.IsOpen);
            Assert.False(stage.More.IsVisible);

            stage.SetPermissions([OmnichannelPermissions.Read, OmnichannelPermissions.Handle, Permission]);

            Assert.True(stage.More.IsVisible);
        });

    [Fact]
    public Task AColleaguesRoom_OffersNoExport_AndLeavingACustomerForItClosesTheConfirmation()
        => RunAsync(false, [Permission], async stage =>
        {
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            Assert.True(stage.More.IsEffectivelyVisible);
            stage.ChooseEntry();
            List<string?> changed = [];
            stage.Export.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            await stage.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            await stage.Workspace.SelectRoomAsync(s_internal).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            Assert.False(stage.Export.IsOpen);
            Assert.False(stage.Export.CanOffer);
            Assert.Contains(nameof(CustomerExportViewModel.CanOffer), changed);
        });

    [Fact]
    public Task ACustomersGroup_OffersNoExport()
        => RunAsync(false, [Permission], async stage =>
        {
            await stage.OpenCustomerAsync(s_group).ConfigureAwait(true);

            Assert.False(stage.Export.CanOffer);
            Assert.False(stage.More.IsVisible);
        });

    [Fact]
    public async Task TheOfflineShowcase_OffersTheExport()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession showcase = new(time);
        await using (showcase.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                ConversationRoomItem room = (await showcase.LoadRoomsAsync().ConfigureAwait(true))
                    .First(static r => r is { Kind: ConversationKind.ExternalCustomer, IsGroup: false, IsHidden: false });
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);

                Assert.False(vm.CustomerInfo.Export.CanOffer);
                showcase.SetOrganizationAdmin(true);
                Assert.True(vm.CustomerInfo.Export.CanOffer);
                vm.CustomerInfo.Export.OpenCommand.Execute(null);
                await vm.CustomerInfo.Export.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.CustomerInfo.Export.IsRequested);
            }
        }
    }

    [Fact]
    public Task TheLanguageChanging_RewritesTheTexts_UntilTheWorkspaceIsGone()
        => RunAsync(false, [Permission], async stage =>
        {
            await stage.OpenCustomerAsync(s_customer).ConfigureAwait(true);
            CustomerExportViewModel export = stage.Export;
            int told = 0;
            export.PropertyChanged += (_, _) => told++;

            stage.Localization.Locale = AppLocale.English;

            Assert.True(told > 0);
            Assert.Equal("Export customer data", export.EntryText);

            stage.Workspace.CustomerInfo.Dispose();
            told = 0;
            stage.Localization.Locale = AppLocale.Vietnamese;
            Assert.Equal(0, told);
        });

    private static async Task RunAsync(bool compact, string[] permissions, Func<Stage, Task> test)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SessionHarness h = Harness(permissions);
                await using (h.ConfigureAwait(true))
                {
                    h.PushOrganizationAdmin(true);
                    LocalizationService localization = new() { Locale = AppLocale.Vietnamese };
                    AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false, localization: localization);
                    // The shell hears the width first, as in the app: it tells the workspace.
                    shell.SetCompactLayout(compact);
                    await shell.AttachSessionAsync(h.Session).ConfigureAwait(true);
                    WorkspaceView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 1200, Height = 844, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        await test(new Stage(h, h.Socket.Compliance, localization, shell.ActiveWorkspace!, view, window)).ConfigureAwait(true);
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

    private static SessionHarness Harness(string[] permissions)
    {
        SessionHarness h = new([OmnichannelPermissions.Read, OmnichannelPermissions.Handle, .. permissions]);
        _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncRoomsOutcome(OpStatus.Ok, [new ChatRoomSummarySnapshot(s_internal, RoomKind.PrivateChannel, "Nội bộ", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 0, 0, 0, 0)]));
        _ = h.Socket.Messages.SyncRoomAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(new SyncRoomOutcome(OpStatus.Ok, false, []));
        _ = h.Socket.Rooms.ListRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<RoomMemberSnapshot>)[]));
        _ = h.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<RoomBoardItemSnapshot>)[]));
        // The sales-care card stands in the same pane, so it is answered too.
        _ = h.Socket.Deals.ListDealStagesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new ListDealStagesOutcome(OpStatus.Ok, [new DealStageSnapshot(Guid.CreateVersion7(), "Mới hỏi", 0xFF3B82F6, 0, false)]));
        _ = h.Socket.Deals.GetContactDealsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new ContactDealsOutcome(OpStatus.Ok, []));
        _ = h.Socket.FollowUps.GetFollowUpsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new GetFollowUpsOutcome(OpStatus.Ok, null, []));
        _ = h.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new GetChannelContactOutcome(OpStatus.NotFound, null));
        _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer, contact: s_contact), ChannelSnapshots.Conv(s_secondCustomer, contact: s_secondContact),
                ChannelSnapshots.Conv(s_group, contact: s_groupContact) with { Kind = ChannelConversationKind.Group }]));
        _ = h.Socket.ChannelMessages.SyncConversationAsync(default, default, default, default)
            .ReturnsForAnyArgs(new SyncConversationOutcome(OpStatus.Ok, false, 0, []));
        _ = h.Socket.Members.DirectoryPageAsync().Returns(NameDirectory.Page((OpStatus.Ok, [])));
        _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        _ = h.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(OpStatus.Ok, []));
        _ = h.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
        return h;
    }

    private sealed record Stage(SessionHarness Harness, IComplianceSocketClient Compliance, LocalizationService Localization, WorkspaceViewModel Workspace, WorkspaceView View, Window Window)
    {
        public CustomerExportViewModel Export => this.Workspace.CustomerInfo.Export;

        public CustomerExportModalView DialogView => this.View.GetVisualDescendants().OfType<CustomerExportModalView>().Single();

        public Button More => this.View.GetVisualDescendants().OfType<OmnichannelQuickActionsView>()
            .SelectMany(static actions => actions.GetVisualDescendants().OfType<Button>())
            .Single(static button => button.Name == "CustomerMoreActions");

        public T Named<T>(string name)
            where T : Control
            => this.DialogView.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        public void SetAdministrator(bool isAdministrator)
        {
            this.Harness.PushOrganizationAdmin(isAdministrator);
            Dispatcher.UIThread.RunJobs();
        }

        public void SetPermissions(string[] nodes)
        {
            this.Harness.PushMemberPermissions(nodes);
            Dispatcher.UIThread.RunJobs();
        }

        public async Task OpenCustomerAsync(Guid conversationId)
        {
            await this.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await this.Workspace.SelectRoomAsync(conversationId).ConfigureAwait(true);
            if (!(this.Workspace.Navigation.IsCompactLayout ? this.Workspace.Navigation.IsMobileDetailsOpen : this.Workspace.Navigation.IsDetailsPaneOpen))
            {
                this.Workspace.ToggleDetailsPaneCommand.Execute(null);
            }

            Dispatcher.UIThread.RunJobs();
        }

        public void ChooseEntry(string? menuPicture = null)
        {
            Button more = this.More;
            this.Press(more);
            MenuItem entry = Assert.Single(((MenuFlyout)more.Flyout!).Items.OfType<MenuItem>());
            Assert.Equal(this.Export.EntryText, entry.Header);
            if (menuPicture is not null)
            {
                ViewPictures.Save(this.Window, menuPicture);
            }

            Assert.True(entry.Focus(NavigationMethod.Directional));
            this.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        public void Press(Button button)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.Focus(NavigationMethod.Tab));
            this.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
