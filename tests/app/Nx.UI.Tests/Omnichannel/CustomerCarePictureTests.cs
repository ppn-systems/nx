// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Platform;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The card and the list marks of the showcase customers, in every state, and their pictures for a pull request.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace view model disposes the showcase session.")]
public sealed class CustomerCarePictureTests
{
    private static readonly Guid s_withDeal = Guid.Parse("01930000-0000-7000-8000-000000002001");
    private static readonly Guid s_overdue = Guid.Parse("01930000-0000-7000-8000-000000002002");

    [Theory]
    [InlineData("desktop", 320, false)]
    [InlineData("phone390", 390, true)]
    [InlineData("phone360", 360, true)]
    public async Task EveryState_OfTheShowcaseCustomers_IsOnTheCard(string device, int width, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(new ShowcaseWorkspaceSession(time), new UIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_withDeal).ConfigureAwait(true);
                OverviewPaneView pane = new() { DataContext = vm };
                Window window = new() { Width = width, Height = 800, Content = new ScrollViewer { Content = pane } };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    CustomerCareViewModel care = vm.CustomerCare;
                    Assert.True(care.HasOpenDeal);
                    Assert.True(care.HasTask);
                    ViewPictures.Save(window, $"{device}-open-deal");

                    care.EditNeedCommand.Execute(null);
                    care.AmountInput = "45";
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(3, care.AmountSuggestions.Count);
                    ViewPictures.Save(window, $"{device}-typing");
                    care.CancelEditorCommand.Execute(null);

                    string need = care.NeedText;
                    care.EditNeedCommand.Execute(null);
                    care.NeedInput = string.Empty;
                    await care.SaveNeedCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(care.ShowNeed);
                    Assert.True(care.ShowAmount);
                    ViewPictures.Save(window, $"{device}-amount-only");
                    care.EditNeedCommand.Execute(null);
                    care.NeedInput = need;
                    await care.SaveNeedCommand.ExecuteAsync(null).ConfigureAwait(true);

                    vm.Room.DetailsDrawer.ToggleCareCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(care.HasFoldedLine);
                    ViewPictures.Save(window, $"{device}-folded");
                    vm.Room.DetailsDrawer.ToggleCareCommand.Execute(null);

                    care.AddTaskCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(care.TaskForm.IsOpen);
                    ViewPictures.Save(window, $"{device}-task-form");
                    care.TaskForm.DismissCommand.Execute(null);

                    care.AskWonCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(care.IsWinning);
                    ViewPictures.Save(window, $"{device}-order");

                    care.AskLostCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(5, care.Reasons.Count);
                    ViewPictures.Save(window, $"{device}-not-buying");
                    care.CancelEditorCommand.Execute(null);

                    care.ToggleHistoryCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.NotEmpty(care.History);
                    Assert.True(care.HasBought);
                    ViewPictures.Save(window, $"{device}-history");

                    await vm.SelectRoomAsync(s_overdue).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(care.HasOpenDeal);
                    Assert.True(care.IsTaskOverdue);
                    ViewPictures.Save(window, $"{device}-overdue-no-deal");

                    vm.Room.DetailsDrawer.ToggleCareCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.NotEmpty(care.FoldedOverdueTask);
                    ViewPictures.Save(window, $"{device}-folded-overdue");
                    vm.Room.DetailsDrawer.ToggleCareCommand.Execute(null);

                    await care.FinishTaskCommand.ExecuteAsync(null).ConfigureAwait(true);
                    care.TaskForm.DismissCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(care.OffersTask);
                    ViewPictures.Save(window, $"{device}-no-deal");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    [Theory]
    [InlineData("desktop", 320, false)]
    [InlineData("phone360", 360, true)]
    public async Task TheCustomerList_ShowsTheStepDotAndTheBell(string device, int width, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(new ShowcaseWorkspaceSession(time), new UIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                vm.Navigation.IsCompactLayout = compact;
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ConversationListView list = new() { DataContext = vm };
                Window window = new() { Width = width, Height = 640, Content = list };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    ObservableRangeList<ConversationListItemViewModel> rows = vm.ConversationList.Conversations;
                    Assert.True(rows.Single(r => r.RoomId == s_withDeal).HasStage);
                    Assert.True(rows.Single(r => r.RoomId == s_withDeal).HasTaskBell);
                    Assert.False(rows.Single(r => r.RoomId == s_withDeal).IsTaskOverdue);
                    Assert.True(rows.Single(r => r.RoomId == s_overdue).IsTaskOverdue);
                    ViewPictures.Save(window, $"{device}-list");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);
}
