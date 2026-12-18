// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Result of synchronizing the caller's personal conversation labels.
/// </summary>
public sealed record SyncConversationLabelsResult(OpStatus Status, IReadOnlyList<ConversationLabelRecord> Labels);
