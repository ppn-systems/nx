// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.ViewModels.Shell.Notifications;

namespace Nx.UI.ViewModels.Shell;

/// <summary>
/// The one notice that names every organization whose session the server ended, until the user closes it, acts on it or
/// signs in again. It names organizations only.
/// </summary>
internal sealed class EndedSessionNotice
{
    private readonly NotificationToastViewModel _toast;
    private readonly LocalizationService _loc;
    private readonly Action<ServerAccountDescriptor> _signInAgain;
    private readonly List<Ended> _ended = [];

    /// <summary>Initializes a new <see cref="EndedSessionNotice"/>.</summary>
    /// <param name="toast">The toast banner.</param>
    /// <param name="localization">Localized texts.</param>
    /// <param name="signInAgain">Opens the choose-server screen for an account.</param>
    public EndedSessionNotice(
        NotificationToastViewModel toast,
        LocalizationService localization,
        Action<ServerAccountDescriptor> signInAgain)
    {
        _toast = toast;
        _loc = localization;
        _signInAgain = signInAgain;
    }

    /// <summary>Whether some account is still named.</summary>
    public bool IsUp => _ended.Count > 0;

    /// <summary>Names one more account.</summary>
    /// <param name="account">The account whose session ended.</param>
    /// <param name="organizationName">The current name of its organization.</param>
    /// <param name="wasOnScreen">Whether the user was looking at it; the notice then stays.</param>
    public void Add(ServerAccountDescriptor account, string organizationName, bool wasOnScreen)
    {
        _ = _ended.RemoveAll(ended => IsOf(ended, account.ScopeKey));
        _ended.Add(new Ended(account, organizationName, wasOnScreen));
        this.Publish();
    }

    /// <summary>The account is signed in again, or its sign-in was opened: it is named no more.</summary>
    /// <param name="scopeKey">The scope key of the account.</param>
    public void Forget(string scopeKey)
    {
        if (_ended.RemoveAll(ended => IsOf(ended, scopeKey)) == 0)
        {
            return;
        }

        if (_ended.Count == 0)
        {
            _toast.WithdrawStanding();
        }
        else
        {
            this.Publish();
        }
    }

    /// <summary>Words the notice in the language now chosen.</summary>
    public void Relocalize()
    {
        if (this.IsUp)
        {
            (string title, string subtitle) = this.Word();
            _toast.RewordStanding(title, subtitle);
        }
    }

    private (string Title, string Subtitle) Word()
        => (_loc.SessionEndedTitle,
            _loc.Format(nameof(LocalizationService.SessionEndedToastSubtitleFormat), string.Join(", ", _ended.Select(static ended => ended.OrganizationName))));

    private static bool IsOf(Ended ended, string scopeKey)
        => string.Equals(ended.Account.ScopeKey, scopeKey, StringComparison.Ordinal);

    private void Publish()
    {
        // The account the user was looking at is the one to sign in to first.
        ServerAccountDescriptor target = (_ended.Find(static ended => ended.WasOnScreen) ?? _ended[0]).Account;
        (string title, string subtitle) = this.Word();
        _toast.ShowStanding(
            title,
            subtitle,
            _ended.Exists(static ended => ended.WasOnScreen),
            () =>
            {
                this.Forget(target.ScopeKey);
                _signInAgain(target);
            },
            _ended.Clear);
    }

    private sealed record Ended(ServerAccountDescriptor Account, string OrganizationName, bool WasOnScreen);
}
