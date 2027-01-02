// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Composer.Panels;

/// <summary>Quick-reply library: toolbar flyout list, search and create/edit/delete editor.</summary>
public sealed partial class QuickReplyLibraryViewModel : ObservableObject
{
    private readonly IQuickReplyWorkspaceSession _session;
    private readonly Func<IReadOnlyList<QuickReplyTemplate>> _currentReplies;
    private readonly Action<IReadOnlyList<QuickReplyTemplate>> _applyReplies;
    private readonly Action<QuickReplyTemplate> _insert;
    private readonly Func<bool> _canHandle;
    private readonly Func<bool> _canManageShared;
    private readonly Action _clearSaveError;
    private readonly Action<OpStatus> _reportSaveFailure;
    private readonly Action _clearDeleteError;
    private readonly Action<OpStatus> _reportDeleteFailure;
    private readonly Func<string, string>? _preview;
    private Guid _editingQuickReplyId;
    private QuickReplyScope _editingQuickReplyScope = QuickReplyScope.Personal;

    /// <summary>Creates the library over the quick replies of a session and the facade callbacks.</summary>
    /// <param name="session">Quick replies of the session, used for the upsert/delete calls.</param>
    /// <param name="currentReplies">Returns the cached quick replies.</param>
    /// <param name="applyReplies">Applies a (possibly optimistic) reply list to the cache and the composer.</param>
    /// <param name="insert">Inserts a reply into the composer.</param>
    /// <param name="canHandle">True when the member holds the omnichannel handle permission.</param>
    /// <param name="canManageShared">True when the member may manage organization-shared replies.</param>
    /// <param name="clearSaveError">Clears the error of saving a reply.</param>
    /// <param name="reportSaveFailure">Reports a failed save.</param>
    /// <param name="clearDeleteError">Clears the error of deleting a reply.</param>
    /// <param name="reportDeleteFailure">Reports a failed delete.</param>
    /// <param name="preview">Fills a reply's placeholders for its card; without it the card shows the reply as written.</param>
    public QuickReplyLibraryViewModel(
        IQuickReplyWorkspaceSession session,
        Func<IReadOnlyList<QuickReplyTemplate>> currentReplies,
        Action<IReadOnlyList<QuickReplyTemplate>> applyReplies,
        Action<QuickReplyTemplate> insert,
        Func<bool> canHandle,
        Func<bool> canManageShared,
        Action clearSaveError,
        Action<OpStatus> reportSaveFailure,
        Action clearDeleteError,
        Action<OpStatus> reportDeleteFailure,
        Func<string, string>? preview = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(currentReplies);
        ArgumentNullException.ThrowIfNull(applyReplies);
        ArgumentNullException.ThrowIfNull(insert);
        ArgumentNullException.ThrowIfNull(canHandle);
        ArgumentNullException.ThrowIfNull(canManageShared);
        ArgumentNullException.ThrowIfNull(clearSaveError);
        ArgumentNullException.ThrowIfNull(reportSaveFailure);
        ArgumentNullException.ThrowIfNull(clearDeleteError);
        ArgumentNullException.ThrowIfNull(reportDeleteFailure);
        _preview = preview;
        _session = session;
        _currentReplies = currentReplies;
        _applyReplies = applyReplies;
        _insert = insert;
        _canHandle = canHandle;
        _canManageShared = canManageShared;
        _clearSaveError = clearSaveError;
        _reportSaveFailure = reportSaveFailure;
        _clearDeleteError = clearDeleteError;
        _reportDeleteFailure = reportDeleteFailure;
    }

    /// <summary>All quick-reply cards managed from the composer toolbar flyout.</summary>
    public ObservableRangeList<QuickReplyEntryViewModel> QuickReplyEntries { get; } = [];

    /// <summary>Quick-reply cards filtered by <see cref="QuickReplySearchQuery"/>.</summary>
    public ObservableRangeList<QuickReplyEntryViewModel> FilteredQuickReplyEntries { get; } = [];

    /// <summary>Search filter inside the composer toolbar quick-reply flyout.</summary>
    [ObservableProperty]
    public partial string QuickReplySearchQuery { get; set; } = string.Empty;

    /// <summary>True when the inline quick-reply create/edit form is open.</summary>
    [ObservableProperty]
    public partial bool IsQuickReplyEditorOpen { get; set; }

    /// <summary>Quick-reply shortcut input (e.g. <c>/schedule</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyShortcutInput { get; set; } = string.Empty;

    /// <summary>Quick-reply short title input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyTitleInput { get; set; } = string.Empty;

    /// <summary>Quick-reply message content input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyContentInput { get; set; } = string.Empty;

    /// <summary>True when the quick-reply being created is shared with the organization.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial bool IsQuickReplyShared { get; set; }

    /// <summary>True when the quick-reply editor is changing an existing reply (its scope is then read-only).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuickReplyScopeToggle))]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial bool IsEditingExistingQuickReply { get; set; }

    /// <summary>True when the "shared with organization" scope toggle is offered in the quick-reply editor.</summary>
    public bool ShowQuickReplyScopeToggle => _canManageShared() && !this.IsEditingExistingQuickReply;

    /// <summary>True when <see cref="FilteredQuickReplyEntries"/> contains at least one item.</summary>
    public bool HasFilteredQuickReplies => this.FilteredQuickReplyEntries.Count > 0;

    /// <summary>True when the inline quick-reply editor has valid shortcut, title, and content.</summary>
    public bool CanSaveQuickReply
        => _canHandle()
            && this.CanWriteQuickReplyScope(this.IsEditingExistingQuickReply ? _editingQuickReplyScope : this.PendingQuickReplyScope)
            && !string.IsNullOrWhiteSpace(this.QuickReplyShortcutInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyTitleInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyContentInput);

    private QuickReplyScope PendingQuickReplyScope
        => this.IsQuickReplyShared && _canManageShared() ? QuickReplyScope.Organization : QuickReplyScope.Personal;

    /// <summary>Rebuilds the entry cards (and the filtered view) from <paramref name="replies"/>.</summary>
    /// <param name="replies">Quick replies to show.</param>
    public void Rebuild(IReadOnlyList<QuickReplyTemplate> replies)
    {
        ArgumentNullException.ThrowIfNull(replies);
        List<QuickReplyEntryViewModel> entries = new(replies.Count);
        for (int i = 0; i < replies.Count; i++)
        {
            entries.Add(new QuickReplyEntryViewModel(
                replies[i],
                _insert,
                this.EditQuickReplyCore,
                this.DeleteQuickReplyCoreAsync,
                _canHandle() && this.CanWriteQuickReplyScope(replies[i].Scope)));
        }

        this.QuickReplyEntries.ReplaceAll(entries);
        this.RefreshPreviews();
        this.FilterQuickReplyEntries();
    }

    /// <summary>Fills the card previews again, for another conversation or another name.</summary>
    public void RefreshPreviews()
    {
        if (_preview is null)
        {
            return;
        }

        for (int i = 0; i < this.QuickReplyEntries.Count; i++)
        {
            this.QuickReplyEntries[i].Preview = _preview(this.QuickReplyEntries[i].Content);
        }
    }

    /// <summary>Raises the permission-dependent change notifications after the omnichannel permissions changed.</summary>
    public void NotifyPermissionsChanged()
    {
        this.OnPropertyChanged(nameof(this.ShowQuickReplyScopeToggle));
        this.OnPropertyChanged(nameof(this.CanSaveQuickReply));
        this.SaveQuickReplyCommand.NotifyCanExecuteChanged();
    }

    partial void OnQuickReplyShortcutInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnQuickReplyTitleInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnQuickReplyContentInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnIsQuickReplySharedChanged(bool value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnIsEditingExistingQuickReplyChanged(bool value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnQuickReplySearchQueryChanged(string value)
    {
        _ = value;
        this.FilterQuickReplyEntries();
    }

    private static string NormalizeQuickReplyShortcut(string? shortcut)
    {
        string trimmed = (shortcut ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        return (trimmed.StartsWith('/') ? trimmed : "/" + trimmed).ToLowerInvariant();
    }

    private void NotifySaveQuickReplyChanged(object? changed)
    {
        _ = changed;
        this.SaveQuickReplyCommand.NotifyCanExecuteChanged();
    }

    private bool CanWriteQuickReplyScope(QuickReplyScope scope)
        => scope == QuickReplyScope.Organization ? _canManageShared() : _canHandle();

    [RelayCommand]
    private void OpenNewQuickReplyEditor()
    {
        if (!_canHandle())
        {
            return;
        }

        _editingQuickReplyId = Guid.Empty;
        _editingQuickReplyScope = QuickReplyScope.Personal;
        this.IsEditingExistingQuickReply = false;
        this.IsQuickReplyShared = false;
        _clearSaveError();
        this.QuickReplyShortcutInput = string.Empty;
        this.QuickReplyTitleInput = string.Empty;
        this.QuickReplyContentInput = string.Empty;
        this.EditorLoaded?.Invoke();
        this.IsQuickReplyEditorOpen = true;
    }

    [RelayCommand]
    private void CancelQuickReplyEditor()
    {
        _clearSaveError();
        this.IsQuickReplyEditorOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSaveQuickReply))]
    private async Task SaveQuickReplyAsync()
    {
        if (!this.CanSaveQuickReply)
        {
            return;
        }

        Guid id = _editingQuickReplyId;
        QuickReplyScope scope = this.IsEditingExistingQuickReply ? _editingQuickReplyScope : this.PendingQuickReplyScope;
        string shortcut = NormalizeQuickReplyShortcut(this.QuickReplyShortcutInput);
        string title = this.QuickReplyTitleInput.Trim();
        string content = this.QuickReplyContentInput.Trim();

        // Optimistic: the list shows the reply while the server call is in flight.
        List<QuickReplyTemplate> previous = [.. _currentReplies()];
        List<QuickReplyTemplate> optimistic = [.. previous];
        QuickReplyTemplate draft = new(id == Guid.Empty ? Guid.CreateVersion7() : id, scope, shortcut, title, content);
        int index = id == Guid.Empty ? -1 : optimistic.FindIndex(q => q.Id == id);
        if (index >= 0)
        {
            optimistic[index] = draft;
        }
        else
        {
            optimistic.Add(draft);
        }

        _clearSaveError();
        _applyReplies(optimistic);

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .UpsertQuickReplyAsync(id, scope, this.QuickReplyShortcutInput, this.QuickReplyTitleInput, this.QuickReplyContentInput)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _applyReplies(updated);
            this.IsQuickReplyEditorOpen = false;
            return;
        }

        _applyReplies(previous);
        _reportSaveFailure(status);
    }

    private void FilterQuickReplyEntries()
    {
        string query = (this.QuickReplySearchQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            this.FilteredQuickReplyEntries.ReplaceAll(this.QuickReplyEntries);
            this.OnPropertyChanged(nameof(this.HasFilteredQuickReplies));
            return;
        }

        FoldedQuery foldedQuery = FoldedQuery.Create(query);
        List<QuickReplyEntryViewModel> matches = [];
        for (int i = 0; i < this.QuickReplyEntries.Count; i++)
        {
            QuickReplyEntryViewModel item = this.QuickReplyEntries[i];
            if (foldedQuery.Matches(item.Shortcut)
                || foldedQuery.Matches(item.Title)
                || foldedQuery.Matches(item.Content))
            {
                matches.Add(item);
            }
        }

        this.FilteredQuickReplyEntries.ReplaceAll(matches);
        this.OnPropertyChanged(nameof(this.HasFilteredQuickReplies));
    }

    /// <summary>Raised after the editor took another reply's text: the input's caret goes to its end.</summary>
    public event Action? EditorLoaded;

    private void EditQuickReplyCore(QuickReplyTemplate template)
    {
        if (!_canHandle() || !this.CanWriteQuickReplyScope(template.Scope))
        {
            return;
        }

        _editingQuickReplyId = template.Id;
        _editingQuickReplyScope = template.Scope;
        this.IsEditingExistingQuickReply = true;
        this.IsQuickReplyShared = template.Scope == QuickReplyScope.Organization;
        _clearSaveError();
        this.QuickReplyShortcutInput = template.Shortcut;
        this.QuickReplyTitleInput = template.Title;
        this.QuickReplyContentInput = template.Content;
        this.EditorLoaded?.Invoke();
        this.IsQuickReplyEditorOpen = true;
    }

    private async Task DeleteQuickReplyCoreAsync(Guid id)
    {
        List<QuickReplyTemplate> previous = [.. _currentReplies()];
        QuickReplyTemplate? target = previous.Find(q => q.Id == id);
        if (target is null || !_canHandle() || !this.CanWriteQuickReplyScope(target.Scope))
        {
            return;
        }

        _clearDeleteError();
        _applyReplies([.. previous.Where(q => q.Id != id)]);

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .DeleteQuickReplyAsync(id)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _applyReplies(updated);
            _clearDeleteError();
            return;
        }

        _applyReplies(previous);
        _reportDeleteFailure(status);
    }
}
