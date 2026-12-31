// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Core.Contacts;

/// <summary>Where one page of a member search ended; passed back to get the next one.</summary>
public sealed record MemberSearchCursor(string SortName, Guid MemberId);

/// <summary>
/// One page of colleagues matching a search, without the signed-in member. <see cref="Next"/> is null on the last page.
/// </summary>
public sealed record MemberSearchPage(OpStatus Status, IReadOnlyList<ConversationMemberItem> Members, MemberSearchCursor? Next);
