// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Sidecar.Storage;

/// <summary>
/// The condition every upload link carries, so that it writes its key once: the object store refuses a PUT whose key
/// exists with 412. The header is part of the signature, so a PUT without it is refused too.
/// </summary>
internal static class UploadPrecondition
{
    public const string Header = "If-None-Match";

    public const string Value = "*";

    /// <summary>The headers a client must send with its PUT, besides the content type and length.</summary>
    public static Dictionary<string, string> Headers() => new(StringComparer.Ordinal) { [Header] = Value };
}
