// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The names of members that rows of customers show. Each is asked once: a member the directory does not know stays
/// without a name, and one that got no answer is asked again the next time.
/// </summary>
internal sealed class MemberNameLookup(ICustomerCareClient? client)
{
    private readonly Dictionary<Guid, string> _names = [];

    // Members whose name is asked and not yet answered.
    private readonly HashSet<Guid> _asking = [];
    private int _generation;

    /// <summary>Raised after an answer that still counts was taken, also an answer that brought nothing.</summary>
    public event Action? Changed;

    /// <summary>Asks for the names that are neither held nor under way.</summary>
    public void Ask(IEnumerable<Guid> memberIds)
    {
        if (client is null)
        {
            return;
        }

        List<Guid> unknown = [.. memberIds.Where(id => !_names.ContainsKey(id)).Distinct()];
        if (unknown.Count == 0)
        {
            return;
        }

        foreach (Guid id in unknown)
        {
            _names[id] = string.Empty;
            _ = _asking.Add(id);
        }

        _ = this.ReadAsync(client, unknown);
    }

    /// <summary>The name of the member; empty while it is not known.</summary>
    public string NameOf(Guid memberId) => _names.GetValueOrDefault(memberId, string.Empty);

    /// <summary>Drops the names under way and their answers: they are asked again with the next <see cref="Ask"/>.</summary>
    public void DropPending()
    {
        _generation++;
        foreach (Guid id in _asking)
        {
            _ = _names.Remove(id);
        }

        _asking.Clear();
    }

    /// <summary>Drops every name; an answer under way brings none back.</summary>
    public void Forget()
    {
        _generation++;
        _asking.Clear();
        _names.Clear();
    }

    private async Task ReadAsync(ICustomerCareClient care, IReadOnlyList<Guid> memberIds)
    {
        int generation = _generation;
        IReadOnlyDictionary<Guid, string>? names = await SessionCallGuard
            .RunAsync<IReadOnlyDictionary<Guid, string>?>(async () => await care.LoadMemberNamesAsync(memberIds).ConfigureAwait(true), null)
            .ConfigureAwait(true);

        // Dropped or forgotten meanwhile.
        if (generation != _generation)
        {
            return;
        }

        foreach (Guid id in memberIds)
        {
            _ = _asking.Remove(id);
            if (names is null)
            {
                _ = _names.Remove(id);
            }
            else
            {
                _names[id] = names.GetValueOrDefault(id, string.Empty);
            }
        }

        this.Changed?.Invoke();
    }
}
