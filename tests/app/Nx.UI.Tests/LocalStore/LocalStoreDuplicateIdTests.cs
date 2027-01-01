// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>The local store collapses duplicate ids to the last occurrence, deterministically.</summary>
[Collection("Headless")]
public sealed class LocalStoreDuplicateIdTests
{
    private const string ScopeKey = "0123456789abcdef";

    private static readonly int[] s_aa = [0, 0];
    private static readonly int[] s_aba = [0, 1, 0];
    private static readonly int[] s_aab = [0, 0, 1];
    private static readonly int[] s_baab = [1, 0, 0, 1];
    private static readonly int[] s_empty = [];

    private static readonly Guid[] s_ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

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
    public async Task ReplaceMembers_KeepsTheLastOccurrence_AndIsDeterministic(int[] order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ConversationMemberItem[] input = [.. order.Select(static (o, i) => new ConversationMemberItem { MemberId = s_ids[o], DisplayName = $"{o}-{i}" })];
        string[] expected = [.. Collapse(order).Select(i => input[i].DisplayName)];
        Guid room = Guid.NewGuid();
        DiskLocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            await store.ReplaceMembersAsync(room, input).ConfigureAwait(true);
            Assert.Equal<IEnumerable<string>>(expected, (await store.LoadMembersAsync(room).ConfigureAwait(true)).Select(static m => m.DisplayName));
            await store.ReplaceMembersAsync(room, input).ConfigureAwait(true);
            Assert.Equal<IEnumerable<string>>(expected, (await store.LoadMembersAsync(room).ConfigureAwait(true)).Select(static m => m.DisplayName));
        }
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task ReplaceLabels_KeepsTheLastOccurrence_AndIsDeterministic(int[] order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ConversationLabelItem[] input = [.. order.Select(static (o, i) => new ConversationLabelItem { LabelId = s_ids[o], Name = $"{o}-{i}" })];
        string[] expected = [.. Collapse(order).Select(i => input[i].Name)];
        DiskLocalWorkspaceStore store = MemoryStore.Open(ScopeKey);
        await using (store.ConfigureAwait(true))
        {
            await store.ReplaceLabelsAsync(input).ConfigureAwait(true);
            Assert.Equal<IEnumerable<string>>(expected, (await store.LoadLabelsAsync().ConfigureAwait(true)).Select(static l => l.Name));
            await store.ReplaceLabelsAsync(input).ConfigureAwait(true);
            Assert.Equal<IEnumerable<string>>(expected, (await store.LoadLabelsAsync().ConfigureAwait(true)).Select(static l => l.Name));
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
