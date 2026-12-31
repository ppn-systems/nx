// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Messages;

/// <summary>What a message search answered: a status, and the hits when it is <see cref="OpStatus.Ok"/>.</summary>
/// <param name="Status">Anything but <see cref="OpStatus.Ok"/> means the search did not work, not that nothing matched.</param>
/// <param name="Messages">The hits, newest first; empty unless the status is <see cref="OpStatus.Ok"/>.</param>
public sealed record MessageSearchPage(OpStatus Status, IReadOnlyList<ChatMessageItem> Messages);
