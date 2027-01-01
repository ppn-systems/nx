// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>The notice of a refused single pick is one line: its text for an empty file must fit whole.</summary>
[Collection("Headless")]
public sealed class FileRejectedNoticeHeadlessTests
{
    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task TheEmptyFileText_IsNotCut(AppLocale locale)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                LocalizationService loc = new() { Locale = locale };
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), localization: loc, startInWorkspace: false);
                AppShellView view = new() { DataContext = shell };
                Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                window.Show();
                try
                {
                    // Longer than the line, to show that a cut text is seen as cut.
                    Assert.True(IsCut(view, shell, window, loc.AttachmentEmpty + " " + loc.AttachmentEmpty + " " + loc.AttachmentEmpty));
                    Assert.False(IsCut(view, shell, window, loc.AttachmentEmpty));
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);

    private static bool IsCut(AppShellView view, AppShellViewModel shell, Window window, string text)
    {
        shell.NotifyFileRejected(text);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        TextBlock subtitle = view.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text);
        return subtitle.TextLayout.TextLines.Any(static line => line.HasCollapsed);
    }
}
