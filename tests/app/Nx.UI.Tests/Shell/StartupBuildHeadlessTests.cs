// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Onboarding;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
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
            Control[] built = [.. Tree.Below(view)];
            Assert.True(view.TryFindResource("Nx.BackdropScrim", TopLevel.GetTopLevel(view)!.ActualThemeVariant, out object? scrim));

            // A dialog, or a scrim that would cover something: whatever is added later is found here too.
            // A dialog frame that is hidden has no scrim yet, and is a dialog all the same.
            Assert.DoesNotContain(built, control => (DialogBehavior.GetIsDialog(control)
                    || control is DialogFrame
                    || (control is Border border && ReferenceEquals(border.Background, scrim) && border.IsHitTestVisible))
                && !control.IsEffectivelyVisible);
        });

    [Theory]
    [InlineData(Wide)]
    [InlineData(Phone)]
    public Task OnTheSignInScreen_NoDialog_IsBuiltWhileItIsClosed(int width)
        => RunAsync(
            width,
            (view, _) =>
            {
                Assert.True(view.TryFindResource("Nx.BackdropScrim", TopLevel.GetTopLevel(view)!.ActualThemeVariant, out object? scrim));
                Assert.NotEmpty(view.GetLogicalDescendants().OfType<ChooseServerView>());
                Assert.DoesNotContain(Tree.Below(view), control =>
                    (DialogBehavior.GetIsDialog(control)
                        || control is DialogFrame
                        || (control is Border border && ReferenceEquals(border.Background, scrim) && border.IsHitTestVisible))
                    && !control.IsEffectivelyVisible);
            },
            signedIn: false);

    // The shell measures itself with its safe area, the workspace inside it: the two widths differ by the sides.
    [Theory]
    [InlineData(844, 47)]
    [InlineData(800, 24)]
    public Task WithSafeAreasAtTheSides_TheOpenDetailsPane_IsBuilt(int width, int side)
        => RunAsync(
            width,
            (view, shell) =>
            {
                Assert.False(shell.IsCompactLayout);
                Assert.True(shell.ActiveWorkspace!.Navigation.IsDetailsPaneOpen);
                Assert.True(view.GetVisualDescendants().OfType<ConversationDetailsView>().Single().IsEffectivelyVisible);
            },
            height: 390,
            sides: side);

    // Started in the tray, the window is made and bound but has no size until the member asks for it.
    [Theory]
    [InlineData(Wide)]
    [InlineData(Phone)]
    public async Task AWindowFirstShownFromTheTray_BuildsWhatOneShownAtTheStartBuilds(int width)
    {
        string[] shown = [];
        string[] fromTray = [];
        await RunAsync(width, (view, _) => shown = Built(view)).ConfigureAwait(true);
        await RunAsync(width, (view, _) => fromTray = Built(view), shownLate: true).ConfigureAwait(true);

        Assert.Equal(shown, fromTray);
        Assert.Equal(width == Wide ? 1 : 0, fromTray.Count(static name => name == nameof(ConversationDetailsView)));

        static string[] Built(AppShellView view)
            => [.. view.GetLogicalDescendants().OfType<Control>().Select(static control => control.GetType().Name).Order(StringComparer.Ordinal)];
    }

    // A dialog built late must still lie over what the timeline draws above itself.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheEditAndRecallDialogs_AreDrawnOverTheNotice(bool recall)
        => RunAsync(Wide, (view, shell) =>
        {
            MessageActionsViewModel actions = shell.ActiveWorkspace!.MessageTimeline.MessageActions;
            actions.Notice = "notice";
            HeadlessPump.Run(4);
            MessageDialogsView dialogs = view.GetVisualDescendants().OfType<MessageDialogsView>().Single();
            TextBlock notice = dialogs.GetVisualDescendants().OfType<TextBlock>().Single(static text => text.Text == "notice");
            Window window = (Window)TopLevel.GetTopLevel(view)!;
            Point at = notice.TranslatePoint(new Point(notice.Bounds.Width / 2, notice.Bounds.Height / 2), window)!.Value;

            if (recall)
            {
                actions.IsRecallOpen = true;
            }
            else
            {
                actions.IsEditOpen = true;
            }

            HeadlessPump.Run(4);

            Visual hit = Assert.IsType<Visual>(window.InputHitTest(at), exactMatch: false);
            Assert.Contains(hit.GetSelfAndVisualAncestors().OfType<Control>(), DialogBehavior.GetIsDialog);
        });

    [Theory]
    [InlineData(Wide)]
    [InlineData(Phone)]
    public Task NoSettings_NoContacts_AndNoMePage_AreBuilt(int width)
        => RunAsync(width, (view, _) =>
        {
            ILogical[] built = [.. view.GetLogicalDescendants()];
            Assert.Empty(built.OfType<SettingsDialogView>());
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
            HeadlessPump.Run(4);
            SettingsDialogView settings = view.GetLogicalDescendants().OfType<SettingsDialogView>().Single();
            KeptPart[] sections = SectionsOf<GeneralSettingsView>(view);
            _ = Assert.Single(sections, static section => section.Child is not null);
            GeneralSettingsView general = settings.GetLogicalDescendants().OfType<GeneralSettingsView>().Single();

            shell.Settings.ActiveSection = SettingsSection.Theme;
            HeadlessPump.Run(4);
            Assert.Equal(2, sections.Count(static section => section.Child is not null));
            _ = Assert.Single(sections, static section => section.IsVisible);
            Assert.False(general.IsEffectivelyVisible);

            shell.Settings.IsOpen = false;
            shell.Settings.IsOpen = true;
            shell.Settings.ActiveSection = SettingsSection.General;
            HeadlessPump.Run(4);
            Assert.Same(settings, view.GetLogicalDescendants().OfType<SettingsDialogView>().Single());
            Assert.Same(general, view.GetLogicalDescendants().OfType<GeneralSettingsView>().Single());
            Assert.True(general.IsEffectivelyVisible);
        });

    [Fact]
    public Task OnAPhone_TheSettingsMenu_BuildsNoPageBehindIt()
        => RunAsync(Phone, (view, shell) =>
        {
            shell.Settings.IsOpen = true;
            HeadlessPump.Run(4);

            SettingsDialogView settings = view.GetLogicalDescendants().OfType<SettingsDialogView>().Single();
            Assert.Empty(settings.GetLogicalDescendants().OfType<GeneralSettingsView>());
        });

    [Fact]
    public Task OfTheContactsAndTheDetails_OnlyThePageShownIsBuilt()
        => RunAsync(Wide, (view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            _ = Assert.Single(SectionsOf<OverviewPaneView>(view), static section => section.Child is not null);

            vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            HeadlessPump.Run(4);
            Assert.Equal(2, SectionsOf<OverviewPaneView>(view).Count(static section => section.Child is not null));

            vm.SwitchSectionCommand.Execute(WorkspaceSection.Contacts);
            HeadlessPump.Run(4);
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

    private static async Task RunAsync(int width, Action<AppShellView, AppShellViewModel> body, bool signedIn = true, bool shownLate = false, int height = 840, int sides = 0)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: signedIn);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell, Padding = new Thickness(sides, 0) };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                    if (shownLate)
                    {
                        HeadlessPump.Run(4);
                    }

                    window.Show();
                    try
                    {
                        HeadlessPump.Run(4);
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
