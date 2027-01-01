// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>Headless tests for behaviour that crosses the child views of the workspace, contacts and settings views.</summary>
[Collection("Headless")]
public sealed class SplitViewsHeadlessTests
{
    [Theory]
    [InlineData(WorkspaceSection.InternalChat, "SearchInput")]
    [InlineData(WorkspaceSection.Contacts, "ContactsSidebarSearchInput")]
    public async Task QuickSearchShortcut_FocusesTheSearchInputOfTheSection(WorkspaceSection section, string expected)
    {
        await RunAsync(async (shell, view, window) =>
        {
            await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(section).ConfigureAwait(true);
            Settle();

            Assert.Single(view.GetVisualDescendants().OfType<WorkspaceView>()).RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Enum.Parse<Key>(shell.Settings.QuickSearchKey),
                KeyModifiers = (shell.Settings.QuickSearchCtrl ? KeyModifiers.Control : KeyModifiers.None)
                    | (shell.Settings.QuickSearchAlt ? KeyModifiers.Alt : KeyModifiers.None)
                    | (shell.Settings.QuickSearchShift ? KeyModifiers.Shift : KeyModifiers.None),
            });
            Settle();

            TextBox focused = Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
            Assert.Equal(expected, focused.Name);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EverySettingsSectionAndContactsTab_OpensWithoutABindingError()
    {
        BindingErrorSink sink = new();
        ILogSink? previous = Logger.Sink;
        try
        {
            // Before the views exist: a binding error is logged once, when the view binds.
            Logger.Sink = sink;
            await RunAsync(async (shell, view, window) =>
            {
                await shell.Settings.LoadAsync().ConfigureAwait(true);
                (SettingsSection Section, Type View)[] sections =
                [
                    (SettingsSection.General, typeof(GeneralSettingsView)),
                    (SettingsSection.AccountSecurity, typeof(AccountSettingsView)),
                    (SettingsSection.Privacy, typeof(PrivacySettingsView)),
                    (SettingsSection.Sync, typeof(SyncSettingsView)),
                    (SettingsSection.Storage, typeof(StorageSettingsView)),
                    (SettingsSection.Theme, typeof(ThemeSettingsView)),
                    (SettingsSection.Notification, typeof(NotificationSettingsView)),
                    (SettingsSection.Message, typeof(MessageSettingsView)),
                    (SettingsSection.Utilities, typeof(UtilitiesSettingsView)),
                    (SettingsSection.Announcements, typeof(AnnouncementSettingsView)),
                    (SettingsSection.Performance, typeof(PerformanceSettingsView)),
                ];
                Assert.Equal(Enum.GetValues<SettingsSection>(), sections.Select(s => s.Section));

                foreach ((SettingsSection section, Type type) in sections)
                {
                    shell.OpenSettingsSectionCommand.Execute(section);
                    Settle();
                    _ = Assert.Single(view.GetVisualDescendants().OfType<Control>(), c => c.GetType() == type && c.IsEffectivelyVisible);
                }

                shell.Settings.CloseCommand.Execute(null);
                await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                (ContactsSubTab Tab, Type View)[] tabs =
                [
                    (ContactsSubTab.FriendsList, typeof(FriendsTabView)),
                    (ContactsSubTab.JoinedGroups, typeof(GroupsTabView)),
                    (ContactsSubTab.FriendRequests, typeof(FriendRequestsTabView)),
                    (ContactsSubTab.GroupInvitations, typeof(GroupInvitationsTabView)),
                ];
                Assert.Equal(Enum.GetValues<ContactsSubTab>(), tabs.Select(t => t.Tab));

                foreach ((ContactsSubTab tab, Type type) in tabs)
                {
                    shell.ActiveWorkspace.Contacts.ActiveSubTab = tab;
                    Settle();
                    _ = Assert.Single(view.GetVisualDescendants().OfType<Control>(), c => c.GetType() == type && c.IsEffectivelyVisible);
                }

                // The photo viewer binds through SelectedPhoto while no photo is selected. Only that failure is known.
                Assert.DoesNotContain(sink.Errors, e => !e.EndsWith(", SelectedPhoto, Value is null.]", StringComparison.Ordinal));
                sink.Errors.Clear();

                // Positive control: the sink does see a broken binding, so the empty list above means something.
                TextBlock broken = new() { DataContext = new object() };
                _ = broken.Bind(TextBlock.TextProperty, new Avalonia.Data.Binding("Missing"));
                Settle();
                Assert.NotEmpty(sink.Errors);
            }).ConfigureAwait(true);
        }
        finally
        {
            Logger.Sink = previous;
        }
    }

    [Fact]
    public async Task RoomNameTopicAndGreetingInputs_AreBounded()
    {
        await RunAsync((shell, view, window) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.CreateGroupDialog.IsOpen = true;
            vm.NewDirectChatDialog.IsOpen = true;
            Settle();
            CreateGroupDialogView group = Assert.Single(view.GetVisualDescendants().OfType<CreateGroupDialogView>());
            NewDirectChatDialogView direct = Assert.Single(view.GetVisualDescendants().OfType<NewDirectChatDialogView>());
            vm.CreateGroupDialog.Name = "bound-name";
            vm.CreateGroupDialog.Topic = "bound-topic";
            vm.NewDirectChatDialog.Greeting = "bound-greeting";
            Settle();

            Assert.Equal(ComposerLimits.RoomName, MaxLengthOf(group, "bound-name"));
            Assert.Equal(ComposerLimits.RoomTopic, MaxLengthOf(group, "bound-topic"));
            Assert.Equal(ComposerLimits.Greeting, MaxLengthOf(direct, "bound-greeting"));
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private static int MaxLengthOf(Control dialog, string text)
        => dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Text == text).MaxLength;

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    private static async Task RunAsync(Func<AppShellViewModel, AppShellView, Window, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1200, Height = 800, Content = view });
                    window.Show();
                    try
                    {
                        Settle();
                        await body(shell, view, window).ConfigureAwait(true);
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

    private sealed class BindingErrorSink : ILogSink
    {
        public List<string> Errors { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
            => this.Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (this.IsEnabled(level, area))
            {
                this.Errors.Add($"{source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
            }
        }
    }
}
