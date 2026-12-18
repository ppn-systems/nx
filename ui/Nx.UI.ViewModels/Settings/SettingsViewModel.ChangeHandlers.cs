// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Platform;

namespace Nx.UI.ViewModels.Settings;

public sealed partial class SettingsViewModel
{
    partial void OnSelectedLanguageIndexChanged(int value)
    {
        if (_isApplyingSnapshot)
        {
            return;
        }

        AppLocale target = value == 1 ? AppLocale.English : AppLocale.Vietnamese;
        _loc.Locale = target;
        this.NotifyAndSave();
    }

    partial void OnStartOnSystemStartupChanged(bool value)
    {
        if (!_isApplyingSnapshot)
        {
            _ = _startupService.SetRegisteredAsync(value);
        }

        this.NotifyAndSave();
    }

    partial void OnRememberLastSignInChanged(bool value)
    {
        if (!value && !_isApplyingSnapshot)
        {
            _lastServerHost = string.Empty;
            _lastOrganizationSlug = string.Empty;
            _lastEmail = string.Empty;
        }

        this.NotifyAndSave();
    }

    partial void OnLockOnIdleChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnShowOnlineStatusChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendReadReceiptsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendTypingIndicatorChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnAllowStrangerMessagesChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnAutoPreloadMediaOnSyncChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnThemeChanged(ThemePreference value) { _ = value; this.NotifyAndSave(); }
    partial void OnUseConversationTintBackgroundChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableNotificationsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableNotificationSoundChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnSendOnEnterChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnAutoRestoreDraftsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnQuickSearchKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureWindowKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanCtrlChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanAltChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanShiftChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnCaptureCleanKeyChanged(string value) { _ = value; this.NotifyAndSave(); }
    partial void OnSuggestClipboardLinksChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableMentionSuggestionsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableQuickReplySuggestionsChanged(bool value) { _ = value; this.NotifyAndSave(); }
    partial void OnEnableEmojiShortcutsChanged(bool value) { _ = value; this.NotifyAndSave(); }
}
