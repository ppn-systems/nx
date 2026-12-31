// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Messages;

/// <summary>One member who voted for an option.</summary>
/// <param name="MemberId">Voter.</param>
/// <param name="DisplayName">Name to show.</param>
public sealed record PollVoterItem(Guid MemberId, string DisplayName);
