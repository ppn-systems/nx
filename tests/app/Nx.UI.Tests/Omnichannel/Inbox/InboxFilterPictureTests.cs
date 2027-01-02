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
using Nx.UI.Components.Views.Filters;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>The filtered customer inbox over the fake workspace, and its pictures for a pull request.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The workspace view model disposes the fake session.")]
public sealed class InboxFilterPictureTests
{
    [Theory]
    [InlineData("desktop1440", 1440, 900, false)]
    [InlineData("phone390", 390, 844, true)]
    public async Task TheScreenAnswersTheFilters(string device, int width, int height, bool compact)
        => _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                shell.SetCompactLayout(compact);
                await shell.AttachSessionAsync(new FakeWorkspaceSession(time)).ConfigureAwait(true);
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

                    inbox.Assignee.Choices[1].SelectCommand.Execute(null);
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

                    inbox.Assignee.Choices[2].SelectCommand.Execute(null);
                    inbox.Dates.Choices[1].SelectCommand.Execute(null);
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

    private static void Settle()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}
