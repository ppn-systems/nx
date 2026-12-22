// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Tests;

internal sealed class InMemoryServerChoiceStore : IServerChoiceStore
{
    public string? Value { get; set; }

    public bool Refuse { get; set; }

    public int SaveCount { get; private set; }

    public ValueTask<string?> GetAsync() => ValueTask.FromResult(this.Value);

    public ValueTask<bool> SaveAsync(string webSocketUrl)
    {
        this.SaveCount++;
        if (this.Refuse)
        {
            return ValueTask.FromResult(false);
        }

        this.Value = webSocketUrl;
        return ValueTask.FromResult(true);
    }

    public ValueTask ClearAsync()
    {
        this.Value = null;
        return ValueTask.CompletedTask;
    }
}
