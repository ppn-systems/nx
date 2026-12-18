// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace Nx.UI.Core.Text;

/// <summary>
/// Shared badge count formatting (<c>99+</c> cap).
/// </summary>
public static class BadgeTextFormatter
{
    /// <summary>Formats an unread or mention count with a <c>99+</c> cap.</summary>
    public static string FormatUnread(int count)
        => count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
}
