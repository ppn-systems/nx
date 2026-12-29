// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>Whether a filtered conversation list asks for people with or without a phone number. Groups are in neither.</summary>
public enum InboxPhoneFilter : byte
{
    /// <summary>Both.</summary>
    Any = 0,

    /// <summary>Only contacts that have a phone number.</summary>
    WithPhone = 1,

    /// <summary>Only contacts that have none.</summary>
    WithoutPhone = 2,
}
