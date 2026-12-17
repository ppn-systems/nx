// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Resources;
using Nx.UI.Core.Platform;

namespace Nx.UI.Core.Localization;

/// <summary>
/// <c>.resx</c>-backed localization service supporting live switching between Vietnamese (<c>vi-VN</c>) and English (<c>en-US</c>).
/// Native AOT and trimming safe via <see cref="ResourceManager"/>.
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    private static readonly CultureInfo s_viCulture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly CultureInfo s_enCulture = CultureInfo.GetCultureInfo("en-US");

    private readonly ResourceManager _resources = new(
        "Nx.UI.Core.Resources.Strings",
        typeof(LocalizationService).Assembly);

    private AppLocale _locale = AppLocale.Vietnamese;

    /// <summary>Raised whenever <see cref="Locale"/> changes.</summary>
    public event Action? LocaleChanged;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets or sets the active UI locale.</summary>
    public AppLocale Locale
    {
        get => _locale;
        set
        {
            if (_locale == value)
            {
                return;
            }

            _locale = value;
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            this.LocaleChanged?.Invoke();
        }
    }

    /// <summary>Gets the active <see cref="CultureInfo"/>.</summary>
    public CultureInfo ActiveCulture => _locale == AppLocale.Vietnamese ? s_viCulture : s_enCulture;

    /// <summary>Toggles between Vietnamese and English.</summary>
    public void ToggleLocale()
        => this.Locale = _locale == AppLocale.Vietnamese ? AppLocale.English : AppLocale.Vietnamese;

    /// <summary>Reads a localized string by <paramref name="key"/> from <c>Strings.resx</c>.</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches localized string lookup convention used across ViewModels.")]
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _resources.GetString(key, this.ActiveCulture) ?? key;
    }

    /// <summary>Formats a localized template string by <paramref name="key"/> from <c>Strings.resx</c>.</summary>
    public string Format(string key, params object?[] args)
        => string.Format(this.ActiveCulture, this.Get(key), args);

    /// <summary>Formats <paramref name="count"/> new messages pill label.</summary>
    public string FormatNewMessagesPill(int count)
        => this.Format("NewMessagesPillFormat", count);

    /// <summary>Formats member count subtitle.</summary>
    public string FormatMemberCount(int count)
        => count == 1
            ? this.Format("MemberCountSingularFormat", count)
            : this.Format("MemberCountFormat", count);

    // Strongly-typed compiled binding properties for Avalonia AXAML

    /// <summary>Localized desktop window title.</summary>
    public string WindowTitle => this.Get(nameof(this.WindowTitle));

    /// <summary>Localized brand subtitle.</summary>
    public string BrandSubtitle => this.Get(nameof(this.BrandSubtitle));

    /// <summary>Localized hero title.</summary>
    public string HeroTitle => this.Get(nameof(this.HeroTitle));

    /// <summary>Localized hero subtitle.</summary>
    public string HeroSubtitle => this.Get(nameof(this.HeroSubtitle));

    /// <summary>Localized pin guarantee label.</summary>
    public string GuaranteePinTitle => this.Get(nameof(this.GuaranteePinTitle));

    /// <summary>Localized omnichannel guarantee label.</summary>
    public string GuaranteeOmniTitle => this.Get(nameof(this.GuaranteeOmniTitle));

    /// <summary>Localized server address label.</summary>
    public string ServerAddressLabel => this.Get(nameof(this.ServerAddressLabel));

    /// <summary>Localized server address placeholder.</summary>
    public string ServerAddressPlaceholder => this.Get(nameof(this.ServerAddressPlaceholder));

    /// <summary>Localized connect/probe button label.</summary>
    public string ConnectProbeButton => this.Get(nameof(this.ConnectProbeButton));

    /// <summary>Localized change-server button label.</summary>
    public string ChangeServerButton => this.Get(nameof(this.ChangeServerButton));

    /// <summary>Localized close button label.</summary>
    public string CloseButton => this.Get(nameof(this.CloseButton));

    /// <summary>Localized cancel button label.</summary>
    public string CancelButton => this.Get(nameof(this.CancelButton));

    /// <summary>Localized pinned badge label.</summary>
    public string PinnedBadgeLabel => this.Get(nameof(this.PinnedBadgeLabel));

    /// <summary>Localized organization slug label.</summary>
    public string OrganizationSlugLabel => this.Get(nameof(this.OrganizationSlugLabel));

    /// <summary>Localized organization slug placeholder.</summary>
    public string OrganizationSlugPlaceholder => this.Get(nameof(this.OrganizationSlugPlaceholder));

    /// <summary>Localized email label.</summary>
    public string EmailLabel => this.Get(nameof(this.EmailLabel));

    /// <summary>Localized email placeholder.</summary>
    public string EmailPlaceholder => this.Get(nameof(this.EmailPlaceholder));

    /// <summary>Localized password label.</summary>
    public string PasswordLabel => this.Get(nameof(this.PasswordLabel));

    /// <summary>Localized password placeholder.</summary>
    public string PasswordPlaceholder => this.Get(nameof(this.PasswordPlaceholder));

    /// <summary>Localized password sign-in button label.</summary>
    public string SignInPasswordButton => this.Get(nameof(this.SignInPasswordButton));

    /// <summary>Localized pre-provisioned account notice.</summary>
    public string PreProvisionedNotice => this.Get(nameof(this.PreProvisionedNotice));

    /// <summary>Localized showcase button label.</summary>
    public string ShowcaseButtonLabel => this.Get(nameof(this.ShowcaseButtonLabel));

    /// <summary>Localized SSH TOFU modal title.</summary>
    public string TofuModalTitle => this.Get(nameof(this.TofuModalTitle));

    /// <summary>Localized SSH TOFU endpoint label.</summary>
    public string TofuEndpointLabel => this.Get(nameof(this.TofuEndpointLabel));

    /// <summary>Localized SSH TOFU public key label.</summary>
    public string TofuPublicKeyLabel => this.Get(nameof(this.TofuPublicKeyLabel));

    /// <summary>Localized SSH TOFU risk confirmation question.</summary>
    public string TofuRiskQuestion => this.Get(nameof(this.TofuRiskQuestion));

    /// <summary>Localized SSH TOFU trust and pin button label.</summary>
    public string TofuTrustAndPinButton => this.Get(nameof(this.TofuTrustAndPinButton));

    /// <summary>Localized SSH TOFU reject button label.</summary>
    public string TofuRejectButton => this.Get(nameof(this.TofuRejectButton));

    /// <summary>Localized rail add-server tooltip.</summary>
    public string RailAddServerTooltip => this.Get(nameof(this.RailAddServerTooltip));

    /// <summary>Localized rail internal-chat tooltip.</summary>
    public string RailInternalChatTooltip => this.Get(nameof(this.RailInternalChatTooltip));

    /// <summary>Localized rail omnichannel tooltip.</summary>
    public string RailOmnichannelTooltip => this.Get(nameof(this.RailOmnichannelTooltip));

    /// <summary>Localized rail toggle-locale tooltip.</summary>
    public string RailToggleLocaleTooltip => this.Get(nameof(this.RailToggleLocaleTooltip));

    /// <summary>Localized rail toggle-theme tooltip.</summary>
    public string RailToggleThemeTooltip => this.Get(nameof(this.RailToggleThemeTooltip));

    /// <summary>Localized rail sign-out tooltip.</summary>
    public string RailSignOutTooltip => this.Get(nameof(this.RailSignOutTooltip));

    /// <summary>Localized create-channel button tooltip.</summary>
    public string CreateChannelTooltip => this.Get(nameof(this.CreateChannelTooltip));

    /// <summary>Localized search box placeholder.</summary>
    public string SearchPlaceholder => this.Get(nameof(this.SearchPlaceholder));

    /// <summary>Localized draft prefix.</summary>
    public string DraftBadgePrefix => this.Get(nameof(this.DraftBadgePrefix));

    /// <summary>Localized pinned banner prefix.</summary>
    public string PinnedBannerPrefix => this.Get(nameof(this.PinnedBannerPrefix));

    /// <summary>Localized back button tooltip.</summary>
    public string BackTooltip => this.Get(nameof(this.BackTooltip));

    /// <summary>Localized details toggle tooltip.</summary>
    public string DetailsTooltip => this.Get(nameof(this.DetailsTooltip));

    /// <summary>Localized public reply mode button.</summary>
    public string PublicReplyModeButton => this.Get(nameof(this.PublicReplyModeButton));

    /// <summary>Localized internal note mode button.</summary>
    public string InternalNoteModeButton => this.Get(nameof(this.InternalNoteModeButton));

    /// <summary>Localized quote-reply prefix.</summary>
    public string QuotingPrefix => this.Get(nameof(this.QuotingPrefix));

    /// <summary>Localized cancel-quote tooltip.</summary>
    public string CancelQuoteTooltip => this.Get(nameof(this.CancelQuoteTooltip));

    /// <summary>Localized send button accessible name.</summary>
    public string SendButtonAccessibleName => this.Get(nameof(this.SendButtonAccessibleName));

    /// <summary>Localized create-channel modal title.</summary>
    public string CreateChannelModalTitle => this.Get(nameof(this.CreateChannelModalTitle));

    /// <summary>Localized channel name label.</summary>
    public string ChannelNameLabel => this.Get(nameof(this.ChannelNameLabel));

    /// <summary>Localized channel name placeholder.</summary>
    public string ChannelNamePlaceholder => this.Get(nameof(this.ChannelNamePlaceholder));

    /// <summary>Localized channel topic label.</summary>
    public string ChannelTopicLabel => this.Get(nameof(this.ChannelTopicLabel));

    /// <summary>Localized channel topic placeholder.</summary>
    public string ChannelTopicPlaceholder => this.Get(nameof(this.ChannelTopicPlaceholder));

    /// <summary>Localized private channel checkbox label.</summary>
    public string ChannelPrivateCheckbox => this.Get(nameof(this.ChannelPrivateCheckbox));

    /// <summary>Localized create-channel confirm button label.</summary>
    public string CreateChannelConfirmButton => this.Get(nameof(this.CreateChannelConfirmButton));

    /// <summary>Localized details merged profile header.</summary>
    public string DetailsMergedProfileHeader => this.Get(nameof(this.DetailsMergedProfileHeader));

    /// <summary>Localized details assignee header.</summary>
    public string DetailsAssigneeHeader => this.Get(nameof(this.DetailsAssigneeHeader));

    /// <summary>Localized details tags header.</summary>
    public string DetailsTagsHeader => this.Get(nameof(this.DetailsTagsHeader));

    /// <summary>Localized details quick-replies header.</summary>
    public string DetailsQuickRepliesHeader => this.Get(nameof(this.DetailsQuickRepliesHeader));

    /// <summary>Localized details room members header.</summary>
    public string DetailsRoomMembersHeader => this.Get(nameof(this.DetailsRoomMembersHeader));

    /// <summary>Localized rail settings tooltip.</summary>
    public string RailSettingsTooltip => this.Get(nameof(this.RailSettingsTooltip));

    /// <summary>Localized appearance menu label.</summary>
    public string MenuAppearanceLabel => this.Get(nameof(this.MenuAppearanceLabel));

    /// <summary>Localized language menu label.</summary>
    public string MenuLanguageLabel => this.Get(nameof(this.MenuLanguageLabel));

    /// <summary>Localized details drawer header title.</summary>
    public string DetailsHeaderTitle => this.Get(nameof(this.DetailsHeaderTitle));

    /// <summary>Localized display name of the active language.</summary>
    public string CurrentLanguageDisplayName => this.Get(nameof(this.CurrentLanguageDisplayName));

    /// <summary>Localized Light theme label.</summary>
    public string ThemeLightLabel => this.Get(nameof(this.ThemeLightLabel));

    /// <summary>Localized Dark theme label.</summary>
    public string ThemeDarkLabel => this.Get(nameof(this.ThemeDarkLabel));

    /// <summary>Localized System theme label.</summary>
    public string ThemeSystemLabel => this.Get(nameof(this.ThemeSystemLabel));

    /// <summary>Localized account info menu label.</summary>
    public string MenuAccountInfoLabel => this.Get(nameof(this.MenuAccountInfoLabel));

    /// <summary>Localized settings menu label.</summary>
    public string MenuSettingsLabel => this.Get(nameof(this.MenuSettingsLabel));

    /// <summary>Localized data menu label.</summary>
    public string MenuDataLabel => this.Get(nameof(this.MenuDataLabel));

    /// <summary>Localized quit menu label.</summary>
    public string MenuQuitLabel => this.Get(nameof(this.MenuQuitLabel));

    /// <summary>Localized settings modal title.</summary>
    public string SettingsModalTitle => this.Get(nameof(this.SettingsModalTitle));

    /// <summary>Localized settings General nav label.</summary>
    public string SettingsNavGeneral => this.Get(nameof(this.SettingsNavGeneral));

    /// <summary>Localized settings Account nav label.</summary>
    public string SettingsNavAccount => this.Get(nameof(this.SettingsNavAccount));

    /// <summary>Localized settings Privacy nav label.</summary>
    public string SettingsNavPrivacy => this.Get(nameof(this.SettingsNavPrivacy));

    /// <summary>Localized settings Sync nav label.</summary>
    public string SettingsNavSync => this.Get(nameof(this.SettingsNavSync));

    /// <summary>Localized settings Storage nav label.</summary>
    public string SettingsNavStorage => this.Get(nameof(this.SettingsNavStorage));

    /// <summary>Localized settings Theme nav label.</summary>
    public string SettingsNavTheme => this.Get(nameof(this.SettingsNavTheme));

    /// <summary>Localized settings Notification nav label.</summary>
    public string SettingsNavNotification => this.Get(nameof(this.SettingsNavNotification));

    /// <summary>Localized settings Message nav label.</summary>
    public string SettingsNavMessage => this.Get(nameof(this.SettingsNavMessage));

    /// <summary>Localized settings Utilities nav label.</summary>
    public string SettingsNavUtilities => this.Get(nameof(this.SettingsNavUtilities));

    /// <summary>Localized language header.</summary>
    public string SettingsLanguageHeader => this.Get(nameof(this.SettingsLanguageHeader));

    /// <summary>Localized change language label.</summary>
    public string SettingsChangeLanguageLabel => this.Get(nameof(this.SettingsChangeLanguageLabel));

    /// <summary>Localized Vietnamese language option.</summary>
    public string LanguageOptionVietnamese => this.Get(nameof(this.LanguageOptionVietnamese));

    /// <summary>Localized English language option.</summary>
    public string LanguageOptionEnglish => this.Get(nameof(this.LanguageOptionEnglish));

    /// <summary>Localized startup header.</summary>
    public string SettingsStartupHeader => this.Get(nameof(this.SettingsStartupHeader));

    /// <summary>Localized start-on-boot label.</summary>
    public string SettingsStartOnBootLabel => this.Get(nameof(this.SettingsStartOnBootLabel));

    /// <summary>Localized remember-account label.</summary>
    public string SettingsRememberAccountLabel => this.Get(nameof(this.SettingsRememberAccountLabel));

    /// <summary>Localized signed-in account header.</summary>
    public string SettingsAccountActiveHeader => this.Get(nameof(this.SettingsAccountActiveHeader));

    /// <summary>Localized server prefix.</summary>
    public string SettingsAccountServerPrefix => this.Get(nameof(this.SettingsAccountServerPrefix));

    /// <summary>Localized session security header.</summary>
    public string SettingsSecurityHeader => this.Get(nameof(this.SettingsSecurityHeader));

    /// <summary>Localized lock-on-idle label.</summary>
    public string SettingsLockOnIdleLabel => this.Get(nameof(this.SettingsLockOnIdleLabel));

    /// <summary>Localized add-workspace button.</summary>
    public string SettingsAddWorkspaceButton => this.Get(nameof(this.SettingsAddWorkspaceButton));

    /// <summary>Localized privacy activity header.</summary>
    public string SettingsPrivacyActivityHeader => this.Get(nameof(this.SettingsPrivacyActivityHeader));

    /// <summary>Localized show-online label.</summary>
    public string SettingsShowOnlineLabel => this.Get(nameof(this.SettingsShowOnlineLabel));

    /// <summary>Localized read-receipts label.</summary>
    public string SettingsReadReceiptsLabel => this.Get(nameof(this.SettingsReadReceiptsLabel));

    /// <summary>Localized typing-indicator label.</summary>
    public string SettingsTypingIndicatorLabel => this.Get(nameof(this.SettingsTypingIndicatorLabel));

    /// <summary>Localized sync header.</summary>
    public string SettingsSyncHeader => this.Get(nameof(this.SettingsSyncHeader));

    /// <summary>Localized sync description.</summary>
    public string SettingsSyncDescription => this.Get(nameof(this.SettingsSyncDescription));

    /// <summary>Localized preload-media label.</summary>
    public string SettingsAutoPreloadMediaLabel => this.Get(nameof(this.SettingsAutoPreloadMediaLabel));

    /// <summary>Localized sync-now button.</summary>
    public string SettingsSyncNowButton => this.Get(nameof(this.SettingsSyncNowButton));

    /// <summary>Localized storage data title.</summary>
    public string SettingsStorageDataTitle => this.Get(nameof(this.SettingsStorageDataTitle));

    /// <summary>Localized storage location label.</summary>
    public string SettingsStorageLocationLabel => this.Get(nameof(this.SettingsStorageLocationLabel));

    /// <summary>Localized storage app legend.</summary>
    public string SettingsStorageLegendApp => this.Get(nameof(this.SettingsStorageLegendApp));

    /// <summary>Localized storage other-apps legend.</summary>
    public string SettingsStorageLegendOther => this.Get(nameof(this.SettingsStorageLegendOther));

    /// <summary>Localized storage media title.</summary>
    public string SettingsStorageMediaTitle => this.Get(nameof(this.SettingsStorageMediaTitle));

    /// <summary>Localized storage media description.</summary>
    public string SettingsStorageMediaDesc => this.Get(nameof(this.SettingsStorageMediaDesc));

    /// <summary>Localized storage cache title.</summary>
    public string SettingsStorageCacheTitle => this.Get(nameof(this.SettingsStorageCacheTitle));

    /// <summary>Localized storage cache description.</summary>
    public string SettingsStorageCacheDesc => this.Get(nameof(this.SettingsStorageCacheDesc));

    /// <summary>Localized clear-cache tooltip.</summary>
    public string SettingsStorageClearCacheTooltip => this.Get(nameof(this.SettingsStorageClearCacheTooltip));

    /// <summary>Localized storage system data title.</summary>
    public string SettingsStorageSystemTitle => this.Get(nameof(this.SettingsStorageSystemTitle));

    /// <summary>Localized storage system data description.</summary>
    public string SettingsStorageSystemDesc => this.Get(nameof(this.SettingsStorageSystemDesc));

    /// <summary>Localized storage other-data section header.</summary>
    public string SettingsStorageOtherSection => this.Get(nameof(this.SettingsStorageOtherSection));

    /// <summary>Localized storage other-accounts title.</summary>
    public string SettingsStorageOtherAccountsTitle => this.Get(nameof(this.SettingsStorageOtherAccountsTitle));

    /// <summary>Localized storage other-accounts description.</summary>
    public string SettingsStorageOtherAccountsDesc => this.Get(nameof(this.SettingsStorageOtherAccountsDesc));

    /// <summary>Localized storage refresh link.</summary>
    public string SettingsStorageRefreshLink => this.Get(nameof(this.SettingsStorageRefreshLink));

    /// <summary>Localized theme setup header.</summary>
    public string SettingsThemeSetupHeader => this.Get(nameof(this.SettingsThemeSetupHeader));

    /// <summary>Localized chat background header.</summary>
    public string SettingsChatBgHeader => this.Get(nameof(this.SettingsChatBgHeader));

    /// <summary>Localized chat background tint toggle label.</summary>
    public string SettingsChatBgTintLabel => this.Get(nameof(this.SettingsChatBgTintLabel));

    /// <summary>Localized notification header.</summary>
    public string SettingsNotifHeader => this.Get(nameof(this.SettingsNotifHeader));

    /// <summary>Localized notification subtitle.</summary>
    public string SettingsNotifSubtitle => this.Get(nameof(this.SettingsNotifSubtitle));

    /// <summary>Localized notification On label.</summary>
    public string SettingsNotifOnLabel => this.Get(nameof(this.SettingsNotifOnLabel));

    /// <summary>Localized notification Off label.</summary>
    public string SettingsNotifOffLabel => this.Get(nameof(this.SettingsNotifOffLabel));

    /// <summary>Localized notification sound header.</summary>
    public string SettingsNotifSoundHeader => this.Get(nameof(this.SettingsNotifSoundHeader));

    /// <summary>Localized notification sound toggle label.</summary>
    public string SettingsNotifSoundLabel => this.Get(nameof(this.SettingsNotifSoundLabel));

    /// <summary>Localized message composer header.</summary>
    public string SettingsMessageComposerHeader => this.Get(nameof(this.SettingsMessageComposerHeader));

    /// <summary>Localized send-on-enter label.</summary>
    public string SettingsSendOnEnterLabel => this.Get(nameof(this.SettingsSendOnEnterLabel));

    /// <summary>Localized send-on-enter description.</summary>
    public string SettingsSendOnEnterDesc => this.Get(nameof(this.SettingsSendOnEnterDesc));

    /// <summary>Localized auto-drafts label.</summary>
    public string SettingsAutoDraftsLabel => this.Get(nameof(this.SettingsAutoDraftsLabel));

    /// <summary>Localized utilities shortcut header.</summary>
    public string SettingsUtilitiesShortcutHeader => this.Get(nameof(this.SettingsUtilitiesShortcutHeader));

    /// <summary>Localized capture-window shortcut label.</summary>
    public string SettingsShortcutCaptureWindowLabel => this.Get(nameof(this.SettingsShortcutCaptureWindowLabel));

    /// <summary>Localized capture-clean shortcut label.</summary>
    public string SettingsShortcutCaptureCleanLabel => this.Get(nameof(this.SettingsShortcutCaptureCleanLabel));

    /// <summary>Localized quick-search shortcut label.</summary>
    public string SettingsShortcutQuickSearchLabel => this.Get(nameof(this.SettingsShortcutQuickSearchLabel));

    /// <summary>Localized suggested-link header.</summary>
    public string SettingsSuggestedLinkHeader => this.Get(nameof(this.SettingsSuggestedLinkHeader));

    /// <summary>Localized suggested-link toggle label.</summary>
    public string SettingsSuggestedLinkLabel => this.Get(nameof(this.SettingsSuggestedLinkLabel));

    /// <summary>Localized typing shortcuts header.</summary>
    public string SettingsAtShortcutsHeader => this.Get(nameof(this.SettingsAtShortcutsHeader));

    /// <summary>Localized suggest-mention title.</summary>
    public string SettingsSuggestMentionTitle => this.Get(nameof(this.SettingsSuggestMentionTitle));

    /// <summary>Localized suggest-mention description.</summary>
    public string SettingsSuggestMentionDesc => this.Get(nameof(this.SettingsSuggestMentionDesc));

    /// <summary>Localized quick-reply shortcut title.</summary>
    public string SettingsQuickReplyShortcutTitle => this.Get(nameof(this.SettingsQuickReplyShortcutTitle));

    /// <summary>Localized quick-reply shortcut description.</summary>
    public string SettingsQuickReplyShortcutDesc => this.Get(nameof(this.SettingsQuickReplyShortcutDesc));

    /// <summary>Localized emoji shortcut title.</summary>
    public string SettingsEmojiShortcutTitle => this.Get(nameof(this.SettingsEmojiShortcutTitle));

    /// <summary>Localized emoji shortcut description.</summary>
    public string SettingsEmojiShortcutDesc => this.Get(nameof(this.SettingsEmojiShortcutDesc));

    /// <summary>Localized lock-app-now button label.</summary>
    public string SettingsLockNowButton => this.Get(nameof(this.SettingsLockNowButton));

    /// <summary>Localized lock screen title.</summary>
    public string LockScreenTitle => this.Get(nameof(this.LockScreenTitle));

    /// <summary>Localized lock screen subtitle.</summary>
    public string LockScreenSubtitle => this.Get(nameof(this.LockScreenSubtitle));

    /// <summary>Localized unlock workspace button label.</summary>
    public string LockScreenUnlockButton => this.Get(nameof(this.LockScreenUnlockButton));

    /// <summary>Localized hidden presence status label.</summary>
    public string PresenceHidden => this.Get(nameof(this.PresenceHidden));

    /// <summary>Localized active typing indicator label.</summary>
    public string TypingIndicatorActiveLabel => this.Get(nameof(this.TypingIndicatorActiveLabel));

    /// <summary>Localized load-image-preview button label.</summary>
    public string AttachmentLoadPreviewButton => this.Get(nameof(this.AttachmentLoadPreviewButton));

    /// <summary>Localized attachment image preview badge.</summary>
    public string AttachmentImageBadge => this.Get(nameof(this.AttachmentImageBadge));

    /// <summary>Localized send-test-notification button label.</summary>
    public string SettingsTestNotificationButton => this.Get(nameof(this.SettingsTestNotificationButton));

    /// <summary>Localized clipboard link suggestion prefix.</summary>
    public string ClipboardSuggestedLinkPrefix => this.Get(nameof(this.ClipboardSuggestedLinkPrefix));

    /// <summary>Localized clipboard link insert button label.</summary>
    public string ClipboardInsertLinkButton => this.Get(nameof(this.ClipboardInsertLinkButton));

    /// <summary>Localized pending attachment prefix.</summary>
    public string PendingAttachmentPrefix => this.Get(nameof(this.PendingAttachmentPrefix));
}
