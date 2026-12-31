// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// The parts of channel-account statements that more than one <c>*Sql</c> class writes: how the two health columns follow
/// the state, and how an account that no connector serves is read.
/// </summary>
internal static class ChannelAccountHealthFragments
{
    // Enum fragments spelled once so no statement carries a bare enum integer (see AccessTokenAccountSql).
    private static class EnumValues
    {
        internal const string Active = SqlEnumValues.ChannelAccountStateActive;
        internal const string Degraded = "3";
        internal const string NeedsRelogin = "4";
        internal const string Disabled = "5";
    }

    /// <summary>How long an Active account may go without a connector's stamp before it counts as not served.</summary>
    private const string UnservedAfter = "interval '5 minutes'";

    /// <summary>
    /// The arms of <c>down_since = CASE &lt;new state&gt; ... END</c>: a down state keeps the first moment, Active and Disabled
    /// clear it and Connecting leaves it.
    /// </summary>
    internal const string DownSinceArms = $"""
        WHEN {EnumValues.Degraded} THEN COALESCE(omni_channel_account.down_since, now())
        WHEN {EnumValues.NeedsRelogin} THEN COALESCE(omni_channel_account.down_since, now())
        WHEN {EnumValues.Active} THEN NULL
        WHEN {EnumValues.Disabled} THEN NULL
        ELSE omni_channel_account.down_since
        """;

    /// <summary>
    /// The arms of <c>served_at = CASE &lt;new state&gt; ... END</c>. An account that turns Active drops the stamp of its earlier
    /// time, so it has the whole grace period again and is not reported before the next sweep of its connector.
    /// </summary>
    internal const string ServedAtArms = $"""
        WHEN {EnumValues.Active} THEN CASE WHEN omni_channel_account.state = {EnumValues.Active} THEN omni_channel_account.served_at END
        ELSE omni_channel_account.served_at
        """;

    /// <summary>The moment an Active account stopped being served, or NULL, judged by the database's clock.</summary>
    internal const string UnservedSince = $"""
        CASE WHEN state = {EnumValues.Active} AND COALESCE(served_at, updated_at) < now() - {UnservedAfter}
             THEN COALESCE(served_at, updated_at) END
        """;
}
