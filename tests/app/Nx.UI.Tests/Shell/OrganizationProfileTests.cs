// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "Every session is owned by the shell or workspace the test disposes.")]
public sealed class OrganizationProfileTests
{
    private static readonly byte[] s_first = [1, 2, 3];
    private static readonly byte[] s_second = [4, 5, 6];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Rename_WhileConnected_ShowsTheNewNameEverywhere_AndOnlyForThatOrganization()
    {
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
        await using (shell.ConfigureAwait(true))
        {
            FakeWorkspaceSession first = new(_time);
            await shell.AttachSessionAsync(first).ConfigureAwait(true);
            IWorkspaceSession second = new ConnectedSessionProbe("second-scope", WorkspaceConnectionState.Connected, organizationId: Guid.Parse("01930000-0000-7000-8000-000000000002"), organization: "Second Organization").Session;
            await shell.AttachSessionAsync(second).ConfigureAwait(true);
            string secondName = second.Account.OrganizationName;

            first.RenameOrganization("Trường Lê Lợi");

            ServerRailItemViewModel renamed = Assert.Single(shell.Servers, s => s.ScopeKey == first.Account.ScopeKey);
            Assert.Equal("Trường Lê Lợi", renamed.OrganizationName);
            Assert.Equal("LL", renamed.Initials);
            Assert.Equal(secondName, Assert.Single(shell.Servers, s => s.ScopeKey == second.Account.ScopeKey).OrganizationName);
            Assert.Equal(secondName, shell.ActiveOrganizationName);
            Assert.Equal(secondName, shell.Settings.OrganizationName);

            renamed.SelectCommand.Execute(null);

            Assert.Equal("Trường Lê Lợi", shell.ActiveOrganizationName);
            Assert.Equal("Trường Lê Lợi", shell.Settings.OrganizationName);

            first.RenameOrganization("Trường An");

            Assert.Equal("Trường An", shell.ActiveOrganizationName);
            Assert.Equal("Trường An", shell.Settings.OrganizationName);
            Assert.Same(renamed.Workspace, shell.Servers.Single(s => s.ScopeKey == first.Account.ScopeKey).Workspace);
        }
    }

    [Fact]
    public async Task Logo_IsSetReplacedAndRemoved()
    {
        FakeFilePickerService picker = new();
        FakeWorkspaceSession session = new(_time);
        session.SetCanManageOrganizationProfile(true);
        WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), picker, _time);
        await using (workspace.ConfigureAwait(true))
        {
            OrganizationLogoViewModel logo = new(new LocalizationService(), picker) { Workspace = workspace };
            Assert.True(workspace.CanManageOrganizationProfile);
            Assert.Null(workspace.OrganizationLogoBytes);

            picker.NextImages.Add(Image(s_first));
            await logo.ChangeCommand.ExecuteAsync(null).ConfigureAwait(true);
            await UntilAsync(() => workspace.OrganizationLogoBytes is not null).ConfigureAwait(true);
            Assert.Equal(s_first, workspace.OrganizationLogoBytes);

            picker.NextImages[0] = Image(s_second);
            await logo.ChangeCommand.ExecuteAsync(null).ConfigureAwait(true);
            await UntilAsync(() => workspace.OrganizationLogoBytes is { } bytes && bytes[0] == s_second[0]).ConfigureAwait(true);

            await logo.RemoveCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Null(workspace.OrganizationLogoBytes);
            Assert.Equal(Guid.Empty, session.Account.OrganizationLogoObjectId);
            Assert.False(logo.HasError);

            session.SetCanManageOrganizationProfile(false);
            Assert.False(workspace.CanManageOrganizationProfile);
        }
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "OrganizationLogoRefused")]
    [InlineData(OpStatus.Invalid, "OrganizationLogoInvalid")]
    [InlineData(OpStatus.Unavailable, "OrganizationLogoFailed")]
    public async Task Logo_ARefusedUpload_IsExplained_AndSetsNothing(OpStatus refusal, string key)
    {
        LocalizationService loc = new();
        FakeFilePickerService picker = new();
        picker.NextImages.Add(Image(s_first));
        FakeWorkspaceSession inner = new(_time);
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Account.Returns(inner.Account);
        _ = session.OrganizationProfile.UploadOrganizationLogoAsync(Arg.Any<PickedMediaFile>(), Arg.Any<CancellationToken>()).Returns((refusal, Guid.Empty));
        WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), loc, picker, _time);
        await using (workspace.ConfigureAwait(true))
        {
            OrganizationLogoViewModel logo = new(loc, picker) { Workspace = workspace };

            await logo.ChangeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(loc.Get(key), logo.ErrorText);
            _ = await session.OrganizationProfile.DidNotReceive().SetOrganizationLogoAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LogoSection_IsShownOnlyToAMemberWhoMayChangeIt(bool canManage)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(_time);
                    session.SetCanManageOrganizationProfile(canManage);
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);

                    Window window = new() { Width = 700, Height = 900, Content = new AccountSettingsView { DataContext = shell.Settings } };
                    try
                    {
                        window.Show();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

                        Control section = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "OrganizationLogoSection");
                        Assert.Equal(canManage, section.IsVisible);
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

    [Theory]
    [InlineData("AQID", false)]
    [InlineData("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGMQiVoFRAwQCgAcVgRhEgoBmgAAAABJRU5ErkJggg==", true)]
    public async Task RailButton_KeepsTheInitials_UntilAPictureIsDecoded(string base64, bool decodes)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(_time);
                    session.RenameOrganization("Trường Lê Lợi");
                    (_, Guid logo) = await session.OrganizationProfile.UploadOrganizationLogoAsync(Image(Convert.FromBase64String(base64))).ConfigureAwait(true);
                    _ = await session.OrganizationProfile.SetOrganizationLogoAsync(logo).ConfigureAwait(true);
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    await shell.AttachSessionAsync(new ConnectedSessionProbe("second-scope", WorkspaceConnectionState.Connected, organizationId: Guid.Parse("01930000-0000-7000-8000-000000000002"), organization: "Second Organization").Session).ConfigureAwait(true);

                    Window window = new() { Width = 700, Height = 900, Content = new WorkspaceRailView { DataContext = shell } };
                    try
                    {
                        window.Show();
                        Button button = window.GetVisualDescendants().OfType<Button>()
                            .Single(b => b.DataContext is ServerRailItemViewModel item && item.ScopeKey == session.Account.ScopeKey);
                        ServerRailItemViewModel rail = (ServerRailItemViewModel)button.DataContext!;
                        await UntilAsync(() => rail.Workspace?.OrganizationLogoBytes is not null).ConfigureAwait(true);
                        AvatarBadgeControl picture = button.GetVisualDescendants().OfType<AvatarBadgeControl>().Single();
                        TextBlock initials = button.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "LL" && !picture.IsVisualAncestorOf(t));
                        for (int i = 0; i < 50 && !picture.HasAvatarImage; i++)
                        {
                            await Task.Delay(10).ConfigureAwait(true);
                            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        }

                        Assert.Equal(decodes, picture.IsVisible);
                        Assert.Equal(!decodes, initials.IsVisible);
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

    [Fact]
    public async Task RemoveLogo_IsOfferedForALogoThatHasNotLoaded()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(_time);
                    session.SetCanManageOrganizationProfile(true);
                    await shell.AttachSessionAsync(session).ConfigureAwait(true);
                    Window window = new() { Width = 700, Height = 900, Content = new AccountSettingsView { DataContext = shell.Settings } };
                    try
                    {
                        window.Show();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                        Button remove = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RemoveOrganizationLogoButton");
                        Assert.False(remove.IsVisible);

                        // An object the session holds no bytes for: a logo that did not load.
                        _ = await session.OrganizationProfile.SetOrganizationLogoAsync(Guid.CreateVersion7()).ConfigureAwait(true);
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                        Assert.Null(shell.ActiveWorkspace!.OrganizationLogoBytes);
                        Assert.True(remove.IsVisible);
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

    private static PickedMediaFile Image(byte[] data) => new() { FileName = "logo.png", ContentType = "image/png", Data = data };

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        Assert.True(condition());
    }
}
