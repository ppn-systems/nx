// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;
using Xunit.Abstractions;

namespace Nx.UI.Tests.Shell;

/// <summary>The details page of a group and of a customer, on a phone and beside a desktop conversation.</summary>
[Collection("Headless")]
public sealed class PhoneDetailsHeadlessTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(320, false, 0)]
    [InlineData(360, false, 0)]
    [InlineData(390, false, 0)]
    [InlineData(360, false, 1)]
    [InlineData(320, true, 0)]
    [InlineData(360, true, 0)]
    [InlineData(390, true, 0)]
    [InlineData(360, true, 1)]
    public Task OnAPhone_WhatAFingerTaps_IsLargeEnough_AndItsWordsFit(int width, bool customer, int language)
        => RunAsync(width, language, customer, (window, details) =>
        {
            Button[] buttons = [.. details.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];
            foreach (Button b in buttons)
            {
                output.WriteLine($"{b.GetType().Name} {b.Name} [{string.Join(' ', b.Classes)}] {b.Bounds.Width}x{b.Bounds.Height}");
            }

            Button[] touched = [.. buttons.Where(IsTouched)];
            Assert.Contains(touched, static b => b.Name == "DetailsHeaderBackButton");
            Assert.Contains(touched, static b => b.Classes.Contains("quick"));
            Assert.All(touched.OfType<SectionHeaderButton>().Where(static b => b.Classes.Contains("section-header")), static b => Assert.True(b.Bounds.Height >= 48, $"{b.Title} is {b.Bounds.Height} high"));
            Assert.All(
                touched.OfType<SectionHeaderButton>().Where(static b => b.Classes.Contains("section-header")),
                static b => Assert.Equal(16, Title(b).FontSize));
            Assert.All(touched, static b => Assert.True(
                b.Bounds.Width >= 44 && b.Bounds.Height >= 44, $"{b.Name} [{string.Join(' ', b.Classes)}] is {b.Bounds.Size}"));
            Assert.All(
                touched.SelectMany(static b => b.GetVisualDescendants().OfType<TextBlock>()).Where(static t => t.IsEffectivelyVisible),
                static t => Assert.True(t.FontSize >= 12, $"{t.Text} is {t.FontSize}"));

            // A quick action's label has one line, and all of it shows.
            TextBlock[] labels = [.. details.GetVisualDescendants().OfType<TextBlock>()
                .Where(static t => t.Classes.Contains("quick-label") && t.IsEffectivelyVisible)];
            Assert.NotEmpty(labels);
            Assert.All(labels, static label =>
            {
                FormattedText whole = new(
                    label.Text!, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(label.FontFamily, label.FontStyle, label.FontWeight), label.FontSize, Brushes.Black);
                Assert.True(whole.Width <= label.Bounds.Width + 0.5, $"{label.Text} needs {whole.Width} of {label.Bounds.Width}");
                _ = Assert.Single(label.TextLayout.TextLines);
            });

            // Nothing leaves the screen, and there is one way to edit.
            Assert.All(touched, b =>
            {
                double left = b.TranslatePoint(default, window)!.Value.X;
                Assert.True(left >= 0 && left + b.Bounds.Width <= window.ClientSize.Width + 0.5, $"{b.Name} is at {left}");
            });
            Assert.True(details.GetVisualDescendants().OfType<PathIcon>().Count(IsPencil) <= 1);
        });

    [Fact]
    public Task OnADesktop_TheDetailsPanel_KeepsItsSizes()
        => RunAsync(1366, language: 0, customer: false, static (_, details) =>
        {
            Button[] buttons = [.. details.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];
            TextBlock[] labels = [.. details.GetVisualDescendants().OfType<TextBlock>()
                .Where(static t => t.Classes.Contains("quick-label") && t.IsEffectivelyVisible)];
            Assert.NotEmpty(labels);
            Assert.All(labels, static t => Assert.Equal(11, t.FontSize));
            Assert.All(
                details.GetVisualDescendants().OfType<Border>().Where(static b => b.Classes.Contains("quick-circle") && b.IsEffectivelyVisible),
                static b => Assert.Equal(36, b.Bounds.Width));
            SectionHeaderButton[] sections = [.. buttons.OfType<SectionHeaderButton>()];
            Assert.NotEmpty(sections);
            Assert.All(sections, static b => Assert.Equal(13.5, Title(b).FontSize));
            Assert.DoesNotContain(buttons, static b => b.Name is "DetailsHeaderEditButton" or "CompactMembersRow" or "CompactBoardRow");
        });

    /// <summary>
    /// The customer record shows the merge block and the assignee section without the details panel around them: their
    /// desktop sizes are their own.
    /// </summary>
    [Fact]
    public Task OnADesktop_TheMergeBlockAndTheAssignees_HaveTheirSizes_AlsoOutsideThePanel()
        => RunAsync(1366, language: 0, customer: true, static (window, details) =>
        {
            ViewModels.Workspace.WorkspaceViewModel vm = (ViewModels.Workspace.WorkspaceViewModel)details.DataContext!;
            vm.Room.DetailsDrawer.IsAssigneeExpanded = true;
            foreach (Control host in (Control[])[details, new CustomerRecordView { DataContext = vm }])
            {
                if (host != details)
                {
                    window.Content = host;
                    Pump();
                    // The record hides what it has no customer for; a hidden part is never laid out.
                    foreach (Control part in host.GetLogicalDescendants().OfType<Control>().ToArray())
                    {
                        part.IsVisible = true;
                    }

                    Pump();
                }

                Sizes(host, "merge-label", 12);
                Sizes(host, "merge-meta", 11, mayBeNone: true);
                Sizes(host, "merge-notice", 11.5);
                Sizes(host, "assignee-name", 12.5);
                Sizes(host, "assign-error", 11.5);
                TextBlock[] actions = [.. host.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("assign-action"))
                    .SelectMany(static b => b.GetVisualDescendants().OfType<TextBlock>())];
                Assert.NotEmpty(actions);
                Assert.All(actions, static t => Assert.Equal(11.5, t.FontSize));
            }
        });

    private static void Sizes(Control host, string name, double size, bool mayBeNone = false)
    {
        TextBlock[] texts = [.. host.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains(name))];
        Assert.True(mayBeNone || texts.Length > 0, $"No {name}");
        Assert.All(texts, t => Assert.Equal(size, t.FontSize));
    }

    private static TextBlock Title(SectionHeaderButton header)
        => header.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "SectionTitle");

    private static bool IsTouched(Button b)
        => b.Name is "DetailsHeaderBackButton" or "DetailsHeaderEditButton" or "CompactMembersRow" or "CompactBoardRow"
            || b.Classes.Contains("section-header") || b.Classes.Contains("quick") || b.Classes.Contains("detail-row") || b.Classes.Contains("notify-row")
            || b.Classes.Contains("assign-action") || b.Classes.Contains("remove-agent") || b.Classes.Contains("merge-button")
            || b.Classes.Contains("media-all") || b.Classes.Contains("link-jump");

    private static bool IsPencil(PathIcon icon)
        => icon.IsEffectivelyVisible && icon.TryFindResource("Nx.Icon.Edit", out object? pencil) && ReferenceEquals(icon.Data, pencil);

    private static async Task RunAsync(int width, int language, bool customer, Action<Window, ConversationDetailsView> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 2400, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        shell.Settings.SelectedLanguageIndex = language;
                        ViewModels.Workspace.WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        vm.BackToConversationListCommand.Execute(null);
                        if (customer)
                        {
                            vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
                            Pump();
                        }

                        vm.ConversationList.SelectedConversation = customer
                            ? vm.ConversationList.Conversations[0]
                            : vm.ConversationList.Conversations.First(static c => c.Kind is not ConversationKind.Direct);
                        Pump();
                        if (width < 780 || !vm.Navigation.IsDetailsPaneOpen)
                        {
                            vm.ToggleDetailsPaneCommand.Execute(null);
                            Pump();
                        }

                        body(window, view.GetVisualDescendants().OfType<ConversationDetailsView>().Single(static d => d.IsEffectivelyVisible));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}
