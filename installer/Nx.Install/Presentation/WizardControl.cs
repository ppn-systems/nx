// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Presentation;

/// <summary>What a control of the window is.</summary>
internal enum ControlKind
{
    Text = 0,
    Note = 1,
    Warning = 2,
    Radio = 3,
    Combo = 4,
    Button = 5,
    Check = 6,
    Link = 7,
    Progress = 8,
}

/// <summary>A rectangle in the window's logical units, which are scaled when painted.</summary>
internal readonly record struct Box(int X, int Y, int Width, int Height)
{
    internal bool Contains(int x, int y) => x >= this.X && x < this.X + this.Width && y >= this.Y && y < this.Y + this.Height;
}

/// <summary>One control of the current step. The window only paints these and hands the input back.</summary>
internal sealed record WizardControl(int Id, ControlKind Kind, string Text, Box Bounds)
{
    internal bool Enabled { get; init; } = true;

    internal bool Checked { get; init; }

    internal bool Primary { get; init; }

    internal bool Danger { get; init; }

    internal double Value { get; init; }

    /// <summary>Plain words painted before a link's own, on the same line.</summary>
    internal string Prefix { get; init; } = string.Empty;

    internal bool Focusable => this.Enabled
        && this.Kind is ControlKind.Radio or ControlKind.Combo or ControlKind.Button or ControlKind.Check or ControlKind.Link;
}
