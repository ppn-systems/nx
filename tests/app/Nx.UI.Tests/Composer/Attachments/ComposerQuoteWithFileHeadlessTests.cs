// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Contacts;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>The member sees why a quote and a file do not leave to a customer, and sending is back once one of them goes.</summary>
[Collection("Headless")]
public sealed class ComposerQuoteWithFileHeadlessTests
{
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-000000002001");

    private const string Reason = "Không gửi được trích dẫn kèm tệp cho khách hàng. Hãy bỏ trích dẫn hoặc bỏ tệp.";

    [Fact]
    public async Task TheReasonShows_WhileBothAreThere()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 1100,
                        Height = 780,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    try
                    {
                        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        await workspace.SelectRoomAsync(s_zalo).ConfigureAwait(true);
                        MessageComposerViewModel composer = workspace.MessageComposer;
                        _ = await composer.Attachments.TryAttachAsync(
                            () => Task.FromResult<IReadOnlyList<PickedMediaFile>>([ContactAndManagementBehaviourTests.File("a.png", "image/png")])).ConfigureAwait(true);
                        Render(window);
                        Button send = view.GetVisualDescendants().OfType<Button>().First(b => b.Name == "DesktopSendButton");
                        Assert.True(send.IsEffectivelyEnabled);
                        Assert.False(IsShown(view));

                        composer.ActiveQuoteReply = new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "giá bao nhiêu");
                        Render(window);

                        Assert.True(IsShown(view));
                        Assert.False(send.IsEffectivelyEnabled);

                        composer.CancelQuoteReplyCommand.Execute(null);
                        Render(window);

                        Assert.False(IsShown(view));
                        Assert.True(send.IsEffectivelyEnabled);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default).ConfigureAwait(true);

    private static bool IsShown(AppShellView view)
        => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Reason && t.IsEffectivelyVisible);

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        window.UpdateLayout();
    }
}
