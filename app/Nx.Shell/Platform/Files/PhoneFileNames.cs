// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace Nx.Shell.Platform.Files;

/// <summary>The one reading of a file name's extension that a phone uses, for refusing a package and for naming its type.</summary>
public static class PhoneFileNames
{
    /// <summary>
    /// The extension with its dot, without trailing dots and spaces and in lower case. Lower-casing also turns a
    /// look-alike letter (the Kelvin sign) into the plain one, so the refusal sees what the type lookup sees.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308", Justification = "Extensions are matched in lower case by the system type lookup.")]
    public static string ExtensionOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.GetExtension(path.AsSpan().TrimEnd(". ")).ToString().ToLowerInvariant();
    }
}
