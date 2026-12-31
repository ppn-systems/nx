// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Which part of one outbound message a send job delivers.</summary>
public enum OutboundPart : short
{
    /// <summary>The whole message in one provider call: its text, or its attachment with the caption the channel can carry.</summary>
    Whole = 0,

    /// <summary>The attachment only. The text of the same message follows as <see cref="Text"/> once this part is sent.</summary>
    Attachment = 1,

    /// <summary>The text only, delivered after <see cref="Attachment"/> was sent.</summary>
    Text = 2,
}
