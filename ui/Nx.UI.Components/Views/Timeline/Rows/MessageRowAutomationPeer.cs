// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>A screen reader that walks into a message finds the buttons a pointer would bring.</summary>
internal sealed class MessageRowAutomationPeer(Control row, Action reach) : ControlAutomationPeer(row)
{
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        reach();
        // A part that was just built has its insides only once it is laid out.
        this.Owner.UpdateLayout();
        return base.GetChildrenCore();
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.None;

    protected override bool IsContentElementCore() => false;

    protected override bool IsControlElementCore() => false;
}
