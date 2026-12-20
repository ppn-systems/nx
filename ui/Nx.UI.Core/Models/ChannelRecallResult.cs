// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Models;

/// <summary>Outcome of recalling an agent-sent channel message.</summary>
/// <param name="Status">The server's answer to the request.</param>
/// <param name="Confirmed">Completes <c>true</c> when the recalled push arrived, <c>false</c> when none arrived within the confirmation window or the request was not accepted; it never faults.</param>
public sealed record ChannelRecallResult(OpStatus Status, Task<bool> Confirmed);
