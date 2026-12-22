// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime;

internal static class RealtimeGroupNames
{
    public static string Organization(OrganizationId organizationId)
        => string.Concat("o:", organizationId.Value.ToString("N"));

    public static string Omnichannel(OrganizationId organizationId)
        => string.Concat("omni:", organizationId.Value.ToString("N"));

    // Readers who also hold omnichannel.conversation.assign: they see every conversation regardless of visibility mode.
    public static string OmnichannelManager(OrganizationId organizationId)
        => string.Concat("omni-mgr:", organizationId.Value.ToString("N"));

    // Readers who also hold omnichannel.channel_account.manage: the only connections that receive the state reason.
    public static string OmnichannelAccountManager(OrganizationId organizationId)
        => string.Concat("omni-acct-mgr:", organizationId.Value.ToString("N"));

    public static string Member(OrganizationId organizationId, MemberId memberId)
        => string.Concat("m:", organizationId.Value.ToString("N"), ":", memberId.Value.ToString("N"));

    public static string Room(OrganizationId organizationId, RoomId roomId)
        => string.Concat("r:", organizationId.Value.ToString("N"), ":", roomId.Value.ToString("N"));
}
