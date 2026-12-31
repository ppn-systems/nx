// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>The loaded entries of one day, in the browser's time zone, newest first.</summary>
public sealed record AuditDay(DateOnly Date, IReadOnlyList<AuditRow> Rows);
