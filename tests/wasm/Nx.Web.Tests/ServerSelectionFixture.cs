// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.Tests;

internal static class ServerSelectionFixture
{
    public static ServerSelection Create(ServerOptions options, string pageHost = "localhost", string? stored = null)
        => Create(options, new InMemoryServerChoiceStore { Value = stored }, pageHost);

    public static ServerSelection Create(ServerOptions options, InMemoryServerChoiceStore store, string pageHost = "localhost")
    {
        ServerSelection selection = new(options, store, pageHost);
        selection.InitializeAsync().GetAwaiter().GetResult();
        return selection;
    }
}
