// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;

namespace Nx.UI.Components.Views.Timeline.Polls;

/// <summary>
/// Create poll dialog overlay. Enter goes through the fields: it creates only a form that is complete, from the
/// question.
/// </summary>
public sealed partial class CreatePollDialogView : UserControl
{
    private const string OptionClass = "poll-option-input";

    /// <summary>Initializes a new <see cref="CreatePollDialogView"/>.</summary>
    public CreatePollDialogView()
    {
        this.InitializeComponent();
        // Before the dialog's own Enter, which confirms from any single-line input.
        this.AddHandler(KeyDownEvent, this.OnEnter, RoutingStrategies.Tunnel);
        this.PollAddOption.Click += (_, _) => this.FocusNewestOption();
    }

    private TextBox[] OptionBoxes()
        => [.. this.GetVisualDescendants().OfType<TextBox>().Where(static box => box.Classes.Contains(OptionClass))];

    // The field is only there once the list was laid out.
    private void FocusNewestOption()
        => Dispatcher.UIThread.Post(
            () =>
            {
                if (this.OptionBoxes() is [.., { } newest])
                {
                    _ = newest.Focus();
                    newest.BringIntoView();
                }
            },
            DispatcherPriority.Loaded);

    private void OnEnter(object? sender, KeyEventArgs e)
    {
        // With a word being composed, Enter belongs to the input method.
        if (e.Key != Key.Enter
            || e.KeyModifiers != KeyModifiers.None
            || e.Source is not TextBox source
            || ComposerKeyboardBehavior.IsComposing(source)
            || this.PollBackdrop.DataContext is not CreatePollDialogViewModel poll)
        {
            return;
        }

        TextBox[] options = this.OptionBoxes();
        if (ReferenceEquals(source, this.PollQuestionBox))
        {
            if (!poll.CanCreate)
            {
                _ = options.FirstOrDefault(static box => string.IsNullOrWhiteSpace(box.Text))?.Focus();
                e.Handled = true;
            }

            return;
        }

        int at = System.Array.IndexOf(options, source);
        if (at < 0)
        {
            return;
        }

        e.Handled = true;
        if (at + 1 < options.Length)
        {
            _ = options[at + 1].Focus();
        }
        else if (!string.IsNullOrWhiteSpace(source.Text) && poll.CanAddOption)
        {
            poll.AddOptionCommand.Execute(null);
            this.FocusNewestOption();
        }
    }
}
