// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The session is owned and disposed by the workspace view model.")]
public sealed class WorkspaceFactoryTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Create_AppliesTheLayout_AndForwardsScreenCapture()
    {
        List<bool> captures = [];
        List<(string ScopeKey, bool? Board)> chosen = [];
        WorkspaceFactory factory = new(
            new SynchronousUIDispatcher(),
            new LocalizationService(),
            new InMemoryFilePickerService(),
            _time,
            new InMemoryClipboardService(),
            videoPlayback: null,
            static () => { },
            static (_, _) => { },
            static _ => Task.CompletedTask,
            includeWindow =>
            {
                captures.Add(includeWindow);
                return Task.CompletedTask;
            },
            static (_, _, _) => { },
            static (_, _, _, _, _) => { },
            new PictureBudget(),
            (scopeKey, board) => chosen.Add((scopeKey, board)));
        ShowcaseWorkspaceSession session = new(_time);
        UserPreferences preferences = new() { CustomerBoardChoices = new Dictionary<string, bool> { [session.Account.ScopeKey] = true } };
        WorkspaceViewModel workspace = factory.Create(session, preferences, isCompactLayout: true);
        await using (workspace.ConfigureAwait(true))
        {
            await workspace.MessageComposer.Attachments.SelectAndCaptureScreenCommand.ExecuteAsync(false).ConfigureAwait(true);

            Assert.Same(session, workspace.Session);
            Assert.True(workspace.Navigation.IsCompactLayout);
            Assert.False(Assert.Single(captures));

            // The choice kept for the account wins over the width, and a new one is reported with it.
            Assert.True(workspace.Customers.IsBoard);
            Assert.Empty(chosen);
            workspace.Customers.ShowListCommand.Execute(null);
            Assert.Equal((session.Account.ScopeKey, false), Assert.Single(chosen));

            // All customers is reported with neither.
            workspace.Customers.ShowBookCommand.Execute(null);
            Assert.Equal((session.Account.ScopeKey, null), chosen[^1]);
        }

        preferences = preferences with { CustomerBookChoices = new Dictionary<string, bool> { [session.Account.ScopeKey] = true } };
        WorkspaceViewModel again = factory.Create(new ShowcaseWorkspaceSession(_time), preferences, isCompactLayout: false);
        await using (again.ConfigureAwait(true))
        {
            Assert.True(again.Customers.IsBook);
            Assert.False(again.Customers.IsBoard);
            Assert.False(again.Customers.IsList);
        }
    }
}
