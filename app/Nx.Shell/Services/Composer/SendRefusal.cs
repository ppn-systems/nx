// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Shell.Services.Composer;

/// <summary>Tells which refusals of a send can pass, so that sending the same message again can succeed.</summary>
internal static class SendRefusal
{
    public static bool IsTransient(OpStatus status)
        => status is OpStatus.RateLimited or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Unauthorized;
}
