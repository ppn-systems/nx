// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of appending a reply or an internal note.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="MessageId">The stored message id.</param>
/// <param name="Seq">The message sequence within the conversation.</param>
/// <param name="CreatedAtUnixMs">Creation time in Unix milliseconds.</param>
public readonly record struct OmniAppendMessageResult(OpStatus Status, Guid MessageId, long Seq, long CreatedAtUnixMs);
