// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Behaviors;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Enter in the composer sends or writes; it is never swallowed.</summary>
[Collection("Headless")]
public sealed class ComposerEnterKeyHeadlessTests
{
    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 0)]
    public Task Enter_IsTakenOnlyWhenItSends(bool canSend, bool handled, int sends)
        => SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                int sent = 0;
                RelayCommand command = new(() => sent++, () => canSend);
                KeyEventArgs enter = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };

                ComposerKeyboardBehavior.HandleComposerKeyDown(new TextBox(), enter, command, escapeCommand: null);

                Assert.Equal((handled, sends), (enter.Handled, sent));
            },
            CancellationToken.None);
}
