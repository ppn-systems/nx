// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Models;

/// <summary>A chat message together with its sync metadata for local persistence.</summary>
/// <param name="Message">The message.</param>
/// <param name="ModSeq">Server modification sequence of the message.</param>
/// <param name="ExpiresAtUnixMs">Expiry in Unix milliseconds, or 0 when it never expires.</param>
public sealed record StoredMessage(ChatMessageItem Message, long ModSeq, long ExpiresAtUnixMs);
