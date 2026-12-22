// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>Both local stores collapse duplicate ids to the last occurrence, identically and deterministically.</summary>
[Collection("Headless")]
public sealed class LocalStoreDuplicateIdParityTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly int[] s_aa = [0, 0];
    private static readonly int[] s_aba = [0, 1, 0];
    private static readonly int[] s_aab = [0, 0, 1];
    private static readonly int[] s_baab = [1, 0, 0, 1];
    private static readonly int[] s_empty = [];

    private static readonly Guid[] s_ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-ws-" + Guid.NewGuid().ToString("N"));

    private SqliteLocalWorkspaceStore? _store;

    private string DbPath => Path.Combine(this._dir, "scope", "workspace.db");

    public async Task InitializeAsync()
        => this._store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, this.DbPath).ConfigureAwait(true);

    public async Task DisposeAsync()
    {
        if (this._store is not null)
        {
            await this._store.DisposeAsync().ConfigureAwait(true);
        }

        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    public static TheoryData<int[]> Orders => new()
    {
        { s_aa },
        { s_aba },
        { s_aab },
        { s_baab },
        { s_empty },
    };

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task ReplaceMembers_BothStores_KeepLastOccurrence_AndAreDeterministic(int[] order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ConversationMemberItem[] input = [.. order.Select(static (o, i) => new ConversationMemberItem { MemberId = s_ids[o], DisplayName = $"{o}-{i}" })];
        string[] expected = [.. Collapse(order).Select(i => input[i].DisplayName)];
        Guid room = Guid.NewGuid();
        InMemoryLocalWorkspaceStore memory = new(ScopeKey);
        await using (memory.ConfigureAwait(true))
        {
            ILocalWorkspaceStore[] stores = [this._store!, memory];
            foreach (ILocalWorkspaceStore store in stores)
            {
                await store.ReplaceMembersAsync(room, input).ConfigureAwait(true);
                Assert.Equal<IEnumerable<string>>(expected, (await store.LoadMembersAsync(room).ConfigureAwait(true)).Select(static m => m.DisplayName));
                await store.ReplaceMembersAsync(room, input).ConfigureAwait(true);
                Assert.Equal<IEnumerable<string>>(expected, (await store.LoadMembersAsync(room).ConfigureAwait(true)).Select(static m => m.DisplayName));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task ReplaceLabels_BothStores_KeepLastOccurrence_AndAreDeterministic(int[] order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ConversationLabelItem[] input = [.. order.Select(static (o, i) => new ConversationLabelItem { LabelId = s_ids[o], Name = $"{o}-{i}" })];
        string[] expected = [.. Collapse(order).Select(i => input[i].Name)];
        InMemoryLocalWorkspaceStore memory = new(ScopeKey);
        await using (memory.ConfigureAwait(true))
        {
            ILocalWorkspaceStore[] stores = [this._store!, memory];
            foreach (ILocalWorkspaceStore store in stores)
            {
                await store.ReplaceLabelsAsync(input).ConfigureAwait(true);
                Assert.Equal<IEnumerable<string>>(expected, (await store.LoadLabelsAsync().ConfigureAwait(true)).Select(static l => l.Name));
                await store.ReplaceLabelsAsync(input).ConfigureAwait(true);
                Assert.Equal<IEnumerable<string>>(expected, (await store.LoadLabelsAsync().ConfigureAwait(true)).Select(static l => l.Name));
            }
        }
    }

    /// <summary>Indices of the last occurrence of each id, in ascending index order.</summary>
    private static List<int> Collapse(int[] order)
    {
        ArgumentNullException.ThrowIfNull(order);
        List<int> result = [];
        for (int i = 0; i < order.Length; i++)
        {
            if (Array.LastIndexOf(order, order[i]) == i)
            {
                result.Add(i);
            }
        }

        return result;
    }
}
