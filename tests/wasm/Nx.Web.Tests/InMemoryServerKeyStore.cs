// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests;

internal sealed class InMemoryServerKeyStore : IServerKeyStore
{
    private readonly Dictionary<string, string> _keys = new(StringComparer.Ordinal);

    public int GetCount { get; private set; }

    public int SaveCount { get; private set; }

    public bool RefuseWrites { get; set; }

    public IReadOnlyDictionary<string, string> Keys => _keys;

    public static ServerTrust ConfiguredTrust(ServerOptions options)
        => new(options, ServerSelectionFixture.Create(options), new InMemoryServerKeyStore(), Substitute.For<IServerKeyProbe>(), new FakeTimeProvider());

    public ValueTask<string?> GetAsync(string hostKey)
    {
        this.GetCount++;
        return ValueTask.FromResult(_keys.TryGetValue(hostKey, out string? key) ? key : null);
    }

    public ValueTask<bool> SaveAsync(string hostKey, string publicKeyHex)
    {
        this.SaveCount++;
        if (this.RefuseWrites)
        {
            return ValueTask.FromResult(false);
        }

        _keys[hostKey] = publicKeyHex;
        return ValueTask.FromResult(true);
    }

    public ValueTask ForgetAsync(string hostKey)
    {
        _ = _keys.Remove(hostKey);
        return ValueTask.CompletedTask;
    }
}
