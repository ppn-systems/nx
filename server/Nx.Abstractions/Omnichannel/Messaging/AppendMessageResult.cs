// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Messaging;

/// <summary>Result of appending a reply or an internal note.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="MessageId">The stored message id.</param>
/// <param name="Seq">The message sequence within the conversation.</param>
/// <param name="CreatedAtUnixMs">Creation time in Unix milliseconds.</param>
/// <param name="ReplyWindowClosed">Whether the reply was refused because the platform's reply window is closed.</param>
public readonly record struct AppendMessageResult(OpStatus Status, Guid MessageId, long Seq, long CreatedAtUnixMs, bool ReplyWindowClosed = false);
