// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Storage.Privacy;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class JsonFilePrivacyAckStoreTests : IDisposable
{
    private const string ScopeA = "0123456789abcdef";
    private const string ScopeB = "fedcba9876543210";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"nx-privacy-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Save_ThenGet_RoundTripsVersionAndTimestamp()
    {
        JsonFilePrivacyAckStore store = new(_root);
        await store.SaveAsync(ScopeA, new PrivacyAckRecord(1, 1_700_000_000_123)).ConfigureAwait(true);

        PrivacyAckRecord? loaded = await store.GetAsync(ScopeA).ConfigureAwait(true);

        Assert.Equal(new PrivacyAckRecord(1, 1_700_000_000_123), loaded);
        using JsonDocument doc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_root, ScopeA, "privacy_ack.json")).ConfigureAwait(true));
        List<string> names = [];
        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            names.Add(property.Name);
        }

        Assert.Equal(["Version", "AcknowledgedAtUnixMs"], names);
    }

    [Fact]
    public async Task Save_LowerVersion_DoesNotOverwriteHigherVersion()
    {
        JsonFilePrivacyAckStore store = new(_root);
        await store.SaveAsync(ScopeA, new PrivacyAckRecord(2, 200)).ConfigureAwait(true);
        await store.SaveAsync(ScopeA, new PrivacyAckRecord(1, 300)).ConfigureAwait(true);
        await store.SaveAsync(ScopeA, new PrivacyAckRecord(2, 400)).ConfigureAwait(true);

        Assert.Equal(new PrivacyAckRecord(2, 200), await store.GetAsync(ScopeA).ConfigureAwait(true));
    }

    [Fact]
    public async Task Get_CorruptFile_ReturnsNullAndLeavesFileUntouched()
    {
        string dir = Path.Combine(_root, ScopeA);
        _ = Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "privacy_ack.json");
        await File.WriteAllTextAsync(file, "{ not json").ConfigureAwait(true);
        JsonFilePrivacyAckStore store = new(_root);

        Assert.Null(await store.GetAsync(ScopeA).ConfigureAwait(true));
        Assert.Equal("{ not json", await File.ReadAllTextAsync(file).ConfigureAwait(true));
    }

    [Fact]
    public async Task Get_MissingFile_ReturnsNull()
    {
        JsonFilePrivacyAckStore store = new(_root);
        Assert.Null(await store.GetAsync(ScopeA).ConfigureAwait(true));
    }

    [Fact]
    public async Task ScopeKeyWithPathSegments_Throws()
    {
        JsonFilePrivacyAckStore store = new(_root);
        _ = await Assert.ThrowsAsync<ArgumentException>(() => store.GetAsync("../x")).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync("../x", new PrivacyAckRecord(1, 1))).ConfigureAwait(true);
    }

    [Fact]
    public async Task TwoScopes_AreIsolated()
    {
        JsonFilePrivacyAckStore store = new(_root);
        await store.SaveAsync(ScopeA, new PrivacyAckRecord(1, 10)).ConfigureAwait(true);

        Assert.Null(await store.GetAsync(ScopeB).ConfigureAwait(true));
        Assert.NotNull(await store.GetAsync(ScopeA).ConfigureAwait(true));
    }
}
