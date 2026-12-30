// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Nx.Install.Infrastructure;

/// <summary>
/// The 32-bit installer is one CoreCLR file and opens it again by its path for every assembly it has not loaded yet,
/// while the installer moves or removes that file. So all of them are loaded at the start. Native AOT has none to load.
/// </summary>
internal static class BundledAssemblies
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "A reference that trimming removed is not needed.")]
    internal static void LoadAll()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        HashSet<string> seen = [];
        Stack<Assembly> left = new([typeof(BundledAssemblies).Assembly]);
        while (left.TryPop(out Assembly? assembly))
        {
            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                if (seen.Add(reference.FullName))
                {
                    left.Push(Assembly.Load(reference));
                }
            }
        }
    }
}
