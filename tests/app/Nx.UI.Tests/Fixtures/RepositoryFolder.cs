// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// The checkout the tests run from, for the tests that read its files. Found above the test output: the path of a source
/// file is not one on disk in a CI build, which writes <c>/_/</c> for the checkout.
/// </summary>
internal static class RepositoryFolder
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Nx.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root (Nx.sln) not found above the test output.");
    }
}
