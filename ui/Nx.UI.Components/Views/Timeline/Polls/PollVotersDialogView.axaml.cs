// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;

namespace Nx.UI.Components.Views.Timeline.Polls;

/// <summary>Who voted in a poll: a sheet on a phone, a dialog elsewhere.</summary>
public sealed partial class PollVotersDialogView : UserControl
{
    // A sheet leaves this much of what it covers in sight.
    private const double MaxShare = 0.8;

    /// <summary>Initializes a new <see cref="PollVotersDialogView"/>.</summary>
    public PollVotersDialogView()
    {
        this.InitializeComponent();
        this.SizeChanged += (_, e) => this.VotersCard.MaxHeight = e.NewSize.Height * MaxShare;
    }
}
