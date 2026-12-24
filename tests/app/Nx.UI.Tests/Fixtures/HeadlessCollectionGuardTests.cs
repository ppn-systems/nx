// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Reflection;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A headless dispatch fails when a test of another collection creates an Avalonia object at the same moment, also
/// indirectly through the code it tests. The overlap is a matter of timing that no test can provoke on demand, so this
/// asserts the setting that rules it out. Which classes belong in the collection is checked by the architecture tests.
/// </summary>
public sealed class HeadlessCollectionGuardTests
{
    [Fact]
    public void TheHeadlessCollectionRunsAlone()
        => Assert.True(typeof(HeadlessCollectionDefinition).GetCustomAttribute<CollectionDefinitionAttribute>()!.DisableParallelization);
}
