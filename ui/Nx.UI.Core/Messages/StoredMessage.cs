// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Messages;

/// <summary>A chat message together with its sync metadata for local persistence.</summary>
/// <param name="Message">The message.</param>
/// <param name="ModSeq">Server modification sequence of the message.</param>
public sealed record StoredMessage(ChatMessageItem Message, long ModSeq)
{
    /// <summary>
    /// When the message ends, in Unix milliseconds, or 0 when it never does. Read from the message, so that no writer of
    /// a row can leave it out.
    /// </summary>
    public long ExpiresAtUnixMs => this.Message.ExpiresAtUtc?.ToUnixTimeMilliseconds() ?? 0;
}
