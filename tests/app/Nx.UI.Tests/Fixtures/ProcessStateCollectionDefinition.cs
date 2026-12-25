// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// The collection of the tests that change what the whole process shares, such as an environment variable or a static
/// of the app. No other collection runs beside it: a test that reads the value meanwhile would get the borrowed one.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessStateCollectionDefinition
{
    public const string Name = "ProcessState";
}
