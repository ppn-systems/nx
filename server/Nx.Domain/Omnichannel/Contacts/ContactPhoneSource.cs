// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Contacts;

/// <summary>
/// How a contact phone number was set, persisted in <c>omni_contact.phone_source</c>.
/// Values must never be renumbered.
/// </summary>
public enum ContactPhoneSource : short
{
    /// <summary>No phone is set.</summary>
    None = 0,

    /// <summary>The phone was detected from message text.</summary>
    Detected = 1,

    /// <summary>The phone was entered by an agent.</summary>
    Agent = 2,
}
