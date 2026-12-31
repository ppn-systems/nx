// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Behaviors;

/// <summary>
/// The keyboard of a dialog drawn over other content. A dialog is open while its root is shown. It then takes the focus,
/// keeps Tab inside, lets no key reach what it covers, closes on Escape, confirms on Enter in an input of what is
/// confirmed and gives the focus back when it goes. Of several open dialogs only the one drawn on top acts. It fades in
/// each time it is shown, and takes input from the first moment.
/// </summary>
public static class DialogBehavior
{
    /// <summary>Marks the root of a dialog.</summary>
    public static readonly AttachedProperty<bool> IsDialogProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsDialog", typeof(DialogBehavior));

    /// <summary>What Escape runs: the command of the close button. A dialog without one cannot be closed.</summary>
    public static readonly AttachedProperty<ICommand?> CloseProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("Close", typeof(DialogBehavior));

    /// <summary>Whether a tap on the root itself, beside what the dialog shows, runs <see cref="CloseProperty"/>.</summary>
    public static readonly AttachedProperty<bool> CloseOnTapBesideProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("CloseOnTapBeside", typeof(DialogBehavior));

    /// <summary>
    /// What Enter in a single-line input runs. Set on the dialog's root, or on the part of it that holds the inputs
    /// whose text is part of what is confirmed: never above an input that searches, filters or picks. Never set for a
    /// confirm that deletes, recalls or removes something.
    /// </summary>
    public static readonly AttachedProperty<ICommand?> ConfirmProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("Confirm", typeof(DialogBehavior));

    /// <summary>Set above the dialogs: where the focus goes when what had it before a dialog is gone.</summary>
    public static readonly AttachedProperty<Func<InputElement?>?> FocusFallbackProperty =
        AvaloniaProperty.RegisterAttached<Control, Func<InputElement?>?>("FocusFallback", typeof(DialogBehavior));

    private static readonly AttachedProperty<Dialog?> s_dialogProperty =
        AvaloniaProperty.RegisterAttached<Control, Dialog?>("Dialog", typeof(DialogBehavior));

    private static readonly AttachedProperty<Layers?> s_layersProperty =
        AvaloniaProperty.RegisterAttached<TopLevel, Layers?>("Layers", typeof(DialogBehavior));

    static DialogBehavior()
    {
        _ = IsDialogProperty.Changed.AddClassHandler<Control>(static (root, e) =>
        {
            if (e.NewValue is true && root.GetValue(s_dialogProperty) is null)
            {
                _ = root.SetValue(s_dialogProperty, new Dialog(root));
            }
        });
        _ = CloseOnTapBesideProperty.Changed.AddClassHandler<Control>(static (root, e) =>
        {
            root.PointerPressed -= OnPressedBeside;
            if (e.NewValue is true)
            {
                root.PointerPressed += OnPressedBeside;
            }
        });
    }

    /// <summary>
    /// Whether a dialog that opens focuses itself and not its first text input, so that no on-screen keyboard jumps up.
    /// </summary>
    public static bool KeepsSoftKeyboardClosed { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>Gets <see cref="IsDialogProperty"/>.</summary>
    public static bool GetIsDialog(Control element) => Required(element).GetValue(IsDialogProperty);

    /// <summary>Sets <see cref="IsDialogProperty"/>.</summary>
    public static void SetIsDialog(Control element, bool value) => Required(element).SetValue(IsDialogProperty, value);

    /// <summary>Sets <see cref="CloseOnTapBesideProperty"/>.</summary>
    public static void SetCloseOnTapBeside(Control element, bool value) => Required(element).SetValue(CloseOnTapBesideProperty, value);

    /// <summary>Sets <see cref="CloseProperty"/>.</summary>
    public static void SetClose(Control element, ICommand? value) => Required(element).SetValue(CloseProperty, value);

    /// <summary>Gets <see cref="ConfirmProperty"/>.</summary>
    public static ICommand? GetConfirm(Control element) => Required(element).GetValue(ConfirmProperty);

    /// <summary>Sets <see cref="FocusFallbackProperty"/>.</summary>
    public static void SetFocusFallback(Control element, Func<InputElement?>? value) => Required(element).SetValue(FocusFallbackProperty, value);

    /// <summary>Whether a dialog is open in the window of <paramref name="element"/>.</summary>
    public static bool HasOpenDialog(Visual element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return TopLevel.GetTopLevel(element)?.GetValue(s_layersProperty) is { Open.Count: > 0 };
    }

    /// <summary>The root of the dialog drawn on top in the window of <paramref name="element"/>, or null.</summary>
    public static Control? TopOf(Visual element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return TopLevel.GetTopLevel(element)?.GetValue(s_layersProperty)?.TopRoot;
    }

    /// <summary>
    /// Does to the top dialog of the window of <paramref name="element"/> what Escape does. A running composition is
    /// committed and nothing closes. An open drop-down closes first. <paramref name="stepBack"/> is asked next with the
    /// dialog's root: it returns true when it went back a page inside the dialog. A dialog without a close command, or
    /// with a disabled close button, stays. Returns false when no dialog is open.
    /// </summary>
    public static bool CloseTop(Visual element, Func<Control, bool>? stepBack = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        return TopLevel.GetTopLevel(element)?.GetValue(s_layersProperty) is { } layers && layers.CloseTop(stepBack);
    }

    private static Control Required(Control element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element;
    }

    // Only the root itself: a press on anything the dialog shows comes from that, not from the root.
    private static void OnPressedBeside(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control root && ReferenceEquals(e.Source, root))
        {
            root.GetValue(CloseProperty)?.Execute(null);
        }
    }

    // A drop-down or a flyout is drawn outside its dialog, so the way up goes through the popup's owner.
    private static bool IsWithin(Visual? node, Visual root)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, root))
            {
                return true;
            }

            // The way ends at the window: what holds a window leads back down into it.
            node = node is OverlayPopupHost or PopupRoot
                ? (node as StyledElement)?.Parent as Visual
                : node is TopLevel ? null : node.GetVisualParent();
        }

        return false;
    }

    private static Popup? PopupOf(Visual? node)
    {
        while (node is not null)
        {
            if (node is OverlayPopupHost or PopupRoot)
            {
                return (node as StyledElement)?.Parent as Popup;
            }

            node = node.GetVisualParent();
        }

        return null;
    }

    private static bool CanTakeFocus(InputElement element)
        => element.Focusable && element.IsEffectivelyVisible && element.IsEffectivelyEnabled
            && TopLevel.GetTopLevel(element) is not null;

    private static InputElement? Focused(TopLevel window) => window.FocusManager?.GetFocusedElement() as InputElement;

    /// <summary>One dialog root: it follows whether it is shown.</summary>
    private sealed class Dialog : IDisposable
    {
        private readonly List<Visual> _watched = [];
        private readonly Control _root;
        private Layers? _layers;
        private CancellationTokenSource? _fade;

        public Dialog(Control root)
        {
            _root = root;
            root.Focusable = true;
            root.FocusAdorner = null;
            root.AttachedToVisualTree += (_, _) => this.Watch();
            root.DetachedFromVisualTree += (_, _) => this.Unwatch();
            if (TopLevel.GetTopLevel(root) is not null)
            {
                this.Watch();
            }
        }

        public Control Root => _root;

        public InputElement? Previous { get; set; }

        // Ends the fade: a dialog that is hidden or taken out of the tree does not keep one running.
        public void Dispose()
        {
            _fade?.Cancel();
            _fade?.Dispose();
            _fade = null;
        }

        private void Watch()
        {
            this.Unwatch();
            for (Visual? node = _root; node is not null; node = node.GetVisualParent())
            {
                node.PropertyChanged += this.OnAncestorChanged;
                _watched.Add(node);
            }

            this.Sync();
        }

        private void Unwatch()
        {
            foreach (Visual node in _watched)
            {
                node.PropertyChanged -= this.OnAncestorChanged;
            }

            _watched.Clear();
            this.Dispose();
            _layers?.Remove(this);
            _layers = null;
        }

        private void OnAncestorChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty)
            {
                this.Sync();
            }
        }

        private void Sync()
        {
            if (TopLevel.GetTopLevel(_root) is not { } window)
            {
                return;
            }

            if (_watched.TrueForAll(static node => node.IsVisible))
            {
                if (_layers is null)
                {
                    _layers = window.GetValue(s_layersProperty);
                    if (_layers is null)
                    {
                        _layers = new Layers(window);
                        _ = window.SetValue(s_layersProperty, _layers);
                    }

                    _layers.Add(this);
                    this.FadeIn();
                }
            }
            else
            {
                this.Dispose();
                _layers?.Remove(this);
                _layers = null;
            }
        }

        // The app's motion tokens: a window without them does not move.
        private void FadeIn()
        {
            this.Dispose();
            if (!_root.TryFindResource("Nx.Motion.Dialog", out object? duration) || duration is not TimeSpan length
                || !_root.TryFindResource("Nx.Motion.Easing", out object? curve) || curve is not Easing easing)
            {
                return;
            }

            Animation fade = new()
            {
                Duration = length,
                Easing = easing,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                },
            };
            _fade = new CancellationTokenSource();
            _ = fade.RunAsync(_root, _fade.Token);
        }
    }

    /// <summary>The open dialogs of one window. It listens to the window only while there is one.</summary>
    private sealed class Layers(TopLevel window)
    {
        public List<Dialog> Open { get; } = [];

        public Control? TopRoot => this.Top()?.Root;

        public void Add(Dialog dialog)
        {
            if (this.Open.Count == 0)
            {
                window.AddHandler(InputElement.KeyDownEvent, this.OnKeyDownFirst, RoutingStrategies.Tunnel);
                window.AddHandler(InputElement.KeyDownEvent, this.OnKeyDownLast, RoutingStrategies.Bubble);
                window.AddHandler(InputElement.TextInputEvent, this.OnTextInput, RoutingStrategies.Tunnel);
                window.AddHandler(InputElement.GettingFocusEvent, this.OnGettingFocus);
            }

            dialog.Previous = Focused(window);
            this.Open.Add(dialog);
            if (ReferenceEquals(this.Top(), dialog))
            {
                // A dialog that opens over a word being composed must not lose the word.
                if (dialog.Previous is TextBox composing)
                {
                    _ = ComposerKeyboardBehavior.CommitComposition(composing, dialog.Root);
                }

                _ = dialog.Root.Focus();

                // The inputs are only there once the dialog was laid out.
                Dispatcher.UIThread.Post(() => this.FocusFirstInput(dialog), DispatcherPriority.Loaded);
            }
        }

        public void Remove(Dialog dialog)
        {
            if (!this.Open.Remove(dialog))
            {
                return;
            }

            if (this.Open.Count == 0)
            {
                window.RemoveHandler(InputElement.KeyDownEvent, this.OnKeyDownFirst);
                window.RemoveHandler(InputElement.KeyDownEvent, this.OnKeyDownLast);
                window.RemoveHandler(InputElement.TextInputEvent, this.OnTextInput);
                window.RemoveHandler(InputElement.GettingFocusEvent, this.OnGettingFocus);
            }

            // A dialog over this one remembered something inside it: it takes over what this one remembered.
            foreach (Dialog other in this.Open.Where(other => IsWithin(other.Previous, dialog.Root)))
            {
                other.Previous = dialog.Previous;
            }

            InputElement? focused = Focused(window);
            if (focused is null || !focused.IsEffectivelyVisible || IsWithin(focused, dialog.Root))
            {
                this.GiveBack(dialog);
            }
        }

        private void GiveBack(Dialog closed)
        {
            Dialog? top = this.Top();
            InputElement? target = closed.Previous;
            if (target is not null && CanTakeFocus(target) && (top is null || IsWithin(target, top.Root)))
            {
                _ = target.Focus();
            }
            else if (top is not null)
            {
                _ = top.Root.Focus();
                this.FocusFirstInput(top);
            }
            else if (closed.Root.GetVisualAncestors().OfType<Control>()
                .Select(static ancestor => ancestor.GetValue(FocusFallbackProperty))
                .FirstOrDefault(static fallback => fallback is not null)?.Invoke() is { } other
                && CanTakeFocus(other))
            {
                _ = other.Focus();
            }
        }

        private void FocusFirstInput(Dialog dialog)
        {
            if (KeepsSoftKeyboardClosed
                || !ReferenceEquals(this.Top(), dialog)
                || !ReferenceEquals(Focused(window), dialog.Root))
            {
                return;
            }

            _ = dialog.Root.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(static input => !input.IsReadOnly && CanTakeFocus(input))?
                .Focus();
        }

        public bool CloseTop(Func<Control, bool>? stepBack)
        {
            if (this.Top() is not { } top)
            {
                return false;
            }

            if (Focused(window) is TextBox composing && ComposerKeyboardBehavior.IsComposing(composing))
            {
                _ = ComposerKeyboardBehavior.CommitComposition(composing, top.Root);
            }
            else if (!CloseDropDown(top.Root) && stepBack?.Invoke(top.Root) != true)
            {
                Close(top);
            }

            return true;
        }

        // The one drawn last, whatever the order they opened in.
        private Dialog? Top()
        {
            Dialog? top = null;
            foreach (Dialog dialog in this.Open)
            {
                if (top is null || IsDrawnOver(dialog.Root, top.Root))
                {
                    top = dialog;
                }
            }

            return top;
        }

        private static bool IsDrawnOver(Visual first, Visual second)
        {
            List<Visual> one = [first, .. first.GetVisualAncestors()];
            List<Visual> two = [second, .. second.GetVisualAncestors()];
            int a = one.Count - 1;
            int b = two.Count - 1;
            while (a >= 0 && b >= 0 && ReferenceEquals(one[a], two[b]))
            {
                a--;
                b--;
            }

            // One holds the other: the inner one is on top.
            if (a < 0 || b < 0)
            {
                return b < 0;
            }

            if (one[a].ZIndex != two[b].ZIndex)
            {
                return one[a].ZIndex > two[b].ZIndex;
            }

            List<Visual> siblings = [.. one[a + 1].GetVisualChildren()];
            return siblings.IndexOf(one[a]) > siblings.IndexOf(two[b]);
        }

        private void OnKeyDownFirst(object? sender, KeyEventArgs e)
        {
            if (this.Top() is not { } top)
            {
                return;
            }

            Visual? source = e.Source as Visual;
            if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                if (PopupOf(source) is null)
                {
                    this.MoveFocus(top, e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
                    e.Handled = true;
                }

                return;
            }

            // The focus is outside: the key was meant for what the dialog covers.
            if (!IsWithin(source, top.Root))
            {
                e.Handled = true;
                _ = top.Root.Focus();
                if (e.Key == Key.Escape)
                {
                    Close(top);
                }
            }
        }

        private void OnKeyDownLast(object? sender, KeyEventArgs e)
        {
            // A multi-line input takes Enter itself, so that only a single-line one ever confirms.
            if (this.Top() is not { } top || (e.Source is TextBox composing && ComposerKeyboardBehavior.IsComposing(composing)))
            {
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (PopupOf(e.Source as Visual) is { } popup)
                {
                    popup.IsOpen = false;
                }
                else if (!CloseDropDown(top.Root))
                {
                    Close(top);
                }

                e.Handled = true;
            }
            else if (e.Key == Key.Enter
                && e.KeyModifiers == KeyModifiers.None
                && e.Source is TextBox input)
            {
                ICommand? confirm = input.GetVisualAncestors().OfType<Control>()
                    .TakeWhile(node => IsWithin(node, top.Root))
                    .Select(static node => node.GetValue(ConfirmProperty))
                    .FirstOrDefault(static command => command is not null);
                if (confirm is not null)
                {
                    e.Handled = Run(top.Root, confirm);
                }
            }
        }

        private static void Close(Dialog dialog)
        {
            if (dialog.Root.GetValue(CloseProperty) is { } close)
            {
                _ = Run(dialog.Root, close);
            }
        }

        // A key does what the button does: a busy dialog that disabled its button keeps its rule.
        private static bool Run(Visual root, ICommand command)
        {
            Button? button = root.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(candidate => ReferenceEquals(candidate.Command, command));
            if (button is { IsEffectivelyEnabled: false } || !command.CanExecute(null))
            {
                return false;
            }

            command.Execute(null);
            return true;
        }

        private static bool CloseDropDown(Visual root)
        {
            foreach (Visual node in root.GetVisualDescendants())
            {
                switch (node)
                {
                    case ComboBox { IsDropDownOpen: true } list:
                        list.IsDropDownOpen = false;
                        return true;
                    case CalendarDatePicker { IsDropDownOpen: true } date:
                        date.IsDropDownOpen = false;
                        return true;
                    case Button { Flyout: { IsOpen: true } flyout }:
                        flyout.Hide();
                        return true;
                    // A picker without such a property, like the time picker, draws a popup of its template.
                    case Popup { IsOpen: true } popup:
                        popup.IsOpen = false;
                        return true;
                    default:
                        break;
                }
            }

            return false;
        }

        private void MoveFocus(Dialog top, int step)
        {
            List<InputElement> stops =
            [
                .. top.Root.GetVisualDescendants().OfType<InputElement>()
                    .Where(static element => element.IsTabStop && CanTakeFocus(element)),
            ];

            if (stops.Count == 0)
            {
                _ = top.Root.Focus();
                return;
            }

            int current = stops.IndexOf(Focused(window)!);
            int next = current < 0
                ? (step > 0 ? 0 : stops.Count - 1)
                : (current + step + stops.Count) % stops.Count;
            _ = stops[next].Focus(NavigationMethod.Tab, step < 0 ? KeyModifiers.Shift : KeyModifiers.None);
        }

        private void OnTextInput(object? sender, TextInputEventArgs e)
        {
            if (this.Top() is { } top && !IsWithin(e.Source as Visual, top.Root))
            {
                e.Handled = true;
            }
        }

        private void OnGettingFocus(object? sender, FocusChangingEventArgs e)
        {
            if (this.Top() is not { } top || e.NewFocusedElement is not Visual next)
            {
                return;
            }

            // A click or a tap on blank space of the dialog would take the focus, and a composition, from its input.
            bool fromInput = e.NavigationMethod == NavigationMethod.Pointer
                && ReferenceEquals(next, top.Root)
                && e.OldFocusedElement is TextBox input
                && IsWithin(input, top.Root);

            // What holds the dialog covers nothing: a composition in it is ended by parking the focus there.
            if (fromInput || (!IsWithin(next, top.Root) && !next.IsVisualAncestorOf(top.Root)))
            {
                _ = e.TryCancel();
            }
        }
    }
}
