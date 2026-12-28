// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>What the first screen builds: only what it shows.</summary>
[Collection("Headless")]
public sealed class StartupBuildHeadlessTests
{
    private const int Phone = 400;
    private const int Wide = 1320;

    [Theory]
    [InlineData(Wide)]
    [InlineData(Phone)]
    public Task NoDialog_IsBuiltWhileItIsClosed(int width)
        => RunAsync(width, (view, _) =>
        {
            Control[] built = [.. view.GetLogicalDescendants().OfType<Control>()];
            Assert.True(view.TryFindResource("Nx.BackdropScrim", TopLevel.GetTopLevel(view)!.ActualThemeVariant, out object? scrim));

            // A dialog, or a scrim that would cover something: whatever is added later is found here too.
            Assert.DoesNotContain(built, control => (DialogBehavior.GetIsDialog(control)
                    || (control is Border border && ReferenceEquals(border.Background, scrim) && border.IsHitTestVisible))
                && !control.IsEffectivelyVisible);
        });

    [Theory]
    [InlineData(Wide)]
    [InlineData(Phone)]
    public Task NoSettings_NoContacts_AndNoMePage_AreBuilt(int width)
        => RunAsync(width, (view, _) =>
        {
            ILogical[] built = [.. view.GetLogicalDescendants()];
            Assert.Empty(built.OfType<SettingsModalView>());
            Assert.Empty(built.OfType<ContactsView>());
            Assert.Empty(built.OfType<MobileMeView>());

            // The wide layout shows the details beside the conversation; a phone shows them only on request.
            Assert.Equal(width == Wide ? 1 : 0, built.OfType<ConversationDetailsView>().Count());
        });

    [Fact]
    public Task OfTheSettings_OnlyTheSectionShownIsBuilt_AndItIsKept()
        => RunAsync(Wide, (view, shell) =>
        {
            shell.Settings.IsOpen = true;
            Pump();
            SettingsModalView settings = view.GetLogicalDescendants().OfType<SettingsModalView>().Single();
            KeptPart[] sections = SectionsOf<GeneralSettingsView>(view);
            _ = Assert.Single(sections, static section => section.Child is not null);
            GeneralSettingsView general = settings.GetLogicalDescendants().OfType<GeneralSettingsView>().Single();

            shell.Settings.ActiveSection = SettingsSection.Theme;
            Pump();
            Assert.Equal(2, sections.Count(static section => section.Child is not null));
            _ = Assert.Single(sections, static section => section.IsVisible);
            Assert.False(general.IsEffectivelyVisible);

            shell.Settings.IsOpen = false;
            shell.Settings.IsOpen = true;
            shell.Settings.ActiveSection = SettingsSection.General;
            Pump();
            Assert.Same(settings, view.GetLogicalDescendants().OfType<SettingsModalView>().Single());
            Assert.Same(general, view.GetLogicalDescendants().OfType<GeneralSettingsView>().Single());
            Assert.True(general.IsEffectivelyVisible);
        });

    [Fact]
    public Task OnAPhone_TheSettingsMenu_BuildsNoPageBehindIt()
        => RunAsync(Phone, (view, shell) =>
        {
            shell.Settings.IsOpen = true;
            Pump();

            SettingsModalView settings = view.GetLogicalDescendants().OfType<SettingsModalView>().Single();
            Assert.Empty(settings.GetLogicalDescendants().OfType<GeneralSettingsView>());
        });

    [Fact]
    public Task OfTheContactsAndTheDetails_OnlyThePageShownIsBuilt()
        => RunAsync(Wide, (view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            _ = Assert.Single(SectionsOf<OverviewPaneView>(view), static section => section.Child is not null);

            vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            Pump();
            Assert.Equal(2, SectionsOf<OverviewPaneView>(view).Count(static section => section.Child is not null));

            vm.SwitchSectionCommand.Execute(WorkspaceSection.Contacts);
            Pump();
            ContactsView contacts = view.GetLogicalDescendants().OfType<ContactsView>().Single();
            _ = Assert.Single(contacts.GetLogicalDescendants().OfType<KeptPart>(), static part => part.Child is not null);
        });

    // The list of parts a page is one of: a section written beside them without a part of its own makes this fail.
    private static KeptPart[] SectionsOf<TFirst>(AppShellView view)
        where TFirst : Control
    {
        TFirst first = view.GetLogicalDescendants().OfType<TFirst>().Single();
        Panel list = Assert.IsType<Panel>(((ILogical)first).LogicalParent!.LogicalParent, exactMatch: false);
        return [.. list.Children.Select(static child => Assert.IsType<KeptPart>(child))];
    }

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(int width, Action<AppShellView, AppShellViewModel> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        body(view, shell);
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
