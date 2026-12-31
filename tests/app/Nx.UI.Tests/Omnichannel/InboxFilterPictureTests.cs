// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The filtered customer inbox of the offline Showcase, and its pictures for a pull request.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace view model disposes the showcase session.")]
public sealed class InboxFilterPictureTests
{
    [Theory]
    [InlineData("desktop1440", 1440, 900, false)]
    [InlineData("phone390", 390, 844, true)]
    public async Task TheShowcaseAnswersTheFilters(string device, int width, int height, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
            AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                shell.SetCompactLayout(compact);
                await shell.AttachSessionAsync(new ShowcaseWorkspaceSession(time)).ConfigureAwait(true);
                WorkspaceViewModel vm = shell.ActiveWorkspace!;
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                AppShellView view = new() { DataContext = shell };
                Window window = new() { Width = width, Height = height, Content = view };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                try
                {
                    Settle();
                    InboxFilterViewModel inbox = vm.ConversationList.Inbox;
                    int all = vm.ConversationList.Conversations.Count;
                    Assert.True(inbox.IsOffered);
                    ViewPictures.Save(window, $"{device}-line");

                    Button button = view.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "InboxFilterButton");
                    // A computer opens the flyout; a phone's press opens the sheet the workspace hosts.
                    if (button.Flyout is null)
                    {
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    else
                    {
                        button.Flyout.ShowAt(button);
                    }

                    Settle();
                    ViewPictures.Save(window, $"{device}-panel");

                    inbox.ChargeChoices[1].SelectCommand.Execute(null);
                    Settle();
                    ViewPictures.Save(window, $"{device}-panel-chosen");
                    InboxFilterPanelView panel = button.Flyout is Flyout flyout
                        ? (InboxFilterPanelView)flyout.Content!
                        : view.GetVisualDescendants().OfType<InboxFilterPanelView>().Single(static p => p.IsEffectivelyVisible);
                    panel.FindControl<ScrollViewer>("InboxFilterScroll")!.ScrollToEnd();
                    Settle();
                    ViewPictures.Save(window, $"{device}-panel-end");

                    button.Flyout?.Hide();
                    vm.FilterSheet.CloseCommand.Execute(null);
                    Settle();
                    Assert.True(inbox.HasChoices);
                    Assert.InRange(vm.ConversationList.Conversations.Count, 1, all - 1);
                    ViewPictures.Save(window, $"{device}-filtered");

                    inbox.ChargeChoices[2].SelectCommand.Execute(null);
                    inbox.DateChoices[1].SelectCommand.Execute(null);
                    Settle();
                    Assert.Empty(vm.ConversationList.Conversations);
                    ViewPictures.Save(window, $"{device}-nothing");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    [Theory]
    [InlineData("desktop1440", 316, false)]
    [InlineData("phone390", 390, true)]
    public async Task WithoutAnAnswer_TheDeviceRowsStayUnderTheStrip(string device, int width, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeInboxClient client = new() { Answer = static (_, _) => FakeInboxClient.Failed() };
            SectionScene scene = new(1, 3, 1, new SynchronousUIDispatcher(), inbox: client);
            await using (scene.ConfigureAwait(true))
            {
                scene.Workspace.Navigation.IsCompactLayout = compact;
                await scene.Workspace.InitializeAsync().ConfigureAwait(true);
                await scene.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                ConversationListView view = new() { DataContext = scene.Workspace };
                Window window = new() { Width = width, Height = 560, Content = view };
                _ = window.Themed();
                Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                window.Styles.Add(new StyleInclude(styles) { Source = styles });
                window.SetRenderScaling(2);
                window.Show();
                try
                {
                    scene.Workspace.ConversationList.Inbox.ChargeChoices[2].SelectCommand.Execute(null);
                    Settle();
                    Assert.True(scene.Workspace.ConversationList.Inbox.HasStrip);
                    Assert.NotEmpty(scene.Workspace.ConversationList.Conversations);
                    ViewPictures.Save(window, $"{device}-no-answer");

                    scene.Workspace.ConversationList.Inbox.PhoneChoices[1].SelectCommand.Execute(null);
                    Settle();
                    Assert.Empty(scene.Workspace.ConversationList.Conversations);
                    ViewPictures.Save(window, $"{device}-no-answer-empty");
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(true);

    private static void Settle()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}
