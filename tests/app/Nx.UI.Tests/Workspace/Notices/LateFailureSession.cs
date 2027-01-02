// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Workspace.Notices;

/// <summary>A session with one internal channel, and the saves of three dialogs that fail after the dialog was closed.</summary>
internal static class LateFailureSession
{
    public static IWorkspaceSession Create(Guid roomId)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem room = new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "Tổ mẫu",
            MemberPermissions = RoomMemberPermissions.SendMessages,
            LastSeq = 1,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        return session;
    }

    /// <summary>Opens the dialog, filled in so that a save of it goes out.</summary>
    public static async Task OpenAsync(WorkspaceViewModel workspace, LateFailureBannerHeadlessTests.Dialog dialog)
    {
        switch (dialog)
        {
            case LateFailureBannerHeadlessTests.Dialog.GroupRefused:
            case LateFailureBannerHeadlessTests.Dialog.GroupUnanswered:
                await workspace.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                workspace.CreateGroupDialog.Name = "Nhóm mẫu";
                break;

            case LateFailureBannerHeadlessTests.Dialog.GroupProfile:
                workspace.Room.EditRoomProfileDialog.Open(((IActiveRoomContext)workspace.Room).ActiveRoom!, null, "T", 0);
                break;

            case LateFailureBannerHeadlessTests.Dialog.DisappearingTimer:
            default:
                workspace.Room.RoomActions.Disappearing.OpenCommand.Execute(null);
                workspace.Room.RoomActions.Disappearing.SelectCommand.Execute(86400);
                break;
        }
    }

    /// <summary>Saves what the open dialog holds and closes it; the task ends when the server has answered.</summary>
    public static Task SaveAndClose(WorkspaceViewModel workspace, LateFailureBannerHeadlessTests.Dialog dialog)
    {
        Task save;
        switch (dialog)
        {
            case LateFailureBannerHeadlessTests.Dialog.GroupRefused:
            case LateFailureBannerHeadlessTests.Dialog.GroupUnanswered:
                save = workspace.CreateGroupDialog.ConfirmCommand.ExecuteAsync(null);
                workspace.CreateGroupDialog.CloseCommand.Execute(null);
                break;

            case LateFailureBannerHeadlessTests.Dialog.GroupProfile:
                save = workspace.Room.EditRoomProfileDialog.SaveCommand.ExecuteAsync(null);
                workspace.Room.EditRoomProfileDialog.CloseCommand.Execute(null);
                break;

            case LateFailureBannerHeadlessTests.Dialog.DisappearingTimer:
            default:
                save = workspace.Room.RoomActions.Disappearing.ConfirmCommand.ExecuteAsync(null);
                workspace.Room.RoomActions.Disappearing.CloseCommand.Execute(null);
                break;
        }

        return save;
    }

    /// <summary>Saves in a dialog of <paramref name="workspace"/>, closes it, and only then lets the server fail.</summary>
    public static async Task FailLateAsync(IWorkspaceSession session, WorkspaceViewModel workspace, LateFailureBannerHeadlessTests.Dialog dialog)
    {
        TaskCompletionSource<ConversationRoomItem?> created = new();
        TaskCompletionSource<OpStatus> stored = new();
        _ = session.RoomDirectory.CreateChannelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>?>(), Arg.Any<CancellationToken>())
            .Returns(created.Task);
        _ = session.RoomManagement.UpdateRoomProfileAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(stored.Task);
        _ = session.RoomManagement.UpdateRoomManagementAsync(default, default, default, default, default, default)
            .ReturnsForAnyArgs(stored.Task);

        await OpenAsync(workspace, dialog).ConfigureAwait(true);
        Task save = SaveAndClose(workspace, dialog);
        if (dialog == LateFailureBannerHeadlessTests.Dialog.GroupUnanswered)
        {
            created.SetException(new TimeoutException());
        }
        else
        {
            created.SetResult(null);
            stored.SetResult(OpStatus.Forbidden);
        }

        await save.ConfigureAwait(true);
    }
}
