// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>A folder of one test's own under the temporary folder. Nothing creates it; disposing deletes it.</summary>
internal sealed class TempFolder(string prefix) : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));

    public string File(string name) => System.IO.Path.Combine(this.Path, name);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(this.Path))
            {
                Directory.Delete(this.Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // A handle that is still closing must not fail the test run.
        }
    }
}
