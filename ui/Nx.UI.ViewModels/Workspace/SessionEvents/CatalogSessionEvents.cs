// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.SessionEvents;

/// <summary>What the session pushes about labels, quick replies, rights, channel account notices and contacts.</summary>
internal sealed class CatalogSessionEvents : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IUIDispatcher _dispatcher;
    private readonly ConversationListViewModel _list;
    private readonly MessageComposerViewModel _composer;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly Func<Task> _reloadFromPush;
    private bool _disposed;

    public CatalogSessionEvents(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        ConversationListViewModel list,
        MessageComposerViewModel composer,
        CustomerInfoViewModel customerInfo,
        Func<Task> reloadFromPush)
    {
        _session = session;
        _dispatcher = dispatcher;
        _list = list;
        _composer = composer;
        _customerInfo = customerInfo;
        _reloadFromPush = reloadFromPush;

        _session.LabelsChanged += this.OnSessionLabelsChanged;
        _session.OmnichannelLabelsChanged += this.OnSessionOmnichannelLabelsChanged;
        _session.ChannelAccountNoticesChanged += this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged += this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged += this.OnSessionOmnichannelPermissionsChanged;
        _session.OrganizationAdminChanged += this.OnSessionOrganizationAdminChanged;
        _session.ContactsChanged += this.OnSessionContactsChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _session.LabelsChanged -= this.OnSessionLabelsChanged;
        _session.OmnichannelLabelsChanged -= this.OnSessionOmnichannelLabelsChanged;
        _session.ChannelAccountNoticesChanged -= this.OnSessionChannelAccountNoticesChanged;
        _session.QuickRepliesChanged -= this.OnSessionQuickRepliesChanged;
        _session.OmnichannelPermissionsChanged -= this.OnSessionOmnichannelPermissionsChanged;
        _session.OrganizationAdminChanged -= this.OnSessionOrganizationAdminChanged;
        _session.ContactsChanged -= this.OnSessionContactsChanged;
    }

    private void OnSessionLabelsChanged(IReadOnlyList<ConversationLabelItem> labels)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _list.Labels.ApplyLabels(labels);
            }
        });

    private void OnSessionOmnichannelLabelsChanged(IReadOnlyList<ConversationLabelItem> labels)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _list.OmnichannelLabels.ApplyLabels(labels);
            }
        });

    private void OnSessionChannelAccountNoticesChanged(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _customerInfo.ApplyChannelAccountNotices(notices);
            }
        });

    private void OnSessionQuickRepliesChanged(IReadOnlyList<QuickReplyTemplate> replies)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _composer.ApplyUpdatedQuickReplies(replies);
            }
        });

    private void OnSessionOmnichannelPermissionsChanged(OmnichannelPermissionSet permissions)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _customerInfo.ApplyOmnichannelPermissions(permissions);
            }
        });

    private void OnSessionOrganizationAdminChanged(bool isOrganizationAdmin)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _customerInfo.Export.Refresh();
            }
        });

    private void OnSessionContactsChanged()
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = _reloadFromPush();
            }
        });
}
