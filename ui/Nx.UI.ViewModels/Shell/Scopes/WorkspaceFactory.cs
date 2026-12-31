// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Pictures;

namespace Nx.UI.ViewModels.Shell.Scopes;

/// <summary>Creates the workspace of a session, wired to the host services and to the shell.</summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class WorkspaceFactory
{
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly IFilePickerService _filePicker;
    private readonly TimeProvider _time;
    private readonly IClipboardService _clipboard;
    private readonly IVideoPlaybackFactory? _videoPlayback;
    private readonly Action _badgeCountsChanged;
    private readonly Action<string, ArrivedMessage> _incomingMessage;
    private readonly Func<Guid, Task> _openMemberProfile;
    private readonly Func<bool, Task> _captureScreen;
    private readonly Action<string, Guid, string> _dueReminder;
    private readonly Action<string, Guid, Guid, string, string> _dueTask;
    private readonly PictureBudget _pictures;
    private readonly Action<string, bool?> _customerViewChosen;
    private readonly Action<string, Guid, bool> _customerPipelineChosen;

    /// <summary>Initializes a new <see cref="WorkspaceFactory"/>.</summary>
    /// <param name="dispatcher">The UI dispatcher.</param>
    /// <param name="localization">Localized strings.</param>
    /// <param name="filePicker">Picks files to send.</param>
    /// <param name="time">The clock.</param>
    /// <param name="clipboard">Reads and writes the clipboard.</param>
    /// <param name="videoPlayback">Per-scope video playback, or <see langword="null"/>.</param>
    /// <param name="badgeCountsChanged">Invoked when the badges of a workspace changed.</param>
    /// <param name="incomingMessage">Invoked with scope key and message when one may be announced.</param>
    /// <param name="openMemberProfile">Opens the profile of a member.</param>
    /// <param name="captureScreen">Captures the screen, with or without the app window.</param>
    /// <param name="dueReminder">Invoked with scope key, room id and room title when a reminder's time came.</param>
    /// <param name="dueTask">Invoked with scope key, room id, customer name and kind when a customer task became due.</param>
    /// <param name="pictures">The limit on picture bytes that every workspace shares.</param>
    /// <param name="customerViewChosen">Invoked with scope key and the view chosen in the customers section: the board, the list, or all customers for none.</param>
    /// <param name="customerPipelineChosen">Invoked with scope key, the pipeline chosen there and whether the list shows it alone.</param>
    public WorkspaceFactory(
        IUIDispatcher dispatcher,
        LocalizationService localization,
        IFilePickerService filePicker,
        TimeProvider time,
        IClipboardService clipboard,
        IVideoPlaybackFactory? videoPlayback,
        Action badgeCountsChanged,
        Action<string, ArrivedMessage> incomingMessage,
        Func<Guid, Task> openMemberProfile,
        Func<bool, Task> captureScreen,
        Action<string, Guid, string> dueReminder,
        Action<string, Guid, Guid, string, string> dueTask,
        PictureBudget pictures,
        Action<string, bool?> customerViewChosen,
        Action<string, Guid, bool> customerPipelineChosen)
    {
        ArgumentNullException.ThrowIfNull(customerPipelineChosen);
        _customerPipelineChosen = customerPipelineChosen;
        ArgumentNullException.ThrowIfNull(customerViewChosen);
        _customerViewChosen = customerViewChosen;
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(badgeCountsChanged);
        ArgumentNullException.ThrowIfNull(incomingMessage);
        ArgumentNullException.ThrowIfNull(openMemberProfile);
        ArgumentNullException.ThrowIfNull(captureScreen);
        ArgumentNullException.ThrowIfNull(dueReminder);
        ArgumentNullException.ThrowIfNull(dueTask);
        ArgumentNullException.ThrowIfNull(pictures);

        _dispatcher = dispatcher;
        _loc = localization;
        _filePicker = filePicker;
        _time = time;
        _clipboard = clipboard;
        _videoPlayback = videoPlayback;
        _badgeCountsChanged = badgeCountsChanged;
        _incomingMessage = incomingMessage;
        _openMemberProfile = openMemberProfile;
        _captureScreen = captureScreen;
        _dueReminder = dueReminder;
        _dueTask = dueTask;
        _pictures = pictures;
    }

    /// <summary>Creates the workspace of <paramref name="session"/>; the caller initializes and disposes it.</summary>
    /// <param name="session">The session.</param>
    /// <param name="preferences">The preferences to start with.</param>
    /// <param name="isCompactLayout">Whether the layout is compact.</param>
    /// <returns>The workspace.</returns>
    public WorkspaceViewModel Create(IWorkspaceSession session, UserPreferences preferences, bool isCompactLayout)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(preferences);

        string scopeKey = session.Account.ScopeKey;
        WorkspaceViewModel workspace = new(
            session,
            _dispatcher,
            _loc,
            _filePicker,
            _time,
            _badgeCountsChanged,
            () => _clipboard.GetTextAsync(),
            message => _incomingMessage(scopeKey, message),
            _openMemberProfile,
            text => _clipboard.SetTextAsync(text),
            () => _clipboard.GetMediaFilesAsync(),
            _captureScreen,
            bytes => _clipboard.SetImageAsync(bytes),
            _videoPlayback?.ForScope(scopeKey),
            (roomId, roomTitle) => _dueReminder(scopeKey, roomId, roomTitle),
            (roomId, contactId, customer, kind) => _dueTask(scopeKey, roomId, contactId, customer, kind),
            _pictures);
        workspace.Customers.ViewChosen += board => _customerViewChosen(scopeKey, board);
        workspace.Customers.PipelineChosen += (pipeline, listsOne) => _customerPipelineChosen(scopeKey, pipeline, listsOne);
        workspace.ApplyPreferences(preferences);
        workspace.SetCompactLayout(isCompactLayout);
        return workspace;
    }
}
