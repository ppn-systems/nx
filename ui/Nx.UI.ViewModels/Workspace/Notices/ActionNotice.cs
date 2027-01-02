// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;

namespace Nx.UI.ViewModels.Workspace.Notices;

/// <summary>
/// What became of the last action of one place on screen: nothing to say when it was done, the reason when it was
/// refused, and "not known" when no answer came. A result that arrives after the place was left is raised as
/// <see cref="Late"/> instead of being shown there.
/// </summary>
public sealed partial class ActionNotice : ObservableObject
{
    private readonly LocalizationService _loc;

    internal ActionNotice(LocalizationService localization) => _loc = localization;

    /// <summary>Raised with the text of a failure that no longer belongs to what this place shows.</summary>
    internal event Action<string>? Late;

    /// <summary>Changes with every <see cref="Clear"/>: the same value means the same place is still shown.</summary>
    internal int Turn { get; private set; }

    private int _forgotten;
    private string _latest = string.Empty;

    // One sentence for each place that keeps its own: no other failure or action takes it away.
    private readonly List<(object Place, string Sentence)> _kept = [];

    /// <summary>What to show, or empty: the latest failure, then the sentences that are kept, one to a line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>True when <see cref="Text"/> has something to show.</summary>
    public bool HasText => !string.IsNullOrEmpty(this.Text);

    /// <summary>Forgets the failure: the place now shows something else.</summary>
    internal void Clear()
    {
        this.Turn++;
        this.Dismiss();
    }

    /// <summary>As <see cref="Clear"/>, and what is still on its way is not told at all: the account changed.</summary>
    internal void Forget()
    {
        _forgotten++;
        this.Clear();
    }

    /// <summary>Shows <paramref name="text"/> as the latest failure.</summary>
    internal void Show(string text)
    {
        _latest = text;
        this.Compose();
    }

    /// <summary>
    /// Keeps <paramref name="sentence"/> on show for <paramref name="place"/>, in the stead of what it kept before, until
    /// the place takes it back with an empty one or the member closes the notice.
    /// </summary>
    internal void Keep(object place, string sentence)
    {
        _ = _kept.RemoveAll(kept => kept.Place == place);
        if (sentence.Length > 0)
        {
            _kept.Add((place, sentence));
        }

        this.Compose();
    }

    [RelayCommand]
    private void Dismiss()
    {
        _kept.Clear();
        this.Show(string.Empty);
    }

    private void Compose()
        => this.Text = string.Join('\n', _kept.Select(static kept => kept.Sentence).Prepend(_latest).Where(static line => line.Length > 0).Distinct());

    /// <summary>Runs an action; true when the server did it.</summary>
    internal async Task<bool> RunAsync(Func<Task<OpStatus>> action, Func<OpStatus, string?>? refusalText = null, int? turn = null)
        => (await this.RunAsync(action, static status => status, refusalText, turn).ConfigureAwait(true)).Done;

    /// <summary>
    /// Runs an action whose answer carries more than a status. <paramref name="turn"/> is the place it was asked from,
    /// when that is not the one shown now.
    /// </summary>
    internal async Task<(bool Done, T? Value)> RunAsync<T>(Func<Task<T>> action, Func<T, OpStatus> statusOf, Func<OpStatus, string?>? refusalText = null, int? turn = null)
    {
        int asked = turn ?? this.Turn;
        int forgotten = _forgotten;
        this.Show(string.Empty);
        string failure;
        T? value = default;
        try
        {
            value = await action().ConfigureAwait(true);
            OpStatus status = statusOf(value);
            if (status == OpStatus.Ok)
            {
                return (true, value);
            }

            failure = refusalText?.Invoke(status) ?? this.RefusalText(status);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            failure = this.ThrownText(ex);
        }

        if (forgotten != _forgotten)
        {
            return (false, value);
        }

        if (asked == this.Turn)
        {
            this.Show(failure);
        }
        else
        {
            this.Late?.Invoke(failure);
        }

        return (false, value);
    }

    /// <summary>Records a thrown call and returns what to say about it: "not known" when no answer came.</summary>
    internal string ThrownText(Exception exception)
    {
        SessionCallGuard.Record(exception);
        return IsNoAnswer(exception) ? _loc.ActionUnconfirmedNotice : _loc.ActionFailedNotice;
    }

    private string RefusalText(OpStatus status)
        => status switch
        {
            OpStatus.Forbidden or OpStatus.Unauthorized => _loc.OmnichannelErrorNoPermission,
            OpStatus.RateLimited => _loc.RateLimitedNotice,
            OpStatus.Ok or OpStatus.NotFound or OpStatus.Invalid or OpStatus.Conflict or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale or _ => _loc.ActionFailedNotice,
        };

    private static bool IsNoAnswer(Exception exception)
        => exception is TimeoutException or SocketException or IOException or OperationCanceledException
            || exception.InnerException is TimeoutException or SocketException;
}
