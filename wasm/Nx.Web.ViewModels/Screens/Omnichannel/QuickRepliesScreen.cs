// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>One name a quick reply may leave to be filled in.</summary>
/// <param name="Token">What stands in the text.</param>
/// <param name="LabelKey">The words of its button.</param>
/// <param name="ExampleKey">An invented value for the preview.</param>
public sealed record QuickReplyPlaceholder(string Token, string LabelKey, string ExampleKey);

/// <summary>
/// State of the <c>/quick-replies</c> page: the organization's shared quick replies only. A personal quick reply of the
/// signed-in member comes back with the list and is dropped before anything holds or counts it.
/// </summary>
public sealed partial class QuickRepliesScreen : IDisposable
{
    /// <summary>Most shared quick replies the server accepts.</summary>
    public const int MaxShared = 500;

    /// <summary>Longest accepted shortcut.</summary>
    public const int MaxShortcutLength = 32;

    /// <summary>Longest accepted title.</summary>
    public const int MaxTitleLength = 80;

    /// <summary>Longest accepted text.</summary>
    public const int MaxBodyLength = 4000;

    private static readonly QuickReplyPlaceholder[] s_placeholderTexts =
    [
        new("{{contact.name}}", "QuickReplies_Insert_ContactName", "QuickReplies_Example_ContactName"),
        new("{{contact.first_name}}", "QuickReplies_Insert_ContactFirstName", "QuickReplies_Example_ContactFirstName"),
        new("{{agent.name}}", "QuickReplies_Insert_AgentName", "QuickReplies_Example_AgentName"),
        new("{{account.name}}", "QuickReplies_Insert_AccountName", "QuickReplies_Example_AccountName"),
    ];

    private static readonly string[] s_placeholders = [.. s_placeholderTexts.Select(static p => p.Token)];

    private readonly ListLoad _list = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IQuickReplySocketClient?> _client;
    private readonly Func<string, bool> _can;
    private List<QuickReplySnapshot> _replies = [];
    private readonly ClientSubscription<IQuickReplySocketClient> _push;
    private bool _stale;
    private bool _refreshing;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live quick-reply client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    public QuickRepliesScreen(Func<IQuickReplySocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _push = new(pushing => pushing.SubscribeQuickRepliesChanged(this.OnQuickRepliesChanged));
    }

    /// <summary>Raised after a change from somebody else was loaded.</summary>
    public event Action? Changed;

    /// <summary>Gets each placeholder with the text keys of its button and of its invented example.</summary>
    public static IReadOnlyList<QuickReplyPlaceholder> PlaceholderTexts => s_placeholderTexts;

    /// <summary>Returns <paramref name="body"/> with each known placeholder replaced by what <paramref name="words"/> gives for it.</summary>
    public static string Fill(string body, Func<QuickReplyPlaceholder, string> words)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(words);
        foreach (QuickReplyPlaceholder placeholder in s_placeholderTexts)
        {
            if (body.Contains(placeholder.Token, StringComparison.Ordinal))
            {
                body = body.Replace(placeholder.Token, words(placeholder), StringComparison.Ordinal);
            }
        }

        return body;
    }

    /// <summary>The short code a title gives: its letters and digits without marks, words joined by a hyphen.</summary>
    public static string ShortcutFor(string? title)
    {
        StringBuilder code = new();
        foreach (char c in VietnameseText.Fold(title))
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')
            {
                _ = code.Append(c);
            }
            else if (code.Length > 0 && code[^1] != '-')
            {
                _ = code.Append('-');
            }
        }

        return code.ToString(0, Math.Min(code.Length, MaxShortcutLength)).Trim('-');
    }

    /// <summary>
    /// Puts <paramref name="token"/> where the text is selected (from <paramref name="start"/> to <paramref name="end"/>)
    /// and returns where the cursor then stands, or null when nothing was changed.
    /// </summary>
    public int? Insert(string token, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (this.Draft is not { } draft)
        {
            return null;
        }

        start = Math.Clamp(start, 0, draft.Body.Length);
        end = Math.Clamp(end, start, draft.Body.Length);
        if (draft.Body.Length - (end - start) + token.Length > MaxBodyLength)
        {
            return null;
        }

        draft.Body = string.Concat(draft.Body.AsSpan(0, start), token, draft.Body.AsSpan(end));
        return start + token.Length;
    }

    /// <summary>Gets the shared quick replies, in the server's order.</summary>
    public IReadOnlyList<QuickReplySnapshot> All => _replies;

    /// <summary>Gets or sets the search text.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Gets the shared quick replies matching <see cref="Query"/> in shortcut, title or text.</summary>
    public IReadOnlyList<QuickReplySnapshot> Visible
    {
        get
        {
            string query = VietnameseText.FoldQuery(this.Query).TrimStart('/');
            return
            [
                .. _replies.Where(r => VietnameseText.ContainsPrefolded(VietnameseText.Fold($"{r.Shortcut}\n{r.Title}\n{r.Body}"), query)),
            ];
        }
    }

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool IsLoaded => _list.IsLoaded;

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading => _list.IsLoading;

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey => _list.ErrorKey;

    /// <summary>Gets a value indicating whether the member may create, change and delete shared quick replies.</summary>
    public bool CanManage => _can(AdminPermissions.QuickReplyManage);

    /// <summary>Gets the open editor, or null.</summary>
    public QuickReplyDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="EditorErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets a value indicating whether somebody else changed the reply being edited.</summary>
    public bool ChangedElsewhere
        => !this.IsBusy && this.Draft?.Original is { } original && this.Find(original.Id) is { } current
            && current.UpdatedAtUnixMs != original.UpdatedAtUnixMs;

    /// <summary>Gets a value indicating whether somebody else deleted the reply being edited.</summary>
    public bool DeletedElsewhere
        => !this.IsBusy && this.IsLoaded && this.Draft?.Original is { } original && this.Find(original.Id) is null;

    /// <summary>Gets the reply awaiting delete confirmation, or null.</summary>
    public QuickReplySnapshot? PendingDelete { get; private set; }

    /// <summary>Gets a value indicating whether the reply awaiting deletion was changed since it was asked about.</summary>
    public bool PendingDeleteChanged
        => this.PendingDelete is { } pending && this.Find(pending.Id) is { } current && current.UpdatedAtUnixMs != pending.UpdatedAtUnixMs;

    /// <summary>Gets the localization key of the last delete error, or null.</summary>
    public string? DeleteErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Subscribes to change hints and lists with one request.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IQuickReplySocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        _push.Attach(client);
        await _list.RunAsync(
            () => client.ListQuickRepliesAsync(ct),
            static outcome => outcome.Status,
            outcome => _replies = [.. outcome.QuickReplies.Where(static r => r.Scope == QuickReplyScope.Organization)],
            ct).ConfigureAwait(false);
    }

    /// <summary>Opens the editor for a new shared quick reply.</summary>
    public void OpenCreate()
    {
        this.Draft = new QuickReplyDraft();
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the editor for an existing one.</summary>
    public void OpenEdit(QuickReplySnapshot reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        this.Draft = new QuickReplyDraft
        {
            Original = reply,
            Shortcut = reply.Shortcut,
            Title = reply.Title,
            Body = reply.Body,
            SortOrder = reply.SortOrder,
        };
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>Replaces what was typed with the other person's version.</summary>
    public void TakeTheirs()
    {
        if (this.Draft?.Original is { } original && this.Find(original.Id) is { } current)
        {
            this.OpenEdit(current);
        }
    }

    /// <summary>
    /// Keeps what was typed: the next save replaces the other person's version, or creates a new reply when they
    /// deleted it (without its files, which only the reply itself may carry over).
    /// </summary>
    public void KeepMine()
    {
        if (this.Draft?.Original is { } original)
        {
            this.Draft.Original = this.Find(original.Id);
        }
    }

    /// <summary>Saves the editor; on failure it stays open with what was typed.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IQuickReplySocketClient? client = _client();
        QuickReplyDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy || this.ChangedElsewhere || this.DeletedElsewhere)
        {
            return false;
        }

        string shortcut = FoldShortcut(draft.Shortcut);
        string title = draft.Title.Trim();
        (this.EditorErrorKey, FormField faulty) = this.Problem(draft, shortcut, title);
        this.FieldInError = faulty;
        if (this.EditorErrorKey is not null)
        {
            return false;
        }

        // "Send at once" is not offered here: what is stored goes back, and a new reply never asks to be sent unseen.
        QuickReplySnapshot sent = new(
            draft.Original?.Id ?? Guid.Empty,
            QuickReplyScope.Organization,
            Guid.Empty,
            shortcut,
            title,
            draft.Body,
            draft.Original?.SendImmediately ?? false,
            draft.SortOrder,
            draft.Original?.UpdatedAtUnixMs ?? 0,
            draft.Original?.AttachmentObjectIds ?? []);
        OpStatus? answered = null;
        bool saved = await _command.RunAsync(
            async () =>
            {
                OpStatus status = (await client.UpsertQuickReplyTemplateAsync(sent, ct).ConfigureAwait(false)).Status;
                answered = status;
                return status;
            },
            k => this.EditorErrorKey = k,
            ct,
            static status => status == OpStatus.Conflict ? "QuickReplies_Error_Duplicate"
                : status == OpStatus.Invalid ? "QuickReplies_Error_Invalid"
                : ScreenErrors.ForStatus(status)).ConfigureAwait(false);
        if (!saved)
        {
            this.FieldInError = answered == OpStatus.Conflict ? FormField.Shortcut : FormField.None;
            return false;
        }

        this.Draft = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks to confirm a deletion.</summary>
    public void RequestDelete(QuickReplySnapshot reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        this.PendingDelete = reply;
        this.DeleteErrorKey = null;
    }

    /// <summary>Closes the delete confirmation.</summary>
    public void CancelDelete() => this.PendingDelete = null;

    /// <summary>Deletes the confirmed reply.</summary>
    public async Task<bool> ConfirmDeleteAsync(CancellationToken ct = default)
    {
        IQuickReplySocketClient? client = _client();
        QuickReplySnapshot? reply = this.PendingDelete;
        if (client is null || reply is null || this.IsBusy)
        {
            return false;
        }

        if (!await _command.RunAsync(
            () => client.DeleteQuickReplyTemplateAsync(reply.Id, ct),
            k => this.DeleteErrorKey = k,
            ct).ConfigureAwait(false))
        {
            return false;
        }

        this.PendingDelete = null;
        _ = _replies.RemoveAll(r => r.Id == reply.Id);
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => _push.Dispose();

    // The server's folding of a shortcut: trimmed, one leading slash dropped, lower case.
    private static string FoldShortcut(string shortcut)
    {
        string value = shortcut.Trim();
        return (value.StartsWith('/') ? value[1..] : value).ToLowerInvariant();
    }

    private (string? Key, FormField Field) Problem(QuickReplyDraft draft, string shortcut, string title)
    {
        if (!Shortcut().IsMatch(shortcut))
        {
            return ("QuickReplies_Error_Shortcut", FormField.Shortcut);
        }

        if (title.Length is < 1 or > MaxTitleLength)
        {
            return ("QuickReplies_Error_Title", FormField.Title);
        }

        if (draft.Body.Length > MaxBodyLength || (draft.Body.Trim().Length == 0 && draft.AttachmentCount == 0))
        {
            return ("QuickReplies_Error_Body", FormField.Body);
        }

        if (Token().Matches(draft.Body).Any(m => !s_placeholders.Contains(m.Value, StringComparer.Ordinal)))
        {
            return ("QuickReplies_Error_Placeholder", FormField.Body);
        }

        return (draft.Original is null && _replies.Count >= MaxShared ? "QuickReplies_Error_Limit" : null, FormField.None);
    }

    private QuickReplySnapshot? Find(Guid id) => _replies.FirstOrDefault(r => r.Id == id);

    private void OnQuickRepliesChanged(QuickReplyScope scope)
    {
        if (scope == QuickReplyScope.Organization)
        {
            _ = this.RefreshAsync();
        }
    }

    // Hints that arrive while a list is in flight become one more list, not one each.
    private async Task RefreshAsync()
    {
        _stale = true;
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            while (_stale)
            {
                _stale = false;
                await this.LoadAsync().ConfigureAwait(false);
                this.Changed?.Invoke();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    [GeneratedRegex("^[a-z0-9_-]{1,32}$")]
    private static partial Regex Shortcut();

    // The innermost "{{" before a "}}", as the server's QuickReplyRules reads it.
    [GeneratedRegex(@"\{\{(?!\{)(?:(?!\{\{|\}\}).)*\}\}", RegexOptions.Singleline)]
    private static partial Regex Token();
}
