// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell.Scopes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Pictures;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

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
        List<(string ScopeKey, Guid Pipeline, bool ListsOne)> pipelines = [];
        WorkspaceFactory factory = new(
            new FakeSynchronousUIDispatcher(),
            new LocalizationService(),
            new FakeFilePickerService(),
            _time,
            new FakeClipboardService(),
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
            (scopeKey, board) => chosen.Add((scopeKey, board)),
            (scopeKey, pipeline, listsOne) => pipelines.Add((scopeKey, pipeline, listsOne)));
        FakeWorkspaceSession session = new(_time);
        UserPreferences preferences = new() { CustomerViewChoices = new Dictionary<string, CustomerViewChoice> { [session.Account.ScopeKey] = new() { Board = true } } };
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

            // A pipeline the member chooses is reported for the account.
            Assert.Empty(pipelines);
            workspace.Customers.ChoosePipelineCommand.Execute(new CustomerPipelineChoice(Guid.Parse("01930000-0000-7000-8000-00000000d102"), "Bảo hành", "", "", false, ""));
            Assert.Equal(session.Account.ScopeKey, Assert.Single(pipelines).ScopeKey);

            // All customers is reported with neither.
            workspace.Customers.ShowBookCommand.Execute(null);
            Assert.Equal((session.Account.ScopeKey, null), chosen[^1]);
        }

        preferences = preferences with { CustomerViewChoices = new Dictionary<string, CustomerViewChoice> { [session.Account.ScopeKey] = new() { Book = true } } };
        WorkspaceViewModel again = factory.Create(new FakeWorkspaceSession(_time), preferences, isCompactLayout: false);
        await using (again.ConfigureAwait(true))
        {
            Assert.True(again.Customers.IsBook);
            Assert.False(again.Customers.IsBoard);
            Assert.False(again.Customers.IsList);
        }
    }
}
