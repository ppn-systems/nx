// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using System.Windows.Input;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

internal static class ConfirmedCommand
{
    /// <summary>
    /// Presses the button <paramref name="ask"/> is bound to, then answers the question it opened, with the tick when
    /// one is asked for. Ends when the request and what follows it ended.
    /// </summary>
    public static Task ThenConfirmAsync(this ICommand ask, DangerConfirmViewModel question)
    {
        ask.Execute(null);
        Assert.True(question.IsOpen, "The command asked nothing.");
        question.IsAcknowledged = question.NeedsAcknowledgement;
        return question.ConfirmCommand.ExecuteAsync(null);
    }
}
