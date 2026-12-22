// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the batched delete of revoked-session token lookups is an organization-scoped array delete.</summary>
public sealed class DeviceSessionTokenLookupBatchStructureTests
{
    private static string Identity(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Identity", file));

    [Fact]
    public void IdentitySql_DeleteTokenLookupBySessions_IsTenantScopedArrayDelete()
    {
        string text = Identity("IdentitySql.cs");
        int start = text.IndexOf("DeleteTokenLookupBySessions =", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string constant = text[start..text.IndexOf("\"\"\";", start, StringComparison.Ordinal)];

        Assert.Contains("organization_id = $1", constant, StringComparison.Ordinal);
        Assert.Contains("session_id = ANY($2::uuid[])", constant, StringComparison.Ordinal);
    }
}
