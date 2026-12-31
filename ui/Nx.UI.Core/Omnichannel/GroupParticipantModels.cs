// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Omnichannel;

/// <summary>One person who has written in a group conversation. Carries no phone and no avatar.</summary>
public sealed record GroupParticipantItem(string ProviderUserId, string DisplayName, DateTimeOffset LastMessageAt);

/// <summary>Participants of a group conversation with the provider's total member count.</summary>
public sealed record GroupParticipantList(OpStatus Status, int GroupMemberCount, bool Truncated, IReadOnlyList<GroupParticipantItem> Items);
