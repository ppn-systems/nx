// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nx.UI.Components.Controls;

/// <summary>Answers for the choice of a closed <see cref="LabelledComboBox"/> with the words the box shows.</summary>
internal sealed class LabelledComboBoxAutomationPeer : ComboBoxAutomationPeer
{
    private readonly ChoicePeer _choice;

    public LabelledComboBoxAutomationPeer(LabelledComboBox owner)
        : base(owner)
    {
        _choice = new ChoicePeer(this, owner);
        owner.PropertyChanged += (_, e) =>
        {
            if (e.Property == LabelledComboBox.SelectionNameProperty)
            {
                _choice.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue, e.NewValue);
            }
        };
    }

    protected override IReadOnlyList<AutomationPeer>? GetSelectionCore()
        => this.ExpandCollapseState == ExpandCollapseState.Collapsed && this.Owner.SelectedItem is not null
            ? [_choice]
            : base.GetSelectionCore();

    private sealed class ChoicePeer(AutomationPeer parent, LabelledComboBox box) : UnrealizedElementAutomationPeer
    {
        protected override string? GetNameCore() => box.SelectionName;

        protected override AutomationPeer? GetParentCore() => parent;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

        protected override string GetClassNameCore() => nameof(ComboBoxItem);

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override string? GetAutomationIdCore() => null;

        protected override string? GetAcceleratorKeyCore() => null;

        protected override string? GetAccessKeyCore() => null;
    }
}
