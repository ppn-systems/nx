// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Latest-wins gate for list loads: each load takes a ticket and applies its response only while its ticket is
/// still the newest. Single-threaded use (WebAssembly); no locks.
/// </summary>
internal sealed class LoadSequence
{
    private long _latest;

    /// <summary>Gets the newest ticket handed out.</summary>
    public long Latest => _latest;

    /// <summary>Starts a load and returns its ticket.</summary>
    public long Begin() => ++_latest;

    /// <summary>Returns whether <paramref name="ticket"/> is the newest ticket.</summary>
    public bool IsCurrent(long ticket) => ticket == _latest;
}
