// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;

namespace Nx.Handlers.Internal;

/// <summary>The only shape in which an exception reaches the server log.</summary>
internal static class FaultDescription
{
    /// <summary>
    /// Exception types and stack traces, outermost first. Messages are left out: they are free text and may quote personal data.
    /// </summary>
    internal static string Describe(Exception exception)
    {
        StringBuilder description = new();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            _ = description.AppendLine(current.GetType().FullName).AppendLine(current.StackTrace);
        }

        return description.ToString();
    }
}
