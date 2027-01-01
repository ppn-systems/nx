// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Localization;

public sealed partial class LocalizationService
{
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
    public string GuaranteeInboxTitle => this.Get(nameof(this.GuaranteeInboxTitle));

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


    /// <summary>Localized SSH TOFU dialog title.</summary>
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

    /// <summary>Localized rail sign-out tooltip.</summary>
    public string RailSignOutTooltip => this.Get(nameof(this.RailSignOutTooltip));

    /// <summary>Localized SignOutQuestionTitle.</summary>
    public string SignOutQuestionTitle => this.Get(nameof(this.SignOutQuestionTitle));

    /// <summary>Localized SignOutQuestionBody.</summary>
    public string SignOutQuestionBody => this.Get(nameof(this.SignOutQuestionBody));

    /// <summary>Localized SignOutQuestionConfirm.</summary>
    public string SignOutQuestionConfirm => this.Get(nameof(this.SignOutQuestionConfirm));

    /// <summary>Localized SignInBusyLabel.</summary>
    public string SignInBusyLabel => this.Get(nameof(this.SignInBusyLabel));

    /// <summary>Localized ConnectBusyLabel.</summary>
    public string ConnectBusyLabel => this.Get(nameof(this.ConnectBusyLabel));

    /// <summary>Localized ShowPasswordButton.</summary>
    public string ShowPasswordButton => this.Get(nameof(this.ShowPasswordButton));

    /// <summary>Localized SettingsRememberHeader.</summary>
    public string SettingsRememberHeader => this.Get(nameof(this.SettingsRememberHeader));

    /// <summary>Localized SettingsPhoneNotifLabel.</summary>
    public string SettingsPhoneNotifLabel => this.Get(nameof(this.SettingsPhoneNotifLabel));

    /// <summary>Localized SettingsPhoneNotifHint.</summary>
    public string SettingsPhoneNotifHint => this.Get(nameof(this.SettingsPhoneNotifHint));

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

    /// <summary>Localized quote-reply prefix.</summary>
    public string QuotingPrefix => this.Get(nameof(this.QuotingPrefix));

    /// <summary>Localized cancel-quote tooltip.</summary>
    public string CancelQuoteTooltip => this.Get(nameof(this.CancelQuoteTooltip));

    /// <summary>Localized send button accessible name.</summary>
    public string SendButtonAccessibleName => this.Get(nameof(this.SendButtonAccessibleName));

    /// <summary>Localized create-channel dialog title.</summary>
    public string CreateChannelModalTitle => this.Get(nameof(this.CreateChannelModalTitle));

    /// <summary>Localized channel name placeholder.</summary>
    public string ChannelNamePlaceholder => this.Get(nameof(this.ChannelNamePlaceholder));

    /// <summary>Localized channel topic placeholder.</summary>
    public string ChannelTopicPlaceholder => this.Get(nameof(this.ChannelTopicPlaceholder));

    /// <summary>Localized create-group select members header.</summary>
    public string CreateGroupSelectMembersHeader => this.Get(nameof(this.CreateGroupSelectMembersHeader));

    /// <summary>Localized create-group search members placeholder.</summary>
    public string CreateGroupSearchMembersPlaceholder => this.Get(nameof(this.CreateGroupSearchMembersPlaceholder));

    /// <summary>Localized create-channel confirm button label.</summary>
    public string CreateChannelConfirmButton => this.Get(nameof(this.CreateChannelConfirmButton));

    /// <summary>Localized customer channels card header.</summary>
    public string DetailsCustomerChannelsHeader => this.Get(nameof(this.DetailsCustomerChannelsHeader));

    /// <summary>Localized marker of the open conversation in the customer channels card.</summary>
    public string DetailsCustomerChannelsViewing => this.Get(nameof(this.DetailsCustomerChannelsViewing));

    /// <summary>Localized unread count format of a customer channels row.</summary>
    public string DetailsCustomerChannelsUnread => this.Get(nameof(this.DetailsCustomerChannelsUnread));

    /// <summary>Localized hint that other channels can be linked by merging customers.</summary>
    public string DetailsCustomerChannelsLinkHint => this.Get(nameof(this.DetailsCustomerChannelsLinkHint));

    /// <summary>Localized details assignee header.</summary>
    public string DetailsAssigneeHeader => this.Get(nameof(this.DetailsAssigneeHeader));

    /// <summary>Localized group participants header.</summary>
    public string GroupParticipantsHeader => this.Get(nameof(this.GroupParticipantsHeader));

    /// <summary>Localized group participants loading text.</summary>
    public string GroupParticipantsLoading => this.Get(nameof(this.GroupParticipantsLoading));

    /// <summary>Localized group participants empty-state text.</summary>
    public string GroupParticipantsEmpty => this.Get(nameof(this.GroupParticipantsEmpty));

    /// <summary>Localized group participants error text.</summary>
    public string GroupParticipantsError => this.Get(nameof(this.GroupParticipantsError));

    /// <summary>Localized group participants retry button label.</summary>
    public string GroupParticipantsRetry => this.Get(nameof(this.GroupParticipantsRetry));

    /// <summary>Localized group participants count format ({0} shown, {1} total).</summary>
    public string GroupParticipantsCountFormat => this.Get(nameof(this.GroupParticipantsCountFormat));

    /// <summary>Localized group participants shown-only count format ({0} shown).</summary>
    public string GroupParticipantsShownOnlyFormat => this.Get(nameof(this.GroupParticipantsShownOnlyFormat));

    /// <summary>Localized group participants partial-list hint.</summary>
    public string GroupParticipantsPartialHint => this.Get(nameof(this.GroupParticipantsPartialHint));

    /// <summary>Localized mention picker accessible name.</summary>
    public string ChannelMentionPickerAccessibleName => this.Get(nameof(this.ChannelMentionPickerAccessibleName));

    /// <summary>Localized mention picker no-match text.</summary>
    public string ChannelMentionNoMatch => this.Get(nameof(this.ChannelMentionNoMatch));

    /// <summary>Localized mention picker loading text.</summary>
    public string ChannelMentionLoading => this.Get(nameof(this.ChannelMentionLoading));

    /// <summary>Localized mention picker load-failure text.</summary>
    public string ChannelMentionLoadFailed => this.Get(nameof(this.ChannelMentionLoadFailed));

    /// <summary>Localized mention limit format; {0} is the maximum.</summary>
    public string ChannelMentionLimitFormat => this.Get(nameof(this.ChannelMentionLimitFormat));

    /// <summary>Localized rail settings tooltip.</summary>
    public string RailSettingsTooltip => this.Get(nameof(this.RailSettingsTooltip));

    /// <summary>Localized language menu label.</summary>
    public string MenuLanguageLabel => this.Get(nameof(this.MenuLanguageLabel));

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

    /// <summary>Localized profile menu label.</summary>
    public string MenuProfileLabel => this.Get(nameof(this.MenuProfileLabel));

    /// <summary>Localized settings menu label.</summary>
    public string MenuSettingsLabel => this.Get(nameof(this.MenuSettingsLabel));

    /// <summary>Localized log out menu label.</summary>
    public string MenuLogoutLabel => this.Get(nameof(this.MenuLogoutLabel));

    /// <summary>Localized new direct chat tooltip.</summary>
    public string NewDirectChatTooltip => this.Get(nameof(this.NewDirectChatTooltip));

    /// <summary>Localized new direct chat dialog title.</summary>
    public string NewDirectChatModalTitle => this.Get(nameof(this.NewDirectChatModalTitle));

    /// <summary>Localized new direct chat search placeholder.</summary>
    public string NewDirectChatSearchPlaceholder => this.Get(nameof(this.NewDirectChatSearchPlaceholder));

    /// <summary>Localized labels filter button text.</summary>
    public string LabelsFilterButton => this.Get(nameof(this.LabelsFilterButton));

    /// <summary>Localized by-label flyout header.</summary>
    public string LabelsByLabelHeader => this.Get(nameof(this.LabelsByLabelHeader));

    /// <summary>Localized manage labels button text.</summary>
    public string ManageLabelsButton => this.Get(nameof(this.ManageLabelsButton));

    /// <summary>Localized more actions tooltip.</summary>
    public string MoreActionsTooltip => this.Get(nameof(this.MoreActionsTooltip));

    /// <summary>Localized mark-all-read menu item.</summary>
    public string MarkAllReadMenuLabel => this.Get(nameof(this.MarkAllReadMenuLabel));

    /// <summary>Localized clear label filter menu item.</summary>
    public string ClearLabelFilterMenuLabel => this.Get(nameof(this.ClearLabelFilterMenuLabel));

    /// <summary>Localized manage labels dialog title.</summary>
    public string ManageLabelsModalTitle => this.Get(nameof(this.ManageLabelsModalTitle));

    /// <summary>Localized your labels subtitle.</summary>
    public string YourLabelsSubtitle => this.Get(nameof(this.YourLabelsSubtitle));

    /// <summary>Localized add label button text.</summary>
    public string AddLabelButton => this.Get(nameof(this.AddLabelButton));

    /// <summary>Localized label name field header.</summary>
    public string LabelNameHeader => this.Get(nameof(this.LabelNameHeader));

    /// <summary>Localized label name placeholder.</summary>
    public string LabelNamePlaceholder => this.Get(nameof(this.LabelNamePlaceholder));

    /// <summary>Localized conversation labels section header.</summary>
    public string ConversationLabelsHeader => this.Get(nameof(this.ConversationLabelsHeader));

    /// <summary>Localized add conversation to label button text.</summary>
    public string AddConversationToLabelButton => this.Get(nameof(this.AddConversationToLabelButton));

    /// <summary>Localized save label button text.</summary>
    public string SaveLabelButton => this.Get(nameof(this.SaveLabelButton));

    /// <summary>Localized edit label tooltip.</summary>
    public string EditLabelTooltip => this.Get(nameof(this.EditLabelTooltip));

    /// <summary>Localized delete label tooltip.</summary>
    public string DeleteLabelTooltip => this.Get(nameof(this.DeleteLabelTooltip));

    /// <summary>Localized data menu label.</summary>
    public string MenuDataLabel => this.Get(nameof(this.MenuDataLabel));

    /// <summary>Localized quit menu label.</summary>
    public string MenuQuitLabel => this.Get(nameof(this.MenuQuitLabel));

    /// <summary>Localized settings dialog title.</summary>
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

    /// <summary>Localized announcement text: Important</summary>
    public string AnnouncementImportant => this.Get(nameof(this.AnnouncementImportant));

    /// <summary>Localized announcement text: Mark as read</summary>
    public string AnnouncementRead => this.Get(nameof(this.AnnouncementRead));

    /// <summary>Localized announcement text: Close announcement</summary>
    public string AnnouncementClose => this.Get(nameof(this.AnnouncementClose));

    /// <summary>Localized announcement text: Shown until …</summary>
    public string AnnouncementEndsFormat => this.Get(nameof(this.AnnouncementEndsFormat));

    /// <summary>Localized announcement text: … more</summary>
    public string AnnouncementMoreFormat => this.Get(nameof(this.AnnouncementMoreFormat));

    /// <summary>Localized announcement text: Not saved. Check the connection and try again.</summary>
    public string AnnouncementDismissFailed => this.Get(nameof(this.AnnouncementDismissFailed));

    /// <summary>Localized announcement text: Announcements could not be loaded.</summary>
    public string AnnouncementLoadFailed => this.Get(nameof(this.AnnouncementLoadFailed));

    /// <summary>Localized announcement text: There are no announcements.</summary>
    public string AnnouncementNone => this.Get(nameof(this.AnnouncementNone));

    /// <summary>Localized announcement text: Retry</summary>
    public string AnnouncementRetry => this.Get(nameof(this.AnnouncementRetry));

    /// <summary>Localized announcement text: Announcements</summary>
    public string SettingsNavAnnouncements => this.Get(nameof(this.SettingsNavAnnouncements));

    /// <summary>Localized string <c>SettingsNavPerformance</c>.</summary>
    public string SettingsNavPerformance => this.Get(nameof(this.SettingsNavPerformance));

    /// <summary>Localized string <c>SettingsPerformanceDescription</c>.</summary>
    public string SettingsPerformanceDescription => this.Get(nameof(this.SettingsPerformanceDescription));

    /// <summary>Localized string <c>SettingsPerformanceStart</c>.</summary>
    public string SettingsPerformanceStart => this.Get(nameof(this.SettingsPerformanceStart));

    /// <summary>Localized string <c>SettingsPerformanceStop</c>.</summary>
    public string SettingsPerformanceStop => this.Get(nameof(this.SettingsPerformanceStop));

    /// <summary>Localized string <c>SettingsPerformanceCopy</c>.</summary>
    public string SettingsPerformanceCopy => this.Get(nameof(this.SettingsPerformanceCopy));

    /// <summary>Localized string <c>SettingsPerformanceCopied</c>.</summary>
    public string SettingsPerformanceCopied => this.Get(nameof(this.SettingsPerformanceCopied));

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

    /// <summary>Label of the switch that keeps the app in the tray when its window is closed.</summary>
    public string SettingsCloseToTrayLabel => this.Get(nameof(this.SettingsCloseToTrayLabel));

    /// <summary>Localized remember-account label.</summary>
    public string SettingsRememberAccountLabel => this.Get(nameof(this.SettingsRememberAccountLabel));

    /// <summary>Localized signed-in account header.</summary>
    public string SettingsAccountActiveHeader => this.Get(nameof(this.SettingsAccountActiveHeader));

    /// <summary>Localized server prefix.</summary>
    public string SettingsAccountServerPrefix => this.Get(nameof(this.SettingsAccountServerPrefix));

    /// <summary>Localized session security header.</summary>
    public string SettingsSecurityHeader => this.Get(nameof(this.SettingsSecurityHeader));

    /// <summary>Localized <c>OrganizationLogoHeader</c>.</summary>
    public string OrganizationLogoHeader => this.Get(nameof(this.OrganizationLogoHeader));

    /// <summary>Localized <c>OrganizationLogoHint</c>.</summary>
    public string OrganizationLogoHint => this.Get(nameof(this.OrganizationLogoHint));

    /// <summary>Localized <c>OrganizationLogoChange</c>.</summary>
    public string OrganizationLogoChange => this.Get(nameof(this.OrganizationLogoChange));

    /// <summary>Localized <c>OrganizationLogoRemove</c>.</summary>
    public string OrganizationLogoRemove => this.Get(nameof(this.OrganizationLogoRemove));

    /// <summary>Localized lock-on-idle label.</summary>
    public string SettingsLockOnIdleLabel => this.Get(nameof(this.SettingsLockOnIdleLabel));

    /// <summary>Localized lock-session row label.</summary>
    public string SettingsLockSessionRowLabel => this.Get(nameof(this.SettingsLockSessionRowLabel));

    /// <summary>Localized change-password section header.</summary>
    public string SettingsPasswordHeader => this.Get(nameof(this.SettingsPasswordHeader));

    /// <summary>Localized current password label.</summary>
    public string SettingsCurrentPasswordLabel => this.Get(nameof(this.SettingsCurrentPasswordLabel));

    /// <summary>Localized new password label.</summary>
    public string SettingsNewPasswordLabel => this.Get(nameof(this.SettingsNewPasswordLabel));

    /// <summary>Localized new password placeholder.</summary>
    public string SettingsNewPasswordPlaceholder => this.Get(nameof(this.SettingsNewPasswordPlaceholder));

    /// <summary>Localized confirm password label.</summary>
    public string SettingsConfirmPasswordLabel => this.Get(nameof(this.SettingsConfirmPasswordLabel));

    /// <summary>Localized revoke other sessions label.</summary>
    public string SettingsRevokeOtherSessionsLabel => this.Get(nameof(this.SettingsRevokeOtherSessionsLabel));

    /// <summary>Localized update password button label.</summary>
    public string SettingsChangePasswordButton => this.Get(nameof(this.SettingsChangePasswordButton));

    /// <summary>Localized privacy activity header.</summary>
    public string SettingsPrivacyActivityHeader => this.Get(nameof(this.SettingsPrivacyActivityHeader));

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

    /// <summary>Localized clear-cache tooltip.</summary>
    public string SettingsStorageClearCacheTooltip => this.Get(nameof(this.SettingsStorageClearCacheTooltip));

    /// <summary>Localized storage system data title.</summary>
    public string SettingsStorageSystemTitle => this.Get(nameof(this.SettingsStorageSystemTitle));

    /// <summary>Localized storage system data description.</summary>
    public string SettingsStorageSystemDesc => this.Get(nameof(this.SettingsStorageSystemDesc));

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

    /// <summary>Localized notification text toggle label.</summary>
    public string SettingsNotifTextLabel => this.Get(nameof(this.SettingsNotifTextLabel));
    /// <summary>Localized notification text hint.</summary>
    public string SettingsNotifTextHint => this.Get(nameof(this.SettingsNotifTextHint));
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

    /// <summary>Localized send-test-notification button label.</summary>
    public string SettingsTestNotificationButton => this.Get(nameof(this.SettingsTestNotificationButton));

    /// <summary>Localized clipboard link suggestion prefix.</summary>
    public string ClipboardSuggestedLinkPrefix => this.Get(nameof(this.ClipboardSuggestedLinkPrefix));

    /// <summary>Localized clipboard link insert button label.</summary>
    public string ClipboardInsertLinkButton => this.Get(nameof(this.ClipboardInsertLinkButton));

    /// <summary>Localized profile dialog title.</summary>
    public string ProfileModalTitle => this.Get(nameof(this.ProfileModalTitle));

    /// <summary>Localized edit personal info title.</summary>
    public string ProfileEditPersonalTitle => this.Get(nameof(this.ProfileEditPersonalTitle));

    /// <summary>Localized business information header.</summary>
    public string ProfileBusinessInfoHeader => this.Get(nameof(this.ProfileBusinessInfoHeader));

    /// <summary>Localized personal information header.</summary>
    public string ProfilePersonalInfoHeader => this.Get(nameof(this.ProfilePersonalInfoHeader));

    /// <summary>Localized bio description label.</summary>
    public string ProfileDescriptionLabel => this.Get(nameof(this.ProfileDescriptionLabel));

    /// <summary>Localized display name label.</summary>
    public string ProfileDisplayNameLabel => this.Get(nameof(this.ProfileDisplayNameLabel));

    /// <summary>Localized gender label.</summary>
    public string ProfileGenderLabel => this.Get(nameof(this.ProfileGenderLabel));

    /// <summary>Localized male gender option.</summary>
    public string ProfileGenderMale => this.Get(nameof(this.ProfileGenderMale));

    /// <summary>Localized female gender option.</summary>
    public string ProfileGenderFemale => this.Get(nameof(this.ProfileGenderFemale));

    /// <summary>Localized other gender option.</summary>
    public string ProfileGenderOther => this.Get(nameof(this.ProfileGenderOther));

    /// <summary>Localized unspecified gender label.</summary>
    public string ProfileGenderUnspecified => this.Get(nameof(this.ProfileGenderUnspecified));

    /// <summary>Localized birthday label.</summary>
    public string ProfileBirthdayLabel => this.Get(nameof(this.ProfileBirthdayLabel));

    /// <summary>Gets the localized <c>ProfileBirthDayName</c> text.</summary>
    public string ProfileBirthDayName => this.Get(nameof(this.ProfileBirthDayName));

    /// <summary>Gets the localized <c>ProfileBirthMonthName</c> text.</summary>
    public string ProfileBirthMonthName => this.Get(nameof(this.ProfileBirthMonthName));

    /// <summary>Gets the localized <c>ProfileBirthYearName</c> text.</summary>
    public string ProfileBirthYearName => this.Get(nameof(this.ProfileBirthYearName));

    /// <summary>Localized string <c>ProfileBirthdayInvalid</c>.</summary>
    public string ProfileBirthdayInvalid => this.Get(nameof(this.ProfileBirthdayInvalid));

    /// <summary>Localized string <c>ProfileRemoveBirthdayButton</c>.</summary>
    public string ProfileRemoveBirthdayButton => this.Get(nameof(this.ProfileRemoveBirthdayButton));

    /// <summary>Localized phone label.</summary>
    public string ProfilePhoneLabel => this.Get(nameof(this.ProfilePhoneLabel));

    /// <summary>Localized email label.</summary>
    public string ProfileEmailLabel => this.Get(nameof(this.ProfileEmailLabel));

    /// <summary>Localized update button.</summary>
    public string ProfileUpdateButton => this.Get(nameof(this.ProfileUpdateButton));

    /// <summary>Localized send message button.</summary>
    public string ProfileSendMessageButton => this.Get(nameof(this.ProfileSendMessageButton));

    /// <summary>Localized upload avatar tooltip.</summary>
    public string ProfileUploadAvatarTooltip => this.Get(nameof(this.ProfileUploadAvatarTooltip));

    /// <summary>Localized upload cover tooltip.</summary>
    public string ProfileUploadCoverTooltip => this.Get(nameof(this.ProfileUploadCoverTooltip));

    /// <summary>Localized profile saved banner.</summary>
    public string ProfileSavedBanner => this.Get(nameof(this.ProfileSavedBanner));

    /// <summary>Localized group info header title.</summary>
    public string GroupInfoHeaderTitle => this.Get(nameof(this.GroupInfoHeaderTitle));

    /// <summary>Localized conversation info header title.</summary>
    public string ConversationInfoHeaderTitle => this.Get(nameof(this.ConversationInfoHeaderTitle));

    /// <summary>Localized members sub-pane title.</summary>
    public string DetailsMembersHeaderTitle => this.Get(nameof(this.DetailsMembersHeaderTitle));

    /// <summary>Localized manage group sub-pane title.</summary>
    public string DetailsManageGroupHeaderTitle => this.Get(nameof(this.DetailsManageGroupHeaderTitle));

    /// <summary>Localized group board sub-pane title.</summary>
    public string DetailsGroupBoardHeaderTitle => this.Get(nameof(this.DetailsGroupBoardHeaderTitle));

    /// <summary>Localized media storage sub-pane title.</summary>
    public string DetailsMediaStorageHeaderTitle => this.Get(nameof(this.DetailsMediaStorageHeaderTitle));

    /// <summary>Placeholder of the media storage Files search box.</summary>
    public string MediaStorageSearchFilesPlaceholder => this.Get(nameof(this.MediaStorageSearchFilesPlaceholder));

    /// <summary>Placeholder of the media storage Links search box.</summary>
    public string MediaStorageSearchLinksPlaceholder => this.Get(nameof(this.MediaStorageSearchLinksPlaceholder));

    /// <summary>Accessible label of the media storage Sender filter.</summary>
    public string MediaStorageSenderFilterLabel => this.Get(nameof(this.MediaStorageSenderFilterLabel));

    /// <summary>Sender filter option that keeps every sender.</summary>
    public string MediaStorageSenderAllOption => this.Get(nameof(this.MediaStorageSenderAllOption));

    /// <summary>Sender filter option for the signed-in user.</summary>
    public string MediaStorageSenderYouOption => this.Get(nameof(this.MediaStorageSenderYouOption));

    /// <summary>Accessible label of the media storage Time filter.</summary>
    public string MediaStorageTimeFilterLabel => this.Get(nameof(this.MediaStorageTimeFilterLabel));

    /// <summary>Time filter option without a time restriction.</summary>
    public string MediaStorageTimeAllOption => this.Get(nameof(this.MediaStorageTimeAllOption));

    /// <summary>Time filter option for the last 7 days.</summary>
    public string MediaStorageTimeLast7DaysOption => this.Get(nameof(this.MediaStorageTimeLast7DaysOption));

    /// <summary>Time filter option for the last 30 days.</summary>
    public string MediaStorageTimeLast30DaysOption => this.Get(nameof(this.MediaStorageTimeLast30DaysOption));

    /// <summary>Time filter option for the last 3 months.</summary>
    public string MediaStorageTimeLast3MonthsOption => this.Get(nameof(this.MediaStorageTimeLast3MonthsOption));

    /// <summary>Accessible label of the media storage Type filter.</summary>
    public string MediaStorageTypeFilterLabel => this.Get(nameof(this.MediaStorageTypeFilterLabel));

    /// <summary>Type filter option that keeps every file type.</summary>
    public string MediaStorageTypeAllOption => this.Get(nameof(this.MediaStorageTypeAllOption));

    /// <summary>Type filter option for PDF files.</summary>
    public string MediaStorageTypePdfOption => this.Get(nameof(this.MediaStorageTypePdfOption));

    /// <summary>Type filter option for Word documents.</summary>
    public string MediaStorageTypeWordOption => this.Get(nameof(this.MediaStorageTypeWordOption));

    /// <summary>Type filter option for presentations.</summary>
    public string MediaStorageTypePowerPointOption => this.Get(nameof(this.MediaStorageTypePowerPointOption));

    /// <summary>Type filter option for spreadsheets.</summary>
    public string MediaStorageTypeExcelOption => this.Get(nameof(this.MediaStorageTypeExcelOption));

    /// <summary>Time filter option that reveals the custom from/to date pickers.</summary>
    public string MediaStorageTimeCustomOption => this.Get(nameof(this.MediaStorageTimeCustomOption));

    /// <summary>Hint of the custom range start date picker.</summary>
    public string MediaStorageCustomFromPlaceholder => this.Get(nameof(this.MediaStorageCustomFromPlaceholder));

    /// <summary>Hint of the custom range end date picker.</summary>
    public string MediaStorageCustomToPlaceholder => this.Get(nameof(this.MediaStorageCustomToPlaceholder));

    /// <summary>Placeholder of the Sender picker search box.</summary>
    public string MediaStorageSenderSearchPlaceholder => this.Get(nameof(this.MediaStorageSenderSearchPlaceholder));

    /// <summary>Empty state of the Sender picker when the search matches nobody.</summary>
    public string MediaStorageSenderNoMatchesText => this.Get(nameof(this.MediaStorageSenderNoMatchesText));

    /// <summary>Empty state when filters match nothing.</summary>
    public string MediaStorageNoMatchesText => this.Get(nameof(this.MediaStorageNoMatchesText));

    /// <summary>Button that resets the media storage filters.</summary>
    public string MediaStorageClearFiltersButton => this.Get(nameof(this.MediaStorageClearFiltersButton));

    /// <summary>Localized mutual groups sub-pane title.</summary>
    public string DetailsMutualGroupsHeaderTitle => this.Get(nameof(this.DetailsMutualGroupsHeaderTitle));

    /// <summary>Localized search in chat sub-pane title.</summary>
    public string DetailsSearchChatHeaderTitle => this.Get(nameof(this.DetailsSearchChatHeaderTitle));

    /// <summary>Localized mute quick action label.</summary>
    public string QuickActionMuteLabel => this.Get(nameof(this.QuickActionMuteLabel));

    /// <summary>Localized unmute quick action label.</summary>
    public string QuickActionUnmuteLabel => this.Get(nameof(this.QuickActionUnmuteLabel));

    /// <summary>Localized pin quick action label.</summary>
    public string QuickActionPinLabel => this.Get(nameof(this.QuickActionPinLabel));

    /// <summary>Localized unpin quick action label.</summary>
    public string QuickActionUnpinLabel => this.Get(nameof(this.QuickActionUnpinLabel));

    /// <summary>Localized add members quick action label.</summary>
    public string QuickActionAddMembersLabel => this.Get(nameof(this.QuickActionAddMembersLabel));

    /// <summary>Localized manage group quick action label.</summary>
    public string QuickActionManageGroupLabel => this.Get(nameof(this.QuickActionManageGroupLabel));

    /// <summary>Localized create group quick action label.</summary>
    public string QuickActionCreateGroupLabel => this.Get(nameof(this.QuickActionCreateGroupLabel));

    /// <summary>Localized group member section title.</summary>
    public string SectionGroupMemberTitle => this.Get(nameof(this.SectionGroupMemberTitle));

    /// <summary>Localized group board section title.</summary>
    public string SectionGroupBoardTitle => this.Get(nameof(this.SectionGroupBoardTitle));

    /// <summary>Localized reminder board label.</summary>
    public string SectionReminderBoardLabel => this.Get(nameof(this.SectionReminderBoardLabel));

    /// <summary>Localized notes and pins label.</summary>
    public string SectionNotesPinsLabel => this.Get(nameof(this.SectionNotesPinsLabel));

    /// <summary>Localized photos/videos section title.</summary>
    public string SectionPhotosVideosTitle => this.Get(nameof(this.SectionPhotosVideosTitle));

    /// <summary>Localized files section title.</summary>
    public string SectionFilesTitle => this.Get(nameof(this.SectionFilesTitle));

    /// <summary>Localized links section title.</summary>
    public string SectionLinksTitle => this.Get(nameof(this.SectionLinksTitle));

    /// <summary>Localized privacy settings section title.</summary>
    public string SectionPrivacySettingsTitle => this.Get(nameof(this.SectionPrivacySettingsTitle));

    /// <summary>Localized view all button label.</summary>
    public string ViewAllButtonLabel => this.Get(nameof(this.ViewAllButtonLabel));

    /// <summary>Localized empty photos text.</summary>
    public string NoPhotosSharedText => this.Get(nameof(this.NoPhotosSharedText));

    /// <summary>Localized empty files text.</summary>
    public string NoFilesSharedText => this.Get(nameof(this.NoFilesSharedText));

    /// <summary>Localized empty links text.</summary>
    public string NoLinksSharedText => this.Get(nameof(this.NoLinksSharedText));

    /// <summary>Localized owner role label.</summary>
    public string RoleOwnerLabel => this.Get(nameof(this.RoleOwnerLabel));

    /// <summary>Localized moderator role label.</summary>
    public string RoleModeratorLabel => this.Get(nameof(this.RoleModeratorLabel));

    /// <summary>Localized view profile member action.</summary>
    public string MemberActionViewProfile => this.Get(nameof(this.MemberActionViewProfile));

    /// <summary>Localized promote admin member action.</summary>
    public string MemberActionPromoteAdmin => this.Get(nameof(this.MemberActionPromoteAdmin));

    /// <summary>Localized demote admin member action.</summary>
    public string MemberActionDemoteAdmin => this.Get(nameof(this.MemberActionDemoteAdmin));

    /// <summary>Localized remove from group member action.</summary>
    public string MemberActionRemoveFromGroup => this.Get(nameof(this.MemberActionRemoveFromGroup));

    /// <summary>Localized manage group permissions header.</summary>
    public string ManageGroupPermissionsHeader => this.Get(nameof(this.ManageGroupPermissionsHeader));

    /// <summary>Localized change group name &amp; avatar permission.</summary>
    public string ManageGroupPermNameAvatar => this.Get(nameof(this.ManageGroupPermNameAvatar));

    /// <summary>Localized pin messages/notes permission.</summary>
    public string ManageGroupPermPin => this.Get(nameof(this.ManageGroupPermPin));

    /// <summary>Localized create notes/reminders permission.</summary>
    public string ManageGroupPermBoard => this.Get(nameof(this.ManageGroupPermBoard));

    /// <summary>Localized send messages permission.</summary>
    public string ManageGroupPermSend => this.Get(nameof(this.ManageGroupPermSend));

    /// <summary>Localized highlight admin messages toggle.</summary>
    public string ManageGroupHighlightAdminsLabel => this.Get(nameof(this.ManageGroupHighlightAdminsLabel));

    /// <summary>Localized allow new members to read recent history toggle.</summary>
    public string ManageGroupNewMemberHistoryLabel => this.Get(nameof(this.ManageGroupNewMemberHistoryLabel));

    /// <summary>Localized delete group button.</summary>
    public string DeleteGroupButtonLabel => this.Get(nameof(this.DeleteGroupButtonLabel));

    /// <summary>Localized leave group button.</summary>
    public string LeaveGroupButtonLabel => this.Get(nameof(this.LeaveGroupButtonLabel));

    /// <summary>Localized delete chat history button.</summary>
    public string DeleteChatHistoryButtonLabel => this.Get(nameof(this.DeleteChatHistoryButtonLabel));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearTitle => this.Get(nameof(this.DangerClearTitle));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearConfirmButton => this.Get(nameof(this.DangerClearConfirmButton));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearOnlyMe => this.Get(nameof(this.DangerClearOnlyMe));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearEveryoneChoice => this.Get(nameof(this.DangerClearEveryoneChoice));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearBothChoice => this.Get(nameof(this.DangerClearBothChoice));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearEveryoneMessageFormat => this.Get(nameof(this.DangerClearEveryoneMessageFormat));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerClearBothMessageFormat => this.Get(nameof(this.DangerClearBothMessageFormat));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerLeaveTitle => this.Get(nameof(this.DangerLeaveTitle));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerLeaveNoLeaderWarning => this.Get(nameof(this.DangerLeaveNoLeaderWarning));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerLeaveRefusedNotice => this.Get(nameof(this.DangerLeaveRefusedNotice));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerDissolveTitle => this.Get(nameof(this.DangerDissolveTitle));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerDissolveAcknowledge => this.Get(nameof(this.DangerDissolveAcknowledge));

    /// <summary>Localized text of the dangerous-action confirmation.</summary>
    public string DangerBusyNotice => this.Get(nameof(this.DangerBusyNotice));

    /// <summary>Localized disappearing messages label.</summary>
    public string DisappearingMessagesLabel => this.Get(nameof(this.DisappearingMessagesLabel));

    /// <summary>Localized disappearing never option.</summary>
    public string DisappearingNeverOption => this.Get(nameof(this.DisappearingNeverOption));

    /// <summary>Localized disappearing 1 day option.</summary>
    public string Disappearing1DayOption => this.Get(nameof(this.Disappearing1DayOption));

    /// <summary>Localized disappearing 7 days option.</summary>
    public string Disappearing7DaysOption => this.Get(nameof(this.Disappearing7DaysOption));

    /// <summary>Localized disappearing 30 days option.</summary>
    public string Disappearing30DaysOption => this.Get(nameof(this.Disappearing30DaysOption));

    /// <summary>Localized hide conversation toggle.</summary>
    public string HideConversationLabel => this.Get(nameof(this.HideConversationLabel));

    /// <summary>Localized show hidden conversations menu.</summary>
    public string ShowHiddenConversationsMenu => this.Get(nameof(this.ShowHiddenConversationsMenu));

    /// <summary>Localized hide hidden conversations menu.</summary>
    public string HideHiddenConversationsMenu => this.Get(nameof(this.HideHiddenConversationsMenu));

    /// <summary>Localized mute dialog title.</summary>
    public string MuteModalTitle => this.Get(nameof(this.MuteModalTitle));

    /// <summary>Localized mute dialog prompt.</summary>
    public string MuteModalPrompt => this.Get(nameof(this.MuteModalPrompt));

    /// <summary>Localized mute 1 hour option.</summary>
    public string MuteOption1Hour => this.Get(nameof(this.MuteOption1Hour));

    /// <summary>Localized mute 4 hours option.</summary>
    public string MuteOption4Hours => this.Get(nameof(this.MuteOption4Hours));

    /// <summary>Localized mute until 8:00 AM option.</summary>
    public string MuteOptionUntil8Am => this.Get(nameof(this.MuteOptionUntil8Am));

    /// <summary>Localized mute until turned on option.</summary>
    public string MuteOptionUntilOn => this.Get(nameof(this.MuteOptionUntilOn));

    /// <summary>Localized confirm accept button.</summary>
    public string ConfirmAcceptButton => this.Get(nameof(this.ConfirmAcceptButton));

    /// <summary>Localized add members dialog title.</summary>
    public string AddMembersModalTitle => this.Get(nameof(this.AddMembersModalTitle));

    /// <summary>Who manages the members of a unit's group.</summary>
    public string ManagedRoomMembersNotice => this.Get(nameof(this.ManagedRoomMembersNotice));

    /// <summary>Where the name of a unit's group is changed.</summary>
    public string ManagedRoomNameNotice => this.Get(nameof(this.ManagedRoomNameNotice));

    /// <summary>Localized add members search placeholder.</summary>
    public string AddMembersSearchPlaceholder => this.Get(nameof(this.AddMembersSearchPlaceholder));

    /// <summary>Localized joined group badge.</summary>
    public string AddMembersJoinedLabel => this.Get(nameof(this.AddMembersJoinedLabel));

    /// <summary>Localized add members confirm button.</summary>
    public string AddMembersConfirmButton => this.Get(nameof(this.AddMembersConfirmButton));

    /// <summary>Localized edit group dialog title.</summary>
    public string EditGroupModalTitle => this.Get(nameof(this.EditGroupModalTitle));

    /// <summary>Localized edit group name label.</summary>
    public string EditGroupNameLabel => this.Get(nameof(this.EditGroupNameLabel));

    /// <summary>Localized edit group topic label.</summary>
    public string EditGroupTopicLabel => this.Get(nameof(this.EditGroupTopicLabel));

    /// <summary>Localized search in chat placeholder.</summary>
    public string SearchInChatPlaceholder => this.Get(nameof(this.SearchInChatPlaceholder));

    /// <summary>Localized add note button.</summary>
    public string BoardAddNoteButton => this.Get(nameof(this.BoardAddNoteButton));

    /// <summary>Localized board title placeholder.</summary>
    public string BoardTitlePlaceholder => this.Get(nameof(this.BoardTitlePlaceholder));

    /// <summary>Localized board content placeholder.</summary>
    public string BoardContentPlaceholder => this.Get(nameof(this.BoardContentPlaceholder));

    /// <summary>Localized reminder kind label.</summary>
    public string BoardReminderKindLabel => this.Get(nameof(this.BoardReminderKindLabel));

    /// <summary>Localized welcome card invite prompt.</summary>
    public string WelcomeCardInvitePrompt => this.Get(nameof(this.WelcomeCardInvitePrompt));

    /// <summary>Localized welcome card mention prompt.</summary>
    public string WelcomeCardMentionPrompt => this.Get(nameof(this.WelcomeCardMentionPrompt));

    /// <summary>Localized welcome card reply prompt.</summary>
    public string WelcomeCardReplyPrompt => this.Get(nameof(this.WelcomeCardReplyPrompt));

    /// <summary>Localized composer attach image tooltip.</summary>
    public string ComposerAttachImageTooltip => this.Get(nameof(this.ComposerAttachImageTooltip));

    /// <summary>Localized composer attach file tooltip.</summary>
    public string ComposerAttachFileTooltip => this.Get(nameof(this.ComposerAttachFileTooltip));

    /// <summary>Localized header label tag tooltip.</summary>
    public string HeaderLabelTagTooltip => this.Get(nameof(this.HeaderLabelTagTooltip));

    /// <summary>Localized header search in chat tooltip.</summary>
    public string HeaderSearchInChatTooltip => this.Get(nameof(this.HeaderSearchInChatTooltip));

    /// <summary>Localized share message tooltip.</summary>
    public string ShareMessageTooltip => this.Get(nameof(this.ShareMessageTooltip));

    /// <summary>Localized more message actions tooltip.</summary>
    public string MoreMessageActionsTooltip => this.Get(nameof(this.MoreMessageActionsTooltip));

    /// <summary>Localized quick thumb reaction accessible name.</summary>
    public string QuickReactThumbAccessibleName => this.Get(nameof(this.QuickReactThumbAccessibleName));

    /// <summary>Localized copy text action.</summary>
    public string MessageActionCopyText => this.Get(nameof(this.MessageActionCopyText));

    /// <summary>Localized pin message action.</summary>
    public string MessageActionPin => this.Get(nameof(this.MessageActionPin));

    /// <summary>Localized unpin message action.</summary>
    public string MessageActionUnpin => this.Get(nameof(this.MessageActionUnpin));

    /// <summary>Localized star message action.</summary>
    public string MessageActionStar => this.Get(nameof(this.MessageActionStar));

    /// <summary>Localized unstar message action.</summary>
    public string MessageActionUnstar => this.Get(nameof(this.MessageActionUnstar));

    /// <summary>Localized view details action.</summary>
    public string MessageActionViewDetails => this.Get(nameof(this.MessageActionViewDetails));

    /// <summary>Localized delete for me action.</summary>
    public string MessageActionDeleteForMe => this.Get(nameof(this.MessageActionDeleteForMe));

    /// <summary>Localized message details dialog title.</summary>
    public string MessageDetailsModalTitle => this.Get(nameof(this.MessageDetailsModalTitle));

    /// <summary>Localized message details sender label.</summary>
    public string MessageDetailsSenderLabel => this.Get(nameof(this.MessageDetailsSenderLabel));

    /// <summary>Localized message details sent-at label.</summary>
    public string MessageDetailsSentAtLabel => this.Get(nameof(this.MessageDetailsSentAtLabel));

    /// <summary>Localized message details room label.</summary>
    public string MessageDetailsRoomLabel => this.Get(nameof(this.MessageDetailsRoomLabel));

    /// <summary>Localized message details status label.</summary>
    public string MessageDetailsStatusLabel => this.Get(nameof(this.MessageDetailsStatusLabel));

    /// <summary>Localized share dialog title.</summary>
    public string ShareModalTitle => this.Get(nameof(this.ShareModalTitle));

    /// <summary>Localized share search placeholder.</summary>
    public string ShareSearchPlaceholder => this.Get(nameof(this.ShareSearchPlaceholder));

    /// <summary>Localized share recent tab label.</summary>
    public string ShareTabRecent => this.Get(nameof(this.ShareTabRecent));

    /// <summary>Localized share groups tab label.</summary>
    public string ShareTabGroups => this.Get(nameof(this.ShareTabGroups));

    /// <summary>Localized share contacts tab label.</summary>
    public string ShareTabContacts => this.Get(nameof(this.ShareTabContacts));

    /// <summary>Localized forward message header.</summary>
    public string ShareForwardHeader => this.Get(nameof(this.ShareForwardHeader));

    /// <summary>Localized share description placeholder.</summary>
    public string ShareDescriptionPlaceholder => this.Get(nameof(this.ShareDescriptionPlaceholder));

    /// <summary>Localized share confirm button.</summary>
    public string ShareConfirmButton => this.Get(nameof(this.ShareConfirmButton));

    /// <summary>Localized empty share targets message.</summary>
    public string ShareEmptyTargetsText => this.Get(nameof(this.ShareEmptyTargetsText));

    /// <summary>Localized sticker/emoji button tooltip.</summary>
    public string ComposerStickerTooltip => this.Get(nameof(this.ComposerStickerTooltip));

    /// <summary>Localized sticker tab title.</summary>
    public string ComposerTabSticker => this.Get(nameof(this.ComposerTabSticker));

    /// <summary>Localized emoji tab title.</summary>
    public string ComposerTabEmoji => this.Get(nameof(this.ComposerTabEmoji));

    /// <summary>Localized sticker search placeholder.</summary>
    public string ComposerStickerSearchPlaceholder => this.Get(nameof(this.ComposerStickerSearchPlaceholder));

    /// <summary>Localized choose file menu item.</summary>
    public string ComposerChooseFileMenu => this.Get(nameof(this.ComposerChooseFileMenu));

    /// <summary>Localized choose folder menu item.</summary>
    public string ComposerChooseFolderMenu => this.Get(nameof(this.ComposerChooseFolderMenu));

    /// <summary>Localized send contact card tooltip.</summary>
    public string ComposerSendContactTooltip => this.Get(nameof(this.ComposerSendContactTooltip));

    /// <summary>Localized send contact card dialog title.</summary>
    public string ComposerContactModalTitle => this.Get(nameof(this.ComposerContactModalTitle));

    /// <summary>Localized screenshot toolbar tooltip.</summary>
    public string ComposerScreenshotTooltip => this.Get(nameof(this.ComposerScreenshotTooltip));

    /// <summary>Localized screenshot with window menu option.</summary>
    public string ComposerScreenshotWithWindowMenu => this.Get(nameof(this.ComposerScreenshotWithWindowMenu));

    /// <summary>Localized screenshot without window menu option.</summary>
    public string ComposerScreenshotWithoutWindowMenu => this.Get(nameof(this.ComposerScreenshotWithoutWindowMenu));

    /// <summary>Localized text formatting button tooltip.</summary>
    public string ComposerFormatTextTooltip => this.Get(nameof(this.ComposerFormatTextTooltip));

    /// <summary>Localized text formatting composer watermark.</summary>
    public string ComposerFormatWatermark => this.Get(nameof(this.ComposerFormatWatermark));

    /// <summary>Localized quick reply toolbar tooltip.</summary>
    public string ComposerQuickReplyTooltip => this.Get(nameof(this.ComposerQuickReplyTooltip));

    /// <summary>Localized more composer tools tooltip.</summary>
    public string ComposerMoreToolsTooltip => this.Get(nameof(this.ComposerMoreToolsTooltip));

    /// <summary>Localized create poll menu option.</summary>
    public string ComposerCreatePollMenu => this.Get(nameof(this.ComposerCreatePollMenu));

    /// <summary>Localized create reminder menu option.</summary>
    public string ComposerCreateReminderMenu => this.Get(nameof(this.ComposerCreateReminderMenu));

    /// <summary>Localized create note menu option.</summary>
    public string ComposerCreateNoteMenu => this.Get(nameof(this.ComposerCreateNoteMenu));

    /// <summary>Localized remove all pending attachments label.</summary>
    public string ComposerRemoveAllAttachments => this.Get(nameof(this.ComposerRemoveAllAttachments));

    /// <summary>Localized create poll dialog title.</summary>
    public string PollModalTitle => this.Get(nameof(this.PollModalTitle));

    /// <summary>Localized poll question label.</summary>
    public string PollQuestionLabel => this.Get(nameof(this.PollQuestionLabel));

    /// <summary>Localized poll question placeholder.</summary>
    public string PollQuestionPlaceholder => this.Get(nameof(this.PollQuestionPlaceholder));

    /// <summary>Localized add poll option button.</summary>
    public string PollAddOptionButton => this.Get(nameof(this.PollAddOptionButton));

    /// <summary>Localized create poll submit button.</summary>
    public string PollCreateButton => this.Get(nameof(this.PollCreateButton));

    /// <summary>Localized quick reminder dialog title.</summary>
    public string BoardQuickReminderTitle => this.Get(nameof(this.BoardQuickReminderTitle));

    /// <summary>Localized quick note dialog title.</summary>
    public string BoardQuickNoteTitle => this.Get(nameof(this.BoardQuickNoteTitle));

    /// <summary>Localized contact card message prefix.</summary>
    public string ContactCardPrefix => this.Get(nameof(this.ContactCardPrefix));

    /// <summary>Localized <c>PollMultipleChoiceLabel</c> text.</summary>
    public string PollMultipleChoiceLabel => this.Get(nameof(this.PollMultipleChoiceLabel));

    /// <summary>Localized <c>PollAnonymousLabel</c> text.</summary>
    public string PollAnonymousLabel => this.Get(nameof(this.PollAnonymousLabel));

    /// <summary>Localized <c>PollEndTimeLabel</c> text.</summary>
    public string PollEndTimeLabel => this.Get(nameof(this.PollEndTimeLabel));

    /// <summary>Localized <c>PollEndNever</c> text.</summary>
    public string PollEndNever => this.Get(nameof(this.PollEndNever));

    /// <summary>Localized <c>PollEndInHour</c> text.</summary>
    public string PollEndInHour => this.Get(nameof(this.PollEndInHour));

    /// <summary>Localized <c>PollEndInDay</c> text.</summary>
    public string PollEndInDay => this.Get(nameof(this.PollEndInDay));

    /// <summary>Localized <c>PollEndInWeek</c> text.</summary>
    public string PollEndInWeek => this.Get(nameof(this.PollEndInWeek));

    /// <summary>Localized <c>PollCreateFailed</c> text.</summary>
    public string PollCreateFailed => this.Get(nameof(this.PollCreateFailed));

    /// <summary>Localized <c>PollVotersTitle</c> text.</summary>
    public string PollVotersTitle => this.Get(nameof(this.PollVotersTitle));

    /// <summary>Localized <c>PollVotersEmpty</c> text.</summary>
    public string PollVotersEmpty => this.Get(nameof(this.PollVotersEmpty));

    /// <summary>Localized <c>PollVotersLoading</c> text.</summary>
    public string PollVotersLoading => this.Get(nameof(this.PollVotersLoading));

    /// <summary>Localized <c>PollVotersFailed</c> text.</summary>
    public string PollVotersFailed => this.Get(nameof(this.PollVotersFailed));

    /// <summary>Localized <c>PollVotersRetry</c> text.</summary>
    public string PollVotersRetry => this.Get(nameof(this.PollVotersRetry));

    /// <summary>Localized <c>PollMoreVotersButton</c> text.</summary>
    public string PollMoreVotersButton => this.Get(nameof(this.PollMoreVotersButton));

    /// <summary>Localized <c>PollOptionsLabel</c> text.</summary>
    public string PollOptionsLabel => this.Get(nameof(this.PollOptionsLabel));

    /// <summary>Localized <c>PollOptionLimit</c> text.</summary>
    public string PollOptionLimit => this.Get(nameof(this.PollOptionLimit));

    /// <summary>Localized <c>PollOptionsAlike</c> text.</summary>
    public string PollOptionsAlike => this.Get(nameof(this.PollOptionsAlike));

    /// <summary>Localized left rail contacts tooltip.</summary>
    public string RailContactsTooltip => this.Get(nameof(this.RailContactsTooltip));

    /// <summary>Localized friends list navigation label.</summary>
    public string ContactsNavFriends => this.Get(nameof(this.ContactsNavFriends));

    /// <summary>Localized joined groups navigation label.</summary>
    public string ContactsNavGroups => this.Get(nameof(this.ContactsNavGroups));

    /// <summary>Localized friend requests navigation label.</summary>
    public string ContactsNavFriendRequests => this.Get(nameof(this.ContactsNavFriendRequests));

    /// <summary>Localized group invitations navigation label.</summary>
    public string ContactsNavGroupInvitations => this.Get(nameof(this.ContactsNavGroupInvitations));

    /// <summary>Localized short Friends tab label (compact layout).</summary>
    public string ContactsTabFriends => this.Get(nameof(this.ContactsTabFriends));

    /// <summary>Localized short Groups tab label (compact layout).</summary>
    public string ContactsTabGroups => this.Get(nameof(this.ContactsTabGroups));

    /// <summary>Localized short friend-requests tab label (compact layout).</summary>
    public string ContactsTabRequests => this.Get(nameof(this.ContactsTabRequests));

    /// <summary>Localized short group-invitations tab label (compact layout).</summary>
    public string ContactsTabInvites => this.Get(nameof(this.ContactsTabInvites));

    /// <summary>Localized friends search placeholder.</summary>
    public string ContactsSearchFriendsPlaceholder => this.Get(nameof(this.ContactsSearchFriendsPlaceholder));

    /// <summary>Localized groups search placeholder.</summary>
    public string ContactsSearchGroupsPlaceholder => this.Get(nameof(this.ContactsSearchGroupsPlaceholder));

    /// <summary>Localized ascending name sort label.</summary>
    public string ContactsSortNameAsc => this.Get(nameof(this.ContactsSortNameAsc));

    /// <summary>Localized descending name sort label.</summary>
    public string ContactsSortNameDesc => this.Get(nameof(this.ContactsSortNameDesc));

    /// <summary>Localized newest-activity sort label.</summary>
    public string ContactsSortActivityDesc => this.Get(nameof(this.ContactsSortActivityDesc));

    /// <summary>Localized all filter option.</summary>
    public string ContactsFilterAll => this.Get(nameof(this.ContactsFilterAll));

    /// <summary>Localized message action label.</summary>
    public string ContactsActionMessage => this.Get(nameof(this.ContactsActionMessage));

    /// <summary>Localized view profile action label.</summary>
    public string ContactsActionViewProfile => this.Get(nameof(this.ContactsActionViewProfile));

    /// <summary>Localized remove friend action label.</summary>
    public string ContactsActionRemoveFriend => this.Get(nameof(this.ContactsActionRemoveFriend));

    /// <summary>Localized open group action label.</summary>
    public string ContactsActionOpenGroup => this.Get(nameof(this.ContactsActionOpenGroup));

    /// <summary>Localized leave group action label.</summary>
    public string ContactsActionLeaveGroup => this.Get(nameof(this.ContactsActionLeaveGroup));

    /// <summary>Localized empty friends list message.</summary>
    public string ContactsFriendsEmptyText => this.Get(nameof(this.ContactsFriendsEmptyText));

    /// <summary>Localized empty groups list message.</summary>
    public string ContactsGroupsEmptyText => this.Get(nameof(this.ContactsGroupsEmptyText));

    /// <summary>Localized accept button label.</summary>
    public string ContactsAcceptButton => this.Get(nameof(this.ContactsAcceptButton));

    /// <summary>Localized reject button label.</summary>
    public string ContactsRejectButton => this.Get(nameof(this.ContactsRejectButton));

    /// <summary>Localized cancel friend request button label.</summary>
    public string ContactsCancelRequestButton => this.Get(nameof(this.ContactsCancelRequestButton));

    /// <summary>Localized add friend button label.</summary>
    public string ContactsAddFriendButton => this.Get(nameof(this.ContactsAddFriendButton));

    /// <summary>Localized friend badge text.</summary>
    public string ContactsFriendBadge => this.Get(nameof(this.ContactsFriendBadge));

    /// <summary>Localized greeting input label.</summary>
    public string ContactsGreetingLabel => this.Get(nameof(this.ContactsGreetingLabel));

    /// <summary>Localized empty incoming requests message.</summary>
    public string ContactsRequestsReceivedEmpty => this.Get(nameof(this.ContactsRequestsReceivedEmpty));

    /// <summary>Localized empty outgoing requests message.</summary>
    public string ContactsRequestsSentEmpty => this.Get(nameof(this.ContactsRequestsSentEmpty));

    /// <summary>Localized empty group invitations message.</summary>
    public string ContactsGroupInvitesEmpty => this.Get(nameof(this.ContactsGroupInvitesEmpty));

    /// <summary>Localized strangers summary row title.</summary>
    public string StrangersRowTitle => this.Get(nameof(this.StrangersRowTitle));

    /// <summary>Localized strangers summary row subtitle.</summary>
    public string StrangersRowSubtitle => this.Get(nameof(this.StrangersRowSubtitle));

    /// <summary>Localized strangers filter pill label.</summary>
    public string StrangersFilterPill => this.Get(nameof(this.StrangersFilterPill));

    /// <summary>Localized stranger banner text when unconnected.</summary>
    public string StrangerBannerNotInContacts => this.Get(nameof(this.StrangerBannerNotInContacts));

    /// <summary>Localized stranger banner text for incoming request.</summary>
    public string StrangerBannerIncomingRequest => this.Get(nameof(this.StrangerBannerIncomingRequest));

    /// <summary>Localized stranger banner text for outgoing request.</summary>
    public string StrangerBannerOutgoingRequest => this.Get(nameof(this.StrangerBannerOutgoingRequest));

    /// <summary>Localized notice when a stranger blocks non-friend messages.</summary>
    public string StrangerMessageBlockedNotice => this.Get(nameof(this.StrangerMessageBlockedNotice));

    /// <summary>Localized allow-stranger-messages privacy toggle label.</summary>
    public string SettingsAllowStrangerMessagesLabel => this.Get(nameof(this.SettingsAllowStrangerMessagesLabel));

    /// <summary>Localized allow-stranger-messages privacy toggle hint.</summary>
    public string SettingsAllowStrangerMessagesHint => this.Get(nameof(this.SettingsAllowStrangerMessagesHint));

    /// <summary>Localized tooltip for opening the full-screen photo viewer.</summary>
    public string PhotoViewerOpenTooltip => this.Get(nameof(this.PhotoViewerOpenTooltip));

    /// <summary>Localized tooltip for zooming in on a photo.</summary>
    public string PhotoViewerZoomInTooltip => this.Get(nameof(this.PhotoViewerZoomInTooltip));

    /// <summary>Localized tooltip for zooming out on a photo.</summary>
    public string PhotoViewerZoomOutTooltip => this.Get(nameof(this.PhotoViewerZoomOutTooltip));

    /// <summary>Localized tooltip for resetting photo zoom to 100%.</summary>
    public string PhotoViewerResetZoomTooltip => this.Get(nameof(this.PhotoViewerResetZoomTooltip));

    /// <summary>Localized tooltip for rotating a photo 90 degrees.</summary>
    public string PhotoViewerRotateTooltip => this.Get(nameof(this.PhotoViewerRotateTooltip));

    /// <summary>Localized tooltip for copying the viewed image to clipboard.</summary>
    public string PhotoViewerCopyTooltip => this.Get(nameof(this.PhotoViewerCopyTooltip));

    /// <summary>Localized tooltip for saving the viewed image to disk.</summary>
    public string PhotoViewerSaveTooltip => this.Get(nameof(this.PhotoViewerSaveTooltip));

    /// <summary>Localized tooltip for the previous photo button.</summary>
    public string PhotoViewerPrevTooltip => this.Get(nameof(this.PhotoViewerPrevTooltip));

    /// <summary>Localized tooltip for the next photo button.</summary>
    public string PhotoViewerNextTooltip => this.Get(nameof(this.PhotoViewerNextTooltip));

    /// <summary>Localized tooltip for toggling the photo filmstrip sidebar.</summary>
    public string PhotoViewerToggleFilmstripTooltip => this.Get(nameof(this.PhotoViewerToggleFilmstripTooltip));

    /// <summary>Localized instruction banner displayed in the region screen snipping overlay.</summary>
    public string SnipHintBannerText => this.Get(nameof(this.SnipHintBannerText));

    /// <summary>Localized tooltip for drawing a rectangle annotation during snipping.</summary>
    public string SnipDrawRectTooltip => this.Get(nameof(this.SnipDrawRectTooltip));

    /// <summary>Localized tooltip for freehand drawing during snipping.</summary>
    public string SnipDrawPenTooltip => this.Get(nameof(this.SnipDrawPenTooltip));

    /// <summary>Localized tooltip for undoing the last snipping annotation.</summary>
    public string SnipUndoTooltip => this.Get(nameof(this.SnipUndoTooltip));

    /// <summary>Localized tooltip for saving the cropped snip image directly to a file.</summary>
    public string SnipSaveTooltip => this.Get(nameof(this.SnipSaveTooltip));

    /// <summary>Localized cancel button label in the screen snipping toolbar.</summary>
    public string SnipCancelButton => this.Get(nameof(this.SnipCancelButton));

    /// <summary>Localized attach button label in the screen snipping toolbar.</summary>
    public string SnipConfirmButton => this.Get(nameof(this.SnipConfirmButton));

    /// <summary>Localized omnichannel customer info drawer header title.</summary>
    public string OmnichannelCustomerInfoHeaderTitle => this.Get(nameof(this.OmnichannelCustomerInfoHeaderTitle));

    /// <summary>Localized tooltip for customer reply mode icon button.</summary>
    public string PublicReplyModeTooltip => this.Get(nameof(this.PublicReplyModeTooltip));

    /// <summary>Localized tooltip for internal note mode icon button.</summary>
    public string InternalNoteModeTooltip => this.Get(nameof(this.InternalNoteModeTooltip));

    /// <summary>Localized compact badge label when internal note mode is active.</summary>
    public string InternalNoteActiveChip => this.Get(nameof(this.InternalNoteActiveChip));

    /// <summary>Localized unassigned agent label.</summary>
    public string OmnichannelUnassignedLabel => this.Get(nameof(this.OmnichannelUnassignedLabel));

    /// <summary>Localized assign-to-me action label.</summary>
    public string OmnichannelAssignToMeButton => this.Get(nameof(this.OmnichannelAssignToMeButton));

    /// <summary>Localized search placeholder in the agent assignee picker.</summary>
    public string OmnichannelAssigneeSearchPlaceholder => this.Get(nameof(this.OmnichannelAssigneeSearchPlaceholder));

    /// <summary>Localized tooltip for copying the phone number of the customer.</summary>
    public string OmnichannelCopyHandleTooltip => this.Get(nameof(this.OmnichannelCopyHandleTooltip));

    /// <summary>Localized placeholder for editing customer display name.</summary>
    public string OmnichannelCustomerNamePlaceholder => this.Get(nameof(this.OmnichannelCustomerNamePlaceholder));

    /// <summary>Localized placeholder for editing the phone number of the customer.</summary>
    public string OmnichannelCustomerHandlePlaceholder => this.Get(nameof(this.OmnichannelCustomerHandlePlaceholder));

    /// <summary>Localized line shown when the customer details could not be loaded.</summary>
    public string OmnichannelCustomerDetailsLoadFailed => this.Get(nameof(this.OmnichannelCustomerDetailsLoadFailed));

    /// <summary>Localized button that loads the customer details again.</summary>
    public string OmnichannelCustomerDetailsRetry => this.Get(nameof(this.OmnichannelCustomerDetailsRetry));

    /// <summary>Localized tooltip for adding a quick reply template.</summary>
    public string OmnichannelAddQuickReplyTooltip => this.Get(nameof(this.OmnichannelAddQuickReplyTooltip));

    /// <summary>Localized tooltip for editing a quick reply template.</summary>
    public string OmnichannelEditQuickReplyTooltip => this.Get(nameof(this.OmnichannelEditQuickReplyTooltip));

    /// <summary>Localized tooltip for deleting a quick reply template.</summary>
    public string OmnichannelDeleteQuickReplyTooltip => this.Get(nameof(this.OmnichannelDeleteQuickReplyTooltip));

    /// <summary>Localized shortcut input placeholder for quick reply editor.</summary>
    public string OmnichannelQuickReplyShortcutPlaceholder => this.Get(nameof(this.OmnichannelQuickReplyShortcutPlaceholder));

    /// <summary>Localized title input placeholder for quick reply editor.</summary>
    public string OmnichannelQuickReplyTitlePlaceholder => this.Get(nameof(this.OmnichannelQuickReplyTitlePlaceholder));

    /// <summary>Localized content input placeholder for quick reply editor.</summary>
    public string OmnichannelQuickReplyContentPlaceholder => this.Get(nameof(this.OmnichannelQuickReplyContentPlaceholder));

    /// <summary>Localized search messages quick action label.</summary>
    public string QuickActionSearchMessagesLabel => this.Get(nameof(this.QuickActionSearchMessagesLabel));

    /// <summary>Localized organization-shared labels dialog title.</summary>
    public string ManageOrganizationLabelsModalTitle => this.Get(nameof(this.ManageOrganizationLabelsModalTitle));

    /// <summary>Localized organization-shared labels subtitle.</summary>
    public string OrganizationLabelsSubtitle => this.Get(nameof(this.OrganizationLabelsSubtitle));

    /// <summary>Localized manage organization labels button label.</summary>
    public string ManageOrganizationLabelsButton => this.Get(nameof(this.ManageOrganizationLabelsButton));

    /// <summary>Localized assign colleague button label.</summary>
    public string OmnichannelAssignButton => this.Get(nameof(this.OmnichannelAssignButton));

    /// <summary>Localized unassign all agents button label.</summary>
    public string OmnichannelUnassignAllButton => this.Get(nameof(this.OmnichannelUnassignAllButton));

    /// <summary>Localized remove individual assignee tooltip.</summary>
    public string OmnichannelRemoveAssigneeTooltip => this.Get(nameof(this.OmnichannelRemoveAssigneeTooltip));

    /// <summary>Localized heading of the placeholders in the quick-reply editor.</summary>
    public string QuickReplyPlaceholderListTitle => this.Get(nameof(this.QuickReplyPlaceholderListTitle));

    /// <summary>Localized meaning of the customer name placeholder.</summary>
    public string QuickReplyPlaceholderContactName => this.Get(nameof(this.QuickReplyPlaceholderContactName));

    /// <summary>Localized meaning of the customer first name placeholder.</summary>
    public string QuickReplyPlaceholderContactFirstName => this.Get(nameof(this.QuickReplyPlaceholderContactFirstName));

    /// <summary>Localized meaning of the member name placeholder.</summary>
    public string QuickReplyPlaceholderAgentName => this.Get(nameof(this.QuickReplyPlaceholderAgentName));

    /// <summary>Localized meaning of the channel account name placeholder.</summary>
    public string QuickReplyPlaceholderAccountName => this.Get(nameof(this.QuickReplyPlaceholderAccountName));

    /// <summary>Localized quick replies toolbar flyout header.</summary>
    public string QuickReplyFlyoutTitle => this.Get(nameof(this.QuickReplyFlyoutTitle));

    /// <summary>Localized search placeholder in quick replies toolbar flyout.</summary>
    public string QuickReplySearchPlaceholder => this.Get(nameof(this.QuickReplySearchPlaceholder));

    /// <summary>Localized empty state hint in quick replies toolbar flyout.</summary>
    public string QuickReplyEmptyHint => this.Get(nameof(this.QuickReplyEmptyHint));

    /// <summary>Localized mobile bottom tab label for Messages.</summary>
    public string MobileTabMessages => this.Get(nameof(this.MobileTabMessages));

    /// <summary>Localized mobile bottom tab label for Contacts.</summary>
    public string MobileTabContacts => this.Get(nameof(this.MobileTabContacts));

    /// <summary>Localized mobile bottom tab label for Omnichannel Support.</summary>
    public string MobileTabSupport => this.Get(nameof(this.MobileTabSupport));

    /// <summary>Localized mobile bottom tab label for Me.</summary>
    public string MobileTabMe => this.Get(nameof(this.MobileTabMe));

    /// <summary>Localized hint of the Me page row that opens the contacts.</summary>
    public string MobileMeContactsSubtitle => this.Get(nameof(this.MobileMeContactsSubtitle));

    /// <summary>Localized placeholder of the search box of the contacts page on a phone.</summary>
    public string ContactsSearchPlaceholder => this.Get(nameof(this.ContactsSearchPlaceholder));

    /// <summary>Localized mobile Me hub item title for workspaces.</summary>
    public string MobileMeWorkspaceTitle => this.Get(nameof(this.MobileMeWorkspaceTitle));

    /// <summary>Localized mobile Me hub item subtitle for workspaces.</summary>
    public string MobileMeWorkspaceSubtitle => this.Get(nameof(this.MobileMeWorkspaceSubtitle));

    /// <summary>Localized mobile Me hub item title for labels.</summary>
    public string MobileMeLabelsTitle => this.Get(nameof(this.MobileMeLabelsTitle));

    /// <summary>Localized mobile Me hub item subtitle for labels.</summary>
    public string MobileMeLabelsSubtitle => this.Get(nameof(this.MobileMeLabelsSubtitle));

    /// <summary>Localized mobile Me hub item title for local storage.</summary>
    public string MobileMeStorageTitle => this.Get(nameof(this.MobileMeStorageTitle));

    /// <summary>Localized mobile Me hub item subtitle for local storage.</summary>
    public string MobileMeStorageSubtitle => this.Get(nameof(this.MobileMeStorageSubtitle));

    /// <summary>Localized mobile Me hub item title for message sync.</summary>
    public string MobileMeSyncTitle => this.Get(nameof(this.MobileMeSyncTitle));

    /// <summary>Localized mobile Me hub item subtitle for message sync.</summary>
    public string MobileMeSyncSubtitle => this.Get(nameof(this.MobileMeSyncSubtitle));

    /// <summary>Localized mobile Me hub item subtitle for account and security.</summary>
    public string MobileMeAccountSubtitle => this.Get(nameof(this.MobileMeAccountSubtitle));

    /// <summary>Localized mobile Me hub item subtitle for privacy.</summary>
    public string MobileMePrivacySubtitle => this.Get(nameof(this.MobileMePrivacySubtitle));

    /// <summary>Localized mobile Settings row label for switching account.</summary>
    public string MobileSettingsSwitchAccount => this.Get(nameof(this.MobileSettingsSwitchAccount));

    /// <summary>Localized mobile Settings logout button label.</summary>
    public string MobileSettingsLogoutButton => this.Get(nameof(this.MobileSettingsLogoutButton));

    /// <summary>Localized mobile composer tool grid label for Document.</summary>
    public string MobileToolDocument => this.Get(nameof(this.MobileToolDocument));

    /// <summary>Localized mobile composer tool grid label for Folder.</summary>
    public string MobileToolFolder => this.Get(nameof(this.MobileToolFolder));

    /// <summary>Localized mobile composer tool grid label for Reminder.</summary>
    public string MobileToolReminder => this.Get(nameof(this.MobileToolReminder));

    /// <summary>Localized mobile composer tool grid label for Poll.</summary>
    public string MobileToolPoll => this.Get(nameof(this.MobileToolPoll));

    /// <summary>Localized mobile composer tool grid label for Contact Card.</summary>
    public string MobileToolContactCard => this.Get(nameof(this.MobileToolContactCard));

    /// <summary>Localized mobile composer tool grid label for Note.</summary>
    public string MobileToolNote => this.Get(nameof(this.MobileToolNote));

    /// <summary>Localized mobile composer tool grid label for Quick Reply.</summary>
    public string MobileToolQuickReply => this.Get(nameof(this.MobileToolQuickReply));

    /// <summary>Localized mobile composer tool grid label for Text Formatting.</summary>
    public string MobileToolFormat => this.Get(nameof(this.MobileToolFormat));

    /// <summary>Localized quick action label for viewing a peer profile.</summary>
    public string QuickActionViewProfileLabel => this.Get(nameof(this.QuickActionViewProfileLabel));

    /// <summary>Localized tooltip for jumping from a shared link row to its source message.</summary>
    public string JumpToSourceMessageTooltip => this.Get(nameof(this.JumpToSourceMessageTooltip));

    /// <summary>Localized status label indicating an attachment is stored on Cloud.</summary>
    public string AttachmentOnCloudStatus => this.Get(nameof(this.AttachmentOnCloudStatus));

    /// <summary>Localized status label indicating an attachment is available locally on device.</summary>
    public string AttachmentOnDeviceStatus => this.Get(nameof(this.AttachmentOnDeviceStatus));

    /// <summary>Localized tooltip for opening the local folder containing an attachment.</summary>
    public string AttachmentOpenFolderTooltip => this.Get(nameof(this.AttachmentOpenFolderTooltip));

    /// <summary>Localized tooltip for downloading an attachment.</summary>
    public string AttachmentDownloadTooltip => this.Get(nameof(this.AttachmentDownloadTooltip));

    /// <summary>Localized shared-media item context menu label for copying the item.</summary>
    public string MediaItemMenuCopy => this.Get(nameof(this.MediaItemMenuCopy));

    /// <summary>Localized shared-media item context menu label for forwarding the item.</summary>
    public string MediaItemMenuForward => this.Get(nameof(this.MediaItemMenuForward));

    /// <summary>Localized shared-media item context menu label for saving the item to the device.</summary>
    public string MediaItemMenuSaveToDevice => this.Get(nameof(this.MediaItemMenuSaveToDevice));

    /// <summary>Localized shared-media item context menu label for jumping to the source message.</summary>
    public string MediaItemMenuJumpToMessage => this.Get(nameof(this.MediaItemMenuJumpToMessage));

    /// <summary>Localized shared-media item context menu label for downloading the item.</summary>
    public string MediaItemMenuDownload => this.Get(nameof(this.MediaItemMenuDownload));

    /// <summary>Localized shared-media panel button that enters multi-select mode.</summary>
    public string MediaSelectButton => this.Get(nameof(this.MediaSelectButton));

    /// <summary>Localized shared-media panel button that leaves multi-select mode.</summary>
    public string MediaSelectDoneButton => this.Get(nameof(this.MediaSelectDoneButton));

    /// <summary>Localized shared-media selection count format ({0} = number selected).</summary>
    public string MediaSelectionCountFormat => this.Get(nameof(this.MediaSelectionCountFormat));

    /// <summary>Localized delivery status pill text when a message is sent.</summary>
    public string DeliveryPillSentLabel => this.Get(nameof(this.DeliveryPillSentLabel));

    /// <summary>Localized delivery status pill text when a message has been seen.</summary>
    public string DeliveryPillSeenLabel => this.Get(nameof(this.DeliveryPillSeenLabel));

    /// <summary>Localized delivery status pill text while the platform has not taken a reply yet.</summary>
    public string DeliveryPillWaitingLabel => this.Get(nameof(this.DeliveryPillWaitingLabel));

    /// <summary>Localized delivery status pill text while a message is sending.</summary>
    public string DeliveryPillSendingLabel => this.Get(nameof(this.DeliveryPillSendingLabel));

    /// <summary>Localized delivery status pill text when only some parts of a message were delivered.</summary>
    public string DeliveryPillPartiallySentLabel => this.Get(nameof(this.DeliveryPillPartiallySentLabel));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorGeneric</c>.</summary>
    public string OmnichannelErrorGeneric => this.Get(nameof(this.OmnichannelErrorGeneric));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorNoPermission</c>.</summary>
    public string OmnichannelErrorNoPermission => this.Get(nameof(this.OmnichannelErrorNoPermission));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorQuickReplyDuplicate</c>.</summary>
    public string OmnichannelErrorQuickReplyDuplicate => this.Get(nameof(this.OmnichannelErrorQuickReplyDuplicate));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorQuickReplyInvalid</c>.</summary>
    public string OmnichannelErrorQuickReplyInvalid => this.Get(nameof(this.OmnichannelErrorQuickReplyInvalid));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorTagDuplicate</c>.</summary>
    public string OmnichannelErrorTagDuplicate => this.Get(nameof(this.OmnichannelErrorTagDuplicate));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorTagInvalid</c>.</summary>
    public string OmnichannelErrorTagInvalid => this.Get(nameof(this.OmnichannelErrorTagInvalid));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorPhoneInvalid</c>.</summary>
    public string OmnichannelErrorPhoneInvalid => this.Get(nameof(this.OmnichannelErrorPhoneInvalid));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorPin</c>.</summary>
    public string OmnichannelErrorPin => this.Get(nameof(this.OmnichannelErrorPin));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorUnread</c>.</summary>
    public string OmnichannelErrorUnread => this.Get(nameof(this.OmnichannelErrorUnread));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorAssignment</c>.</summary>
    public string OmnichannelErrorAssignment => this.Get(nameof(this.OmnichannelErrorAssignment));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorQuickReplyDelete</c>.</summary>
    public string OmnichannelErrorQuickReplyDelete => this.Get(nameof(this.OmnichannelErrorQuickReplyDelete));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorContactNotFound</c>.</summary>
    public string OmnichannelErrorContactNotFound => this.Get(nameof(this.OmnichannelErrorContactNotFound));

    /// <summary>Localized omnichannel string <c>OmnichannelErrorContactMerged</c>.</summary>
    public string OmnichannelErrorContactMerged => this.Get(nameof(this.OmnichannelErrorContactMerged));

    /// <summary>Localized omnichannel string <c>OmnichannelQuickReplySharedToggle</c>.</summary>
    public string OmnichannelQuickReplySharedToggle => this.Get(nameof(this.OmnichannelQuickReplySharedToggle));

    /// <summary>Localized omnichannel string <c>OmnichannelLoadFailed</c>.</summary>
    public string OmnichannelLoadFailed => this.Get(nameof(this.OmnichannelLoadFailed));

    /// <summary>Localized string <c>ErrorHostKeyChangedTitle</c>.</summary>
    public string ErrorHostKeyChangedTitle => this.Get(nameof(this.ErrorHostKeyChangedTitle));

    /// <summary>Localized string <c>ConnectionReconnecting</c>.</summary>
    public string ConnectionReconnecting => this.Get(nameof(this.ConnectionReconnecting));

    /// <summary>Localized string <c>SessionEndedTitle</c>.</summary>
    public string SessionEndedTitle => this.Get(nameof(this.SessionEndedTitle));

    /// <summary>Localized string <c>SessionEndedMessage</c>.</summary>
    public string SessionEndedMessage => this.Get(nameof(this.SessionEndedMessage));

    /// <summary>Localized string <c>ReactionLikeName</c>.</summary>
    public string ReactionLikeName => this.Get(nameof(this.ReactionLikeName));

    /// <summary>Localized string <c>ReactionHeartName</c>.</summary>
    public string ReactionHeartName => this.Get(nameof(this.ReactionHeartName));

    /// <summary>Localized string <c>ReactionHahaName</c>.</summary>
    public string ReactionHahaName => this.Get(nameof(this.ReactionHahaName));

    /// <summary>Localized string <c>ReactionWowName</c>.</summary>
    public string ReactionWowName => this.Get(nameof(this.ReactionWowName));

    /// <summary>Localized string <c>ReactionCryName</c>.</summary>
    public string ReactionCryName => this.Get(nameof(this.ReactionCryName));

    /// <summary>Localized string <c>ReactionAngryName</c>.</summary>
    public string ReactionAngryName => this.Get(nameof(this.ReactionAngryName));

    /// <summary>Localized string <c>ReactionPickerAccessibleName</c>.</summary>
    public string ReactionPickerAccessibleName => this.Get(nameof(this.ReactionPickerAccessibleName));

    /// <summary>Localized string <c>SearchNoResults</c>.</summary>
    public string SearchNoResults => this.Get(nameof(this.SearchNoResults));

    /// <summary>Localized string <c>SearchLoadMore</c>.</summary>
    public string SearchLoadMore => this.Get(nameof(this.SearchLoadMore));

    /// <summary>Localized string <c>SearchMinLengthHint</c>.</summary>
    public string SearchMinLengthHint => this.Get(nameof(this.SearchMinLengthHint));

    /// <summary>Localized string <c>SearchShortTextLeftOutHint</c>.</summary>
    public string SearchShortTextLeftOutHint => this.Get(nameof(this.SearchShortTextLeftOutHint));

    /// <summary>Localized string <c>SearchByFiltersHint</c>.</summary>
    public string SearchByFiltersHint => this.Get(nameof(this.SearchByFiltersHint));

    /// <summary>Localized string <c>SearchMessageUnavailable</c>.</summary>
    public string SearchMessageUnavailable => this.Get(nameof(this.SearchMessageUnavailable));

    /// <summary>Localized string <c>NewestMessagesPill</c>.</summary>
    public string NewestMessagesPill => this.Get(nameof(this.NewestMessagesPill));

    /// <summary>Localized string <c>SearchSearching</c>.</summary>
    public string SearchSearching => this.Get(nameof(this.SearchSearching));

    /// <summary>Localized string <c>AttachmentTooLarge</c>.</summary>
    public string AttachmentTooLarge => this.Get(nameof(this.AttachmentTooLarge));

    /// <summary>Localized string <c>AttachmentFolderTooLarge</c>.</summary>
    public string AttachmentFolderTooLarge => this.Get(nameof(this.AttachmentFolderTooLarge));

    /// <summary>Localized string <c>AttachmentUnreadable</c>.</summary>
    public string AttachmentUnreadable => this.Get(nameof(this.AttachmentUnreadable));

    /// <summary>Localized string <c>AttachmentEmpty</c>.</summary>
    public string AttachmentEmpty => this.Get(nameof(this.AttachmentEmpty));

    /// <summary>Localized string <c>AttachmentAddLimit</c>, with the limits of one add filled in.</summary>
    public string AttachmentAddLimit => this.Format(nameof(this.AttachmentAddLimit), AttachmentBatch.MaxFiles, AttachmentBatch.MaxBytes / (1024 * 1024));

    /// <summary>Localized string <c>AttachmentVideoOpening</c>.</summary>
    public string AttachmentVideoOpening => this.Get(nameof(this.AttachmentVideoOpening));

    /// <summary>Localized string <c>AttachmentVideoFailed</c>.</summary>
    public string AttachmentVideoFailed => this.Get(nameof(this.AttachmentVideoFailed));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeCustomerButton</c>.</summary>
    public string OmnichannelMergeCustomerButton => this.Get(nameof(this.OmnichannelMergeCustomerButton));

    /// <summary>Localized omnichannel string <c>OmnichannelMergePickerTitle</c>.</summary>
    public string OmnichannelMergePickerTitle => this.Get(nameof(this.OmnichannelMergePickerTitle));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeSearchPlaceholder</c>.</summary>
    public string OmnichannelMergeSearchPlaceholder => this.Get(nameof(this.OmnichannelMergeSearchPlaceholder));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeConversationCount</c>.</summary>
    public string OmnichannelMergeConversationCount => this.Get(nameof(this.OmnichannelMergeConversationCount));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeSameAccountWarning</c>.</summary>
    public string OmnichannelMergeSameAccountWarning => this.Get(nameof(this.OmnichannelMergeSameAccountWarning));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeConfirmText</c>.</summary>
    public string OmnichannelMergeConfirmText => this.Get(nameof(this.OmnichannelMergeConfirmText));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeConfirmButton</c>.</summary>
    public string OmnichannelMergeConfirmButton => this.Get(nameof(this.OmnichannelMergeConfirmButton));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeErrorForbidden</c>.</summary>
    public string OmnichannelMergeErrorForbidden => this.Get(nameof(this.OmnichannelMergeErrorForbidden));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeErrorNotFound</c>.</summary>
    public string OmnichannelMergeErrorNotFound => this.Get(nameof(this.OmnichannelMergeErrorNotFound));

    /// <summary>Localized omnichannel string <c>OmnichannelMergeErrorInvalid</c>.</summary>
    public string OmnichannelMergeErrorInvalid => this.Get(nameof(this.OmnichannelMergeErrorInvalid));
    /// <summary>Localized string <c>OverseeEntryLabel</c>.</summary>
    public string OverseeEntryLabel => this.Get(nameof(this.OverseeEntryLabel));

    /// <summary>Localized string <c>OverseeCloseLabel</c>.</summary>
    public string OverseeCloseLabel => this.Get(nameof(this.OverseeCloseLabel));

    /// <summary>Localized string <c>OverseeDeletedRoom</c>.</summary>
    public string OverseeDeletedRoom => this.Get(nameof(this.OverseeDeletedRoom));

    /// <summary>Localized string <c>OverseeRoomListEmpty</c>.</summary>
    public string OverseeRoomListEmpty => this.Get(nameof(this.OverseeRoomListEmpty));

    /// <summary>Localized string <c>OverseeLoadMore</c>.</summary>
    public string OverseeLoadMore => this.Get(nameof(this.OverseeLoadMore));

    /// <summary>Localized string <c>SettingsUpdateReleaseNotes</c>.</summary>
    public string SettingsUpdateReleaseNotes => this.Get(nameof(this.SettingsUpdateReleaseNotes));

    /// <summary>Localized string <c>OverseeAccessDenied</c>.</summary>
    public string OverseeAccessDenied => this.Get(nameof(this.OverseeAccessDenied));

    /// <summary>Localized string <c>RateLimitedNotice</c>.</summary>
    public string RateLimitedNotice => this.Get(nameof(this.RateLimitedNotice));

    /// <summary>Localized string <c>RemovedFromRoomNotice</c>.</summary>
    public string RemovedFromRoomNotice => this.Get(nameof(this.RemovedFromRoomNotice));

    /// <summary>Localized string <c>AttachmentRejectedTitle</c>.</summary>
    public string AttachmentRejectedTitle => this.Get(nameof(this.AttachmentRejectedTitle));

    /// <summary>Localized privacy notice title.</summary>
    public string PrivacyNoticeTitle => this.Get(nameof(this.PrivacyNoticeTitle));

    /// <summary>Localized privacy notice version line format.</summary>
    public string PrivacyNoticeVersion => this.Get(nameof(this.PrivacyNoticeVersion));

    /// <summary>Localized privacy notice body.</summary>
    public string PrivacyNoticeBody => this.Get(nameof(this.PrivacyNoticeBody));

    /// <summary>Localized privacy notice accept checkbox label.</summary>
    public string PrivacyNoticeAccept => this.Get(nameof(this.PrivacyNoticeAccept));

    /// <summary>Localized privacy notice continue button label.</summary>
    public string PrivacyNoticeContinue => this.Get(nameof(this.PrivacyNoticeContinue));

    /// <summary>Localized privacy notice acknowledgement error.</summary>
    public string PrivacyNoticeError => this.Get(nameof(this.PrivacyNoticeError));

    /// <summary>Localized privacy notice checking text.</summary>
    public string PrivacyNoticeChecking => this.Get(nameof(this.PrivacyNoticeChecking));

    /// <summary>Localized privacy notice retry button label.</summary>
    public string PrivacyNoticeRetry => this.Get(nameof(this.PrivacyNoticeRetry));

    /// <summary>Localized privacy notice status unavailable text.</summary>
    public string PrivacyNoticeUnavailable => this.Get(nameof(this.PrivacyNoticeUnavailable));

    /// <summary>Localized privacy notice update required text.</summary>
    public string PrivacyNoticeUpdateRequired => this.Get(nameof(this.PrivacyNoticeUpdateRequired));

    /// <summary>Localized privacy notice sign out button label.</summary>
    public string PrivacyNoticeSignOut => this.Get(nameof(this.PrivacyNoticeSignOut));

    /// <summary>Localized single-typer label.</summary>
    public string TypingOne => this.Get(nameof(this.TypingOne));

    /// <summary>Localized two-typer label.</summary>
    public string TypingTwo => this.Get(nameof(this.TypingTwo));

    /// <summary>Localized many-typer label.</summary>
    public string TypingMany => this.Get(nameof(this.TypingMany));

    /// <summary>Localized seen-by label listing readers.</summary>
    public string SeenBy => this.Get(nameof(this.SeenBy));

    /// <summary>Localized seen-by label with an overflow count.</summary>
    public string SeenByMore => this.Get(nameof(this.SeenByMore));

    /// <summary>Localized seen-by count label for large rooms.</summary>
    public string SeenByCount => this.Get(nameof(this.SeenByCount));

    /// <summary>Localized DisappearingModalTitle text.</summary>
    public string DisappearingModalTitle => this.Get(nameof(this.DisappearingModalTitle));

    /// <summary>Localized NotifyLevelRowTitle text.</summary>
    public string NotifyLevelRowTitle => this.Get(nameof(this.NotifyLevelRowTitle));

    /// <summary>Localized NotifyLevelModalTitle text.</summary>
    public string NotifyLevelModalTitle => this.Get(nameof(this.NotifyLevelModalTitle));

    /// <summary>Localized NotifyLevelModalPrompt text.</summary>
    public string NotifyLevelModalPrompt => this.Get(nameof(this.NotifyLevelModalPrompt));

    /// <summary>Localized NotifyLevelOptionDefault text.</summary>
    public string NotifyLevelOptionDefault => this.Get(nameof(this.NotifyLevelOptionDefault));

    /// <summary>Localized NotifyLevelOptionAll text.</summary>
    public string NotifyLevelOptionAll => this.Get(nameof(this.NotifyLevelOptionAll));

    /// <summary>Localized NotifyLevelOptionMentions text.</summary>
    public string NotifyLevelOptionMentions => this.Get(nameof(this.NotifyLevelOptionMentions));

    /// <summary>Localized NotifyLevelOptionNone text.</summary>
    public string NotifyLevelOptionNone => this.Get(nameof(this.NotifyLevelOptionNone));

    /// <summary>Localized string <c>MessageActionEdit</c>.</summary>
    public string MessageActionEdit => this.Get(nameof(this.MessageActionEdit));

    /// <summary>Localized string <c>MessageActionRecall</c>.</summary>
    public string MessageActionRecall => this.Get(nameof(this.MessageActionRecall));

    /// <summary>Localized string <c>MessageEditDialogTitle</c>.</summary>
    public string MessageEditDialogTitle => this.Get(nameof(this.MessageEditDialogTitle));

    /// <summary>Localized string <c>MessageEditSave</c>.</summary>
    public string MessageEditSave => this.Get(nameof(this.MessageEditSave));

    /// <summary>Localized string <c>MessageEditCancel</c>.</summary>
    public string MessageEditCancel => this.Get(nameof(this.MessageEditCancel));

    /// <summary>Localized string <c>MessageRecallConfirmTitle</c>.</summary>
    public string MessageRecallConfirmTitle => this.Get(nameof(this.MessageRecallConfirmTitle));

    /// <summary>Localized string <c>MessageRecallConfirmBody</c>.</summary>
    public string MessageRecallConfirmBody => this.Get(nameof(this.MessageRecallConfirmBody));

    /// <summary>Localized string <c>MessageActionFailed</c>.</summary>
    public string MessageActionFailed => this.Get(nameof(this.MessageActionFailed));

    /// <summary>Localized string <c>ChannelRecallNotConfirmed</c>.</summary>
    public string ChannelRecallNotConfirmed => this.Get(nameof(this.ChannelRecallNotConfirmed));

    /// <summary>Localized string <c>ComposerMentionAllHint</c>.</summary>
    public string ComposerMentionAllHint => this.Get(nameof(this.ComposerMentionAllHint));

    /// <summary>Localized string <c>Room_UnitBadge_Class</c>.</summary>
    public string Room_UnitBadge_Class => this.Get(nameof(this.Room_UnitBadge_Class));

    /// <summary>Localized string <c>Room_UnitBadge_Campus</c>.</summary>
    public string Room_UnitBadge_Campus => this.Get(nameof(this.Room_UnitBadge_Campus));

    /// <summary>Localized string <c>Room_UnitBadge_Team</c>.</summary>
    public string Room_UnitBadge_Team => this.Get(nameof(this.Room_UnitBadge_Team));

    /// <summary>Localized string <c>AgentAvailabilityTitle</c>.</summary>
    public string AgentAvailabilityTitle => this.Get(nameof(this.AgentAvailabilityTitle));

    /// <summary>Localized string <c>AgentAvailabilityAvailable</c>.</summary>
    public string AgentAvailabilityAvailable => this.Get(nameof(this.AgentAvailabilityAvailable));

    /// <summary>Localized string <c>AgentAvailabilityAway</c>.</summary>
    public string AgentAvailabilityAway => this.Get(nameof(this.AgentAvailabilityAway));

    /// <summary>Localized string <c>AgentAvailabilityLocked</c>.</summary>
    public string AgentAvailabilityLocked => this.Get(nameof(this.AgentAvailabilityLocked));

    /// <summary>Localized string <c>AgentAvailabilityOffline</c>.</summary>
    public string AgentAvailabilityOffline => this.Get(nameof(this.AgentAvailabilityOffline));

    /// <summary>Localized string <c>AgentAvailabilityLockedByManager</c>.</summary>
    public string AgentAvailabilityLockedByManager => this.Get(nameof(this.AgentAvailabilityLockedByManager));

    /// <summary>Localized string <c>AgentAvailabilityForbidden</c>.</summary>
    public string AgentAvailabilityForbidden => this.Get(nameof(this.AgentAvailabilityForbidden));

    /// <summary>Localized string <c>AgentAvailabilityFailed</c>.</summary>
    public string AgentAvailabilityFailed => this.Get(nameof(this.AgentAvailabilityFailed));

    /// <summary>Localized string <c>AgentAvailabilityTeamTitle</c>.</summary>
    public string AgentAvailabilityTeamTitle => this.Get(nameof(this.AgentAvailabilityTeamTitle));

    /// <summary>Localized string <c>AgentAvailabilityUnreplied</c>.</summary>
    public string AgentAvailabilityUnreplied => this.Get(nameof(this.AgentAvailabilityUnreplied));

    /// <summary>Localized string <c>AgentAvailabilityUnknownMember</c>.</summary>
    public string AgentAvailabilityUnknownMember => this.Get(nameof(this.AgentAvailabilityUnknownMember));

    /// <summary>Localized string <c>AgentAvailabilityTeamSummary</c>.</summary>
    public string AgentAvailabilityTeamSummary => this.Get(nameof(this.AgentAvailabilityTeamSummary));

    /// <summary>Localized string <c>SharingBlockedLabel</c>.</summary>
    public string SharingBlockedLabel => this.Get(nameof(this.SharingBlockedLabel));

    /// <summary>Localized string <c>SharingBlockedSubtitle</c>.</summary>
    public string SharingBlockedSubtitle => this.Get(nameof(this.SharingBlockedSubtitle));

    /// <summary>Localized string <c>SharingBlockedHelp</c>.</summary>
    public string SharingBlockedHelp => this.Get(nameof(this.SharingBlockedHelp));

    /// <summary>Localized string <c>SidebarSearchRoomsHeader</c>.</summary>
    public string SidebarSearchRoomsHeader => this.Get(nameof(this.SidebarSearchRoomsHeader));

    /// <summary>Localized string <c>SidebarSearchMessagesHeader</c>.</summary>
    public string SidebarSearchMessagesHeader => this.Get(nameof(this.SidebarSearchMessagesHeader));

    /// <summary>Localized string <c>SidebarSearchCustomerNotSearched</c>.</summary>
    public string SidebarSearchCustomerNotSearched => this.Get(nameof(this.SidebarSearchCustomerNotSearched));

    /// <summary>Localized string <c>SidebarSearchNoMessages</c>.</summary>
    public string SidebarSearchNoMessages => this.Get(nameof(this.SidebarSearchNoMessages));

    /// <summary>Localized string <c>SidebarSearchSearching</c>.</summary>
    public string SidebarSearchSearching => this.Get(nameof(this.SidebarSearchSearching));

    /// <summary>Localized string <c>SharingBlockedBanner</c>.</summary>
    public string SharingBlockedBanner => this.Get(nameof(this.SharingBlockedBanner));

    /// <summary>Localized string <c>SharingBlockedBannerPartial</c>.</summary>
    public string SharingBlockedBannerPartial => this.Get(nameof(this.SharingBlockedBannerPartial));

    /// <summary>Localized string <c>SharingBlockedCoverText</c>.</summary>
    public string SharingBlockedCoverText => this.Get(nameof(this.SharingBlockedCoverText));

    /// <summary>Localized text for <c>MarkUnreadMenuLabel</c>.</summary>
    public string MarkUnreadMenuLabel => this.Get(nameof(this.MarkUnreadMenuLabel));

    /// <summary>Localized text for <c>MarkReadMenuLabel</c>.</summary>
    public string MarkReadMenuLabel => this.Get(nameof(this.MarkReadMenuLabel));

    /// <summary>Localized text for <c>ConversationUnreadDotAutomationName</c>.</summary>
    public string ConversationUnreadDotAutomationName => this.Get(nameof(this.ConversationUnreadDotAutomationName));

    /// <summary>Localized text for <c>FriendRequestEntryLabel</c>.</summary>
    public string FriendRequestEntryLabel => this.Get(nameof(this.FriendRequestEntryLabel));

    /// <summary>Localized text for <c>FriendRequestModalTitle</c>.</summary>
    public string FriendRequestModalTitle => this.Get(nameof(this.FriendRequestModalTitle));

    /// <summary>Localized text for <c>FriendRequestAccountLabel</c>.</summary>
    public string FriendRequestAccountLabel => this.Get(nameof(this.FriendRequestAccountLabel));

    /// <summary>Localized text for <c>FriendRequestAccountPlaceholder</c>.</summary>
    public string FriendRequestAccountPlaceholder => this.Get(nameof(this.FriendRequestAccountPlaceholder));

    /// <summary>Localized text for <c>FriendRequestByPhoneLabel</c>.</summary>
    public string FriendRequestByPhoneLabel => this.Get(nameof(this.FriendRequestByPhoneLabel));

    /// <summary>Localized text for <c>FriendRequestPhoneLabel</c>.</summary>
    public string FriendRequestPhoneLabel => this.Get(nameof(this.FriendRequestPhoneLabel));

    /// <summary>Localized text for <c>FriendRequestPhoneWatermark</c>.</summary>
    public string FriendRequestPhoneWatermark => this.Get(nameof(this.FriendRequestPhoneWatermark));

    /// <summary>Localized text for <c>FriendRequestFindButton</c>.</summary>
    public string FriendRequestFindButton => this.Get(nameof(this.FriendRequestFindButton));

    /// <summary>Localized text for <c>FriendRequestSearching</c>.</summary>
    public string FriendRequestSearching => this.Get(nameof(this.FriendRequestSearching));

    /// <summary>Localized text for <c>FriendRequestFoundPrompt</c>.</summary>
    public string FriendRequestFoundPrompt => this.Get(nameof(this.FriendRequestFoundPrompt));

    /// <summary>Localized text for <c>FriendRequestGreetingLabel</c>.</summary>
    public string FriendRequestGreetingLabel => this.Get(nameof(this.FriendRequestGreetingLabel));

    /// <summary>Localized text for <c>FriendRequestGreetingWatermark</c>.</summary>
    public string FriendRequestGreetingWatermark => this.Get(nameof(this.FriendRequestGreetingWatermark));

    /// <summary>Localized text for <c>FriendRequestSendButton</c>.</summary>
    public string FriendRequestSendButton => this.Get(nameof(this.FriendRequestSendButton));

    /// <summary>Localized text for <c>FriendRequestSending</c>.</summary>
    public string FriendRequestSending => this.Get(nameof(this.FriendRequestSending));

    /// <summary>Localized text for <c>FriendRequestSentNotice</c>.</summary>
    public string FriendRequestSentNotice => this.Get(nameof(this.FriendRequestSentNotice));

    /// <summary>Localized text for <c>FriendRequestSentListTitle</c>.</summary>
    public string FriendRequestSentListTitle => this.Get(nameof(this.FriendRequestSentListTitle));

    /// <summary>Localized text for <c>FriendRequestWithdrawButton</c>.</summary>
    public string FriendRequestWithdrawButton => this.Get(nameof(this.FriendRequestWithdrawButton));

    /// <summary>Localized text for <c>FriendRequestWithdrawing</c>.</summary>
    public string FriendRequestWithdrawing => this.Get(nameof(this.FriendRequestWithdrawing));

    /// <summary>Localized text for <c>FriendRequestWithdrawnNotice</c>.</summary>
    public string FriendRequestWithdrawnNotice => this.Get(nameof(this.FriendRequestWithdrawnNotice));

    /// <summary>Localized text for <c>FriendRequestCloseButton</c>.</summary>
    public string FriendRequestCloseButton => this.Get(nameof(this.FriendRequestCloseButton));

    /// <summary>Localized text for <c>FriendRequestForbidden</c>.</summary>
    public string FriendRequestForbidden => this.Get(nameof(this.FriendRequestForbidden));

    /// <summary>Localized text for <c>FriendRequestUnavailable</c>.</summary>
    public string FriendRequestUnavailable => this.Get(nameof(this.FriendRequestUnavailable));

    /// <summary>Localized text for <c>FriendRequestUnsupported</c>.</summary>
    public string FriendRequestUnsupported => this.Get(nameof(this.FriendRequestUnsupported));

    /// <summary>Localized text for <c>FriendRequestAccountInactive</c>.</summary>
    public string FriendRequestAccountInactive => this.Get(nameof(this.FriendRequestAccountInactive));

    /// <summary>Localized text for <c>FriendRequestAccountPaused</c>.</summary>
    public string FriendRequestAccountPaused => this.Get(nameof(this.FriendRequestAccountPaused));

    /// <summary>Localized text for <c>FriendRequestDailyCap</c>.</summary>
    public string FriendRequestDailyCap => this.Get(nameof(this.FriendRequestDailyCap));

    /// <summary>Localized text for <c>FriendRequestCooldown</c>.</summary>
    public string FriendRequestCooldown => this.Get(nameof(this.FriendRequestCooldown));

    /// <summary>Localized text for <c>FriendRequestLookupExpired</c>.</summary>
    public string FriendRequestLookupExpired => this.Get(nameof(this.FriendRequestLookupExpired));

    /// <summary>Localized text for <c>FriendRequestInvalidPhone</c>.</summary>
    public string FriendRequestInvalidPhone => this.Get(nameof(this.FriendRequestInvalidPhone));

    /// <summary>Localized text for <c>FriendRequestInvalidGreeting</c>.</summary>
    public string FriendRequestInvalidGreeting => this.Get(nameof(this.FriendRequestInvalidGreeting));

    /// <summary>Localized text for <c>FriendRequestUndoTargetMissing</c>.</summary>
    public string FriendRequestUndoTargetMissing => this.Get(nameof(this.FriendRequestUndoTargetMissing));

    /// <summary>Localized text for <c>FriendRequestTooFast</c>.</summary>
    public string FriendRequestTooFast => this.Get(nameof(this.FriendRequestTooFast));

    /// <summary>Localized text for <c>FriendRequestNotFound</c>.</summary>
    public string FriendRequestNotFound => this.Get(nameof(this.FriendRequestNotFound));

    /// <summary>Localized text for <c>FriendRequestBlocked</c>.</summary>
    public string FriendRequestBlocked => this.Get(nameof(this.FriendRequestBlocked));

    /// <summary>Localized text for <c>FriendRequestExpired</c>.</summary>
    public string FriendRequestExpired => this.Get(nameof(this.FriendRequestExpired));

    /// <summary>Localized text for <c>FriendRequestSendUnknown</c>.</summary>
    public string FriendRequestSendUnknown => this.Get(nameof(this.FriendRequestSendUnknown));

    /// <summary>Localized text for <c>FriendRequestWithdrawUnknown</c>.</summary>
    public string FriendRequestWithdrawUnknown => this.Get(nameof(this.FriendRequestWithdrawUnknown));

    /// <summary>Localized text for <c>FriendRequestAlreadyFriends</c>.</summary>
    public string FriendRequestAlreadyFriends => this.Get(nameof(this.FriendRequestAlreadyFriends));

    /// <summary>Localized text for <c>FriendRequestAlreadyRequested</c>.</summary>
    public string FriendRequestAlreadyRequested => this.Get(nameof(this.FriendRequestAlreadyRequested));

    /// <summary>Localized text for <c>FriendRequestRejected</c>.</summary>
    public string FriendRequestRejected => this.Get(nameof(this.FriendRequestRejected));

    /// <summary>Localized text for <c>FriendRequestFailedGeneric</c>.</summary>
    public string FriendRequestFailedGeneric => this.Get(nameof(this.FriendRequestFailedGeneric));

    /// <summary>Localized load older messages button label.</summary>
    public string HistoryLoadOlder => this.Get(nameof(this.HistoryLoadOlder));

    /// <summary>Localized older messages loading text.</summary>
    public string HistoryLoading => this.Get(nameof(this.HistoryLoading));

    /// <summary>Localized no older messages text.</summary>
    public string HistoryNothingMore => this.Get(nameof(this.HistoryNothingMore));

    /// <summary>Localized older messages rate-limited text.</summary>
    public string HistoryThrottled => this.Get(nameof(this.HistoryThrottled));

    /// <summary>Localized older messages failure text.</summary>
    public string HistoryFailed => this.Get(nameof(this.HistoryFailed));

    /// <summary>Localized older messages unavailable text.</summary>
    public string HistoryUnavailable => this.Get(nameof(this.HistoryUnavailable));

    /// <summary>Localized label of the badge on a conversation of a channel without an official interface.</summary>
    public string UnofficialChannelBadge => this.Get(nameof(this.UnofficialChannelBadge));

    /// <summary>Localized sentence that explains the account risk behind that badge.</summary>
    public string UnofficialChannelRisk => this.Get(nameof(this.UnofficialChannelRisk));

    /// <summary>Localized text shown when a change could not be saved.</summary>
    public string SaveFailedNotice => this.Get(nameof(this.SaveFailedNotice));

    /// <summary>Localized text shown where a closed room's settings are.</summary>
    public string RoomClosedSettingsNotice => this.Get(nameof(this.RoomClosedSettingsNotice));

    /// <summary>Localized text shown when an action did not reach the server.</summary>
    public string ActionFailedNotice => this.Get(nameof(this.ActionFailedNotice));

    /// <summary>Gets the notice of an action that got no answer.</summary>
    public string ActionUnconfirmedNotice => this.Get(nameof(this.ActionUnconfirmedNotice));

    /// <summary>Gets the <c>AttachmentNoConnectionNotice</c> text.</summary>
    public string AttachmentNoConnectionNotice => this.Get(nameof(this.AttachmentNoConnectionNotice));

    /// <summary>Gets the <c>AttachmentUnavailableNotice</c> text.</summary>
    public string AttachmentUnavailableNotice => this.Get(nameof(this.AttachmentUnavailableNotice));

    /// <summary>Gets the <c>AttachmentSaveFailedNotice</c> text.</summary>
    public string AttachmentSaveFailedNotice => this.Get(nameof(this.AttachmentSaveFailedNotice));

    /// <summary>Gets the <c>DeliveryFailureStorageFull</c> text.</summary>
    public string DeliveryFailureStorageFull => this.Get(nameof(this.DeliveryFailureStorageFull));

    /// <summary>Gets the <c>AttachmentOpenFailedNotice</c> text.</summary>
    public string AttachmentOpenFailedNotice => this.Get(nameof(this.AttachmentOpenFailedNotice));

    /// <summary>Gets the <c>AttachmentSavedNotice</c> text.</summary>
    public string AttachmentSavedNotice => this.Get(nameof(this.AttachmentSavedNotice));

    /// <summary>Gets the <c>AttachmentNeverOpenedNotice</c> text.</summary>
    public string AttachmentNeverOpenedNotice => this.Get(nameof(this.AttachmentNeverOpenedNotice));

    /// <summary>Gets the <c>AttachmentRevealFailedNotice</c> text.</summary>
    public string AttachmentRevealFailedNotice => this.Get(nameof(this.AttachmentRevealFailedNotice));

    /// <summary>Localized text shown when a new group has no picture because it could not be set.</summary>
    public string GroupAvatarNotSetNotice => this.Get(nameof(this.GroupAvatarNotSetNotice));

    /// <summary>Gets the notice for a group creation that got no answer.</summary>
    public string GroupMayExistNotice => this.Get(nameof(this.GroupMayExistNotice));

    /// <summary>Localized automation name or state: edit conversation info.</summary>
    public string EditRoomInfoButton => this.Get(nameof(this.EditRoomInfoButton));

    /// <summary>Localized automation name or state: delete item.</summary>
    public string DeleteItemButton => this.Get(nameof(this.DeleteItemButton));

    /// <summary>Localized automation name or state: remove.</summary>
    public string RemoveItemButton => this.Get(nameof(this.RemoveItemButton));

    /// <summary>Localized automation name or state: play video.</summary>
    public string PlayVideoButton => this.Get(nameof(this.PlayVideoButton));

    /// <summary>Localized automation name or state: search.</summary>
    public string SearchButtonName => this.Get(nameof(this.SearchButtonName));

    /// <summary>Localized automation name or state: edit profile.</summary>
    public string EditProfileButtonName => this.Get(nameof(this.EditProfileButtonName));

    /// <summary>Localized automation name or state: choose label color.</summary>
    public string LabelColorButton => this.Get(nameof(this.LabelColorButton));

    /// <summary>Localized automation name or state: expanded.</summary>
    public string SectionExpandedState => this.Get(nameof(this.SectionExpandedState));

    /// <summary>Localized automation name or state: collapsed.</summary>
    public string SectionCollapsedState => this.Get(nameof(this.SectionCollapsedState));

    /// <summary>Localized automation name: bold.</summary>
    public string FormatBoldButton => this.Get(nameof(this.FormatBoldButton));

    /// <summary>Localized automation name: italic.</summary>
    public string FormatItalicButton => this.Get(nameof(this.FormatItalicButton));

    /// <summary>Localized automation name: underline.</summary>
    public string FormatUnderlineButton => this.Get(nameof(this.FormatUnderlineButton));

    /// <summary>Localized automation name: strikethrough.</summary>
    public string FormatStrikethroughButton => this.Get(nameof(this.FormatStrikethroughButton));

    /// <summary>Localized automation name: heading.</summary>
    public string FormatHeadingButton => this.Get(nameof(this.FormatHeadingButton));

    /// <summary>Localized automation name: bulleted list.</summary>
    public string FormatBulletListButton => this.Get(nameof(this.FormatBulletListButton));

    /// <summary>Localized automation name: numbered list.</summary>
    public string FormatNumberedListButton => this.Get(nameof(this.FormatNumberedListButton));

    /// <summary>Localized automation name: code.</summary>
    public string FormatCodeButton => this.Get(nameof(this.FormatCodeButton));

    /// <summary>Localized automation name: clear formatting.</summary>
    public string FormatClearButton => this.Get(nameof(this.FormatClearButton));

    /// <summary>Localized automation name: screenshot options.</summary>
    public string ScreenshotOptionsButton => this.Get(nameof(this.ScreenshotOptionsButton));

    /// <summary>Localized automation name: go to pinned message.</summary>
    public string JumpToPinnedButton => this.Get(nameof(this.JumpToPinnedButton));

    /// <summary>Localized automation name or state: edit customer info.</summary>
    public string EditCustomerInfoButton => this.Get(nameof(this.EditCustomerInfoButton));

    /// <summary>Localized automation name or state: selected.</summary>
    public string SelectedState => this.Get(nameof(this.SelectedState));

    /// <summary>Localized automation name or state: not selected.</summary>
    public string NotSelectedState => this.Get(nameof(this.NotSelectedState));

    /// <summary>Localized automation name or state: red.</summary>
    public string LabelColorRed => this.Get(nameof(this.LabelColorRed));

    /// <summary>Localized automation name or state: purple.</summary>
    public string LabelColorPurple => this.Get(nameof(this.LabelColorPurple));

    /// <summary>Localized automation name or state: teal.</summary>
    public string LabelColorTeal => this.Get(nameof(this.LabelColorTeal));

    /// <summary>Localized automation name or state: blue.</summary>
    public string LabelColorBlue => this.Get(nameof(this.LabelColorBlue));

    /// <summary>Localized automation name or state: orange.</summary>
    public string LabelColorOrange => this.Get(nameof(this.LabelColorOrange));

    /// <summary>Localized automation name or state: green.</summary>
    public string LabelColorGreen => this.Get(nameof(this.LabelColorGreen));

    /// <summary>Localized automation name or state: pink.</summary>
    public string LabelColorPink => this.Get(nameof(this.LabelColorPink));

    /// <summary>Localized automation name or state: indigo.</summary>
    public string LabelColorIndigo => this.Get(nameof(this.LabelColorIndigo));

    /// <summary>Localized <c>MemberSearchLoading</c>.</summary>
    public string MemberSearchLoading => this.Get(nameof(this.MemberSearchLoading));

    /// <summary>Localized <c>MemberSearchNoMatches</c>.</summary>
    public string MemberSearchNoMatches => this.Get(nameof(this.MemberSearchNoMatches));

    /// <summary>Localized <c>MemberSearchFailed</c>.</summary>
    public string MemberSearchFailed => this.Get(nameof(this.MemberSearchFailed));

    /// <summary>Localized <c>MemberSearchRetry</c>.</summary>
    public string MemberSearchRetry => this.Get(nameof(this.MemberSearchRetry));

    /// <summary>Localized <c>MemberSearchPlaceholder</c>.</summary>
    public string MemberSearchPlaceholder => this.Get(nameof(this.MemberSearchPlaceholder));

    /// <summary>Localized <c>BrowseGroupsTooltip</c>.</summary>
    public string BrowseGroupsTooltip => this.Get(nameof(this.BrowseGroupsTooltip));

    /// <summary>Localized <c>BrowseGroupsTitle</c>.</summary>
    public string BrowseGroupsTitle => this.Get(nameof(this.BrowseGroupsTitle));

    /// <summary>Localized <c>BrowseGroupsSearchPlaceholder</c>.</summary>
    public string BrowseGroupsSearchPlaceholder => this.Get(nameof(this.BrowseGroupsSearchPlaceholder));

    /// <summary>Localized <c>BrowseGroupsLoading</c>.</summary>
    public string BrowseGroupsLoading => this.Get(nameof(this.BrowseGroupsLoading));

    /// <summary>Localized <c>BrowseGroupsEmpty</c>.</summary>
    public string BrowseGroupsEmpty => this.Get(nameof(this.BrowseGroupsEmpty));

    /// <summary>Localized <c>BrowseGroupsFailed</c>.</summary>
    public string BrowseGroupsFailed => this.Get(nameof(this.BrowseGroupsFailed));

    /// <summary>Localized <c>BrowseGroupsOpen</c>.</summary>
    public string BrowseGroupsOpen => this.Get(nameof(this.BrowseGroupsOpen));

    /// <summary>Localized <c>BrowseGroupsJoin</c>.</summary>
    public string BrowseGroupsJoin => this.Get(nameof(this.BrowseGroupsJoin));

    /// <summary>Localized <c>BrowseGroupsJoinRefused</c>.</summary>
    public string BrowseGroupsJoinRefused => this.Get(nameof(this.BrowseGroupsJoinRefused));

    /// <summary>Localized <c>PublicGroupChoice</c>.</summary>
    public string PublicGroupChoice => this.Get(nameof(this.PublicGroupChoice));

    /// <summary>Room event line of a reminder whose time came.</summary>
    public string SystemEventReminderDue => this.Get(nameof(this.SystemEventReminderDue));

    /// <summary>Room event line of a history cleared for everybody; {0} is who cleared it.</summary>
    public string SystemEventHistoryCleared => this.Get(nameof(this.SystemEventHistoryCleared));

    /// <summary>Title of the notification of a due reminder.</summary>
    public string ToastReminderDueTitle => this.Get(nameof(this.ToastReminderDueTitle));

    /// <summary>Date field of a reminder.</summary>
    public string BoardDueDateLabel => this.Get(nameof(this.BoardDueDateLabel));

    /// <summary>Time field of a reminder.</summary>
    public string BoardDueTimeLabel => this.Get(nameof(this.BoardDueTimeLabel));

    /// <summary>Refusal: a date or time field is empty.</summary>
    public string BoardReminderTimeRequired => this.Get(nameof(this.BoardReminderTimeRequired));

    /// <summary>Refusal: the local time falls in a clock change gap.</summary>
    public string BoardReminderTimeSkipped => this.Get(nameof(this.BoardReminderTimeSkipped));

    /// <summary>Refusal: the chosen time is not in the future.</summary>
    public string BoardReminderTimePast => this.Get(nameof(this.BoardReminderTimePast));

    /// <summary>Refusal: a board item needs a title.</summary>
    public string BoardTitleRequired => this.Get(nameof(this.BoardTitleRequired));

    /// <summary>Date and time of a reminder.</summary>
    public string BoardDueFormat => this.Get(nameof(this.BoardDueFormat));

    /// <summary>Room message about a new reminder: text, then date and time.</summary>
    public string BoardReminderPostFormat => this.Get(nameof(this.BoardReminderPostFormat));

    /// <summary>Mark of a reminder whose time has passed.</summary>
    public string BoardReminderPassed => this.Get(nameof(this.BoardReminderPassed));

    /// <summary>Button that edits a reminder.</summary>
    public string BoardEditItemButton => this.Get(nameof(this.BoardEditItemButton));

    /// <summary>Button that saves an edited board item.</summary>
    public string BoardSaveItemButton => this.Get(nameof(this.BoardSaveItemButton));

    /// <summary>Title of the screen that holds an account with a temporary password.</summary>
    public string RequiredPasswordTitle => this.Get(nameof(this.RequiredPasswordTitle));

    /// <summary>Explains why the account is held.</summary>
    public string RequiredPasswordBody => this.Get(nameof(this.RequiredPasswordBody));

    /// <summary>Label of the temporary password input.</summary>
    public string RequiredPasswordCurrentLabel => this.Get(nameof(this.RequiredPasswordCurrentLabel));

    /// <summary>The temporary password was entered as the new one.</summary>
    public string RequiredPasswordSameError => this.Get(nameof(this.RequiredPasswordSameError));

    /// <summary>Sign-out button of the temporary password screen.</summary>
    public string RequiredPasswordSignOut => this.Get(nameof(this.RequiredPasswordSignOut));

    /// <summary>Title of the signed-in devices card.</summary>
    public string SettingsDevicesHeader => this.Get(nameof(this.SettingsDevicesHeader));

    /// <summary>Says that signing a device out keeps what is stored there.</summary>
    public string SettingsDevicesKeepNote => this.Get(nameof(this.SettingsDevicesKeepNote));

    /// <summary>Badge of the device in hand.</summary>
    public string SettingsDeviceThis => this.Get(nameof(this.SettingsDeviceThis));

    /// <summary>Stands for a device that gave no name.</summary>
    public string SettingsDeviceUnnamed => this.Get(nameof(this.SettingsDeviceUnnamed));

    /// <summary>Button that signs one device out.</summary>
    public string SettingsDeviceSignOut => this.Get(nameof(this.SettingsDeviceSignOut));

    /// <summary>Question before one device is signed out.</summary>
    public string SettingsDeviceConfirm => this.Get(nameof(this.SettingsDeviceConfirm));

    /// <summary>A device could not be signed out.</summary>
    public string SettingsDeviceSignOutFailed => this.Get(nameof(this.SettingsDeviceSignOutFailed));

    /// <summary>Button that signs every other device out.</summary>
    public string SettingsDevicesSignOutOthers => this.Get(nameof(this.SettingsDevicesSignOutOthers));

    /// <summary>Question before every other device is signed out.</summary>
    public string SettingsDevicesConfirmOthers => this.Get(nameof(this.SettingsDevicesConfirmOthers));

    /// <summary>Shown while the devices are asked for.</summary>
    public string SettingsDevicesLoading => this.Get(nameof(this.SettingsDevicesLoading));

    /// <summary>The devices could not be asked for.</summary>
    public string SettingsDevicesLoadFailed => this.Get(nameof(this.SettingsDevicesLoadFailed));

    /// <summary>Asks for the devices again.</summary>
    public string SettingsDevicesRetry => this.Get(nameof(this.SettingsDevicesRetry));

    /// <summary>A photo of a message could not be loaded.</summary>
    public string PictureLoadFailed => this.Get(nameof(this.PictureLoadFailed));

    /// <summary>Said while a placeholder stands where rows are being loaded.</summary>
    public string Loading => this.Get(nameof(this.Loading));

    /// <summary>The list could not be loaded.</summary>
    public string ConversationListLoadFailed => this.Get(nameof(this.ConversationListLoadFailed));

    /// <summary>Asks for the list again.</summary>
    public string ConversationListRetry => this.Get(nameof(this.ConversationListRetry));

    /// <summary>A filter hides every conversation.</summary>
    public string ConversationListNothingMatches => this.Get(nameof(this.ConversationListNothingMatches));

    /// <summary>Takes the filter away.</summary>
    public string ConversationListClearFilter => this.Get(nameof(this.ConversationListClearFilter));

    /// <summary>The only conversations of the section are hidden ones.</summary>
    public string ConversationListAllHidden => this.Get(nameof(this.ConversationListAllHidden));

    /// <summary>Internal chat has no conversation.</summary>
    public string ConversationListNoChats => this.Get(nameof(this.ConversationListNoChats));

    /// <summary>Opens the new direct chat dialog.</summary>
    public string ConversationListStartChat => this.Get(nameof(this.ConversationListStartChat));

    /// <summary>Opens the public group list.</summary>
    public string ConversationListBrowseGroups => this.Get(nameof(this.ConversationListBrowseGroups));

    /// <summary>The customer inbox has no conversation.</summary>
    public string ConversationListNoCustomerMessages => this.Get(nameof(this.ConversationListNoCustomerMessages));

    /// <summary>The server has said that no channel account is connected.</summary>
    public string ConversationListNoChannelAccount => this.Get(nameof(this.ConversationListNoChannelAccount));

    /// <summary>Section header for application updates in general settings.</summary>
    public string SettingsUpdateSectionTitle => this.Get(nameof(this.SettingsUpdateSectionTitle));

    /// <summary>Format string displaying the current application version.</summary>
    public string SettingsUpdateCurrentVersionFormat => this.Get(nameof(this.SettingsUpdateCurrentVersionFormat));

    /// <summary>Button label to check for updates.</summary>
    public string SettingsUpdateCheckButton => this.Get(nameof(this.SettingsUpdateCheckButton));

    /// <summary>Status text while checking for updates.</summary>
    public string SettingsUpdateChecking => this.Get(nameof(this.SettingsUpdateChecking));

    /// <summary>Status text when no newer version is available.</summary>
    public string SettingsUpdateUpToDate => this.Get(nameof(this.SettingsUpdateUpToDate));

    /// <summary>Format string displaying an available update version.</summary>
    public string SettingsUpdateAvailableFormat => this.Get(nameof(this.SettingsUpdateAvailableFormat));

    /// <summary>Button label to download an available update.</summary>
    public string SettingsUpdateDownloadButton => this.Get(nameof(this.SettingsUpdateDownloadButton));

    /// <summary>Format string displaying download progress percentage.</summary>
    public string SettingsUpdateDownloadingFormat => this.Get(nameof(this.SettingsUpdateDownloadingFormat));

    /// <summary>Button label to install a downloaded update and restart.</summary>
    public string SettingsUpdateRestartButton => this.Get(nameof(this.SettingsUpdateRestartButton));

    /// <summary>Format string displaying an update failure reason.</summary>
    public string SettingsUpdateFailedFormat => this.Get(nameof(this.SettingsUpdateFailedFormat));

    /// <summary>Why an update failed when no setup program is left beside the app or where the MSI placed one.</summary>
    public string SettingsUpdateSetupMissing => this.Get(nameof(this.SettingsUpdateSetupMissing));

    /// <summary>Why no check answered where no reason is shown.</summary>
    public string SettingsUpdateCheckFailed => this.Get(nameof(this.SettingsUpdateCheckFailed));

    /// <summary>Format string for the shell update banner when a new version is available.</summary>
    public string UpdateBannerAvailableFormat => this.Get(nameof(this.UpdateBannerAvailableFormat));

    /// <summary>Shell update banner text when the update is mandatory.</summary>
    public string UpdateBannerMandatory => this.Get(nameof(this.UpdateBannerMandatory));

    /// <summary>Shell update banner text when a downloaded update is ready to install.</summary>
    public string UpdateBannerReady => this.Get(nameof(this.UpdateBannerReady));

    /// <summary>Format string for the banner of a phone: which version is out.</summary>
    public string UpdateBannerPhoneAvailableFormat => this.Get(nameof(this.UpdateBannerPhoneAvailableFormat));

    /// <summary>Format string for the banner of a phone that must be updated.</summary>
    public string UpdateBannerPhoneMandatoryFormat => this.Get(nameof(this.UpdateBannerPhoneMandatoryFormat));


    /// <summary>Localized <c>CustomerStartCare</c>.</summary>
    public string CustomerStartCare => this.Get(nameof(this.CustomerStartCare));

    /// <summary>Localized <c>CareSectionTitle</c>.</summary>
    public string CareSectionTitle => this.Get(nameof(this.CareSectionTitle));

    /// <summary>Localized <c>CareOpenDeal</c>.</summary>
    public string CareOpenDeal => this.Get(nameof(this.CareOpenDeal));

    /// <summary>Localized <c>CareAddTask</c>.</summary>
    public string CareAddTask => this.Get(nameof(this.CareAddTask));

    /// <summary>Localized <c>CareAddNeed</c>.</summary>
    public string CareAddNeed => this.Get(nameof(this.CareAddNeed));

    /// <summary>Localized <c>CareWon</c>.</summary>
    public string CareWon => this.Get(nameof(this.CareWon));

    /// <summary>Localized <c>CareLost</c>.</summary>
    public string CareLost => this.Get(nameof(this.CareLost));

    /// <summary>Localized <c>CareHistory</c>.</summary>
    public string CareHistory => this.Get(nameof(this.CareHistory));

    /// <summary>Localized <c>CareNeedLabel</c>.</summary>
    public string CareNeedLabel => this.Get(nameof(this.CareNeedLabel));

    /// <summary>Localized <c>CareOrderLabel</c>.</summary>
    public string CareOrderLabel => this.Get(nameof(this.CareOrderLabel));

    /// <summary>Localized <c>CareExpectedLabel</c>.</summary>
    public string CareExpectedLabel => this.Get(nameof(this.CareExpectedLabel));

    /// <summary>Localized <c>CareSave</c>.</summary>
    public string CareSave => this.Get(nameof(this.CareSave));

    /// <summary>Localized <c>CareCancel</c>.</summary>
    public string CareCancel => this.Get(nameof(this.CareCancel));

    /// <summary>Localized <c>CareConfirm</c>.</summary>
    public string CareConfirm => this.Get(nameof(this.CareConfirm));

    /// <summary>Localized <c>CareRetry</c>.</summary>
    public string CareRetry => this.Get(nameof(this.CareRetry));

    /// <summary>Localized <c>CareLoadFailed</c>.</summary>
    public string CareLoadFailed => this.Get(nameof(this.CareLoadFailed));

    /// <summary>Localized <c>CareTimeOwn</c>.</summary>
    public string CareTimeOwn => this.Get(nameof(this.CareTimeOwn));

    /// <summary>Localized <c>CareTaskDate</c>.</summary>
    public string CareTaskDate => this.Get(nameof(this.CareTaskDate));

    /// <summary>Localized <c>CareTaskTime</c>.</summary>
    public string CareTaskTime => this.Get(nameof(this.CareTaskTime));

    /// <summary>Localized <c>CareTaskNote</c>.</summary>
    public string CareTaskNote => this.Get(nameof(this.CareTaskNote));

    /// <summary>Localized <c>CareTaskFor</c>.</summary>
    public string CareTaskFor => this.Get(nameof(this.CareTaskFor));

    /// <summary>Localized <c>CareTaskSearch</c>.</summary>
    public string CareTaskSearch => this.Get(nameof(this.CareTaskSearch));

    /// <summary>Localized <c>CareTaskTitle</c>.</summary>
    public string CareTaskTitle => this.Get(nameof(this.CareTaskTitle));

    /// <summary>Localized <c>CareTaskKind</c>.</summary>
    public string CareTaskKind => this.Get(nameof(this.CareTaskKind));

    /// <summary>Localized <c>CareTaskDone</c>.</summary>
    public string CareTaskDone => this.Get(nameof(this.CareTaskDone));

    /// <summary>Localized <c>CareTaskNoNext</c>.</summary>
    public string CareTaskNoNext => this.Get(nameof(this.CareTaskNoNext));

    /// <summary>Localized <c>CareTaskDoneShort</c>.</summary>
    public string CareTaskDoneShort => this.Get(nameof(this.CareTaskDoneShort));

    /// <summary>Localized <c>CustomerCopyPhone</c>.</summary>
    public string CustomerCopyPhone => this.Get(nameof(this.CustomerCopyPhone));

    /// <summary>Localized <c>CareTaskDoneOffer</c>.</summary>
    public string CareTaskDoneOffer => this.Get(nameof(this.CareTaskDoneOffer));

    /// <summary>Localized <c>CareReplyWindowNotice</c>.</summary>
    public string CareReplyWindowNotice => this.Get(nameof(this.CareReplyWindowNotice));

    /// <summary>Localized <c>CareLostWhy</c>.</summary>
    public string CareLostWhy => this.Get(nameof(this.CareLostWhy));

    /// <summary>Localized <c>CareReopen</c>.</summary>
    public string CareReopen => this.Get(nameof(this.CareReopen));

    /// <summary>Localized <c>CareTaskForMe</c>.</summary>
    public string CareTaskForMe => this.Get(nameof(this.CareTaskForMe));

    /// <summary>Localized <c>InboxFilterClear</c>.</summary>
    public string InboxFilterClear => this.Get(nameof(this.InboxFilterClear));

    /// <summary>Localized <c>FilterSheetTitle</c>.</summary>
    public string FilterSheetTitle => this.Get(nameof(this.FilterSheetTitle));

    /// <summary>Localized <c>FilterSheetDone</c>.</summary>
    public string FilterSheetDone => this.Get(nameof(this.FilterSheetDone));

    /// <summary>Localized <c>ContactsFriendsNoneText</c>.</summary>
    public string ContactsFriendsNoneText => this.Get(nameof(this.ContactsFriendsNoneText));

    /// <summary>Localized <c>ContactsLoadFailed</c>.</summary>
    public string ContactsLoadFailed => this.Get(nameof(this.ContactsLoadFailed));

    /// <summary>Localized <c>ContactsGroupsNoneText</c>.</summary>
    public string ContactsGroupsNoneText => this.Get(nameof(this.ContactsGroupsNoneText));


    /// <summary>Localized <c>InboxPhoneTitle</c>.</summary>
    public string InboxPhoneTitle => this.Get(nameof(this.InboxPhoneTitle));

    /// <summary>Localized <c>InboxChargeTitle</c>.</summary>
    public string InboxChargeTitle => this.Get(nameof(this.InboxChargeTitle));

    /// <summary>Localized <c>InboxTagsTitle</c>.</summary>
    public string InboxTagsTitle => this.Get(nameof(this.InboxTagsTitle));

    /// <summary>Localized <c>InboxDatesTitle</c>.</summary>
    public string InboxDatesTitle => this.Get(nameof(this.InboxDatesTitle));

    /// <summary>Localized <c>InboxDatesFrom</c>.</summary>
    public string InboxDatesFrom => this.Get(nameof(this.InboxDatesFrom));

    /// <summary>Localized <c>InboxDatesTo</c>.</summary>
    public string InboxDatesTo => this.Get(nameof(this.InboxDatesTo));

    /// <summary>Localized <c>InboxNoAnswer</c>.</summary>
    public string InboxNoAnswer => this.Get(nameof(this.InboxNoAnswer));

    /// <summary>Localized <c>InboxRetry</c>.</summary>
    public string InboxRetry => this.Get(nameof(this.InboxRetry));

    /// <summary>Localized <c>CustomerChangePipeline</c>.</summary>
    public string CustomerChangePipeline => this.Get(nameof(this.CustomerChangePipeline));

    /// <summary>Localized <c>CustomerCloseConfirm</c>.</summary>
    public string CustomerCloseConfirm => this.Get(nameof(this.CustomerCloseConfirm));

    /// <summary>Localized <c>PipelineMine</c>.</summary>
    public string PipelineMine => this.Get(nameof(this.PipelineMine));

    /// <summary>Localized <c>PipelineNewName</c>.</summary>
    public string PipelineNewName => this.Get(nameof(this.PipelineNewName));

    /// <summary>Localized <c>PipelineAdd</c>.</summary>
    public string PipelineAdd => this.Get(nameof(this.PipelineAdd));

    /// <summary>Localized <c>PipelineName</c>.</summary>
    public string PipelineName => this.Get(nameof(this.PipelineName));

    /// <summary>Localized <c>PipelineRename</c>.</summary>
    public string PipelineRename => this.Get(nameof(this.PipelineRename));

    /// <summary>Localized <c>PipelineEdit</c>.</summary>
    public string PipelineEdit => this.Get(nameof(this.PipelineEdit));

    /// <summary>Localized <c>PipelineMoveUp</c>.</summary>
    public string PipelineMoveUp => this.Get(nameof(this.PipelineMoveUp));

    /// <summary>Localized <c>PipelineMoveDown</c>.</summary>
    public string PipelineMoveDown => this.Get(nameof(this.PipelineMoveDown));

    /// <summary>Localized <c>PipelineArchive</c>.</summary>
    public string PipelineArchive => this.Get(nameof(this.PipelineArchive));

    /// <summary>Localized <c>PipelineRestore</c>.</summary>
    public string PipelineRestore => this.Get(nameof(this.PipelineRestore));

    /// <summary>Localized <c>PipelineStepOpenState</c>.</summary>
    public string PipelineStepOpenState => this.Get(nameof(this.PipelineStepOpenState));

    /// <summary>Localized <c>PipelineArchived</c>.</summary>
    public string PipelineArchived => this.Get(nameof(this.PipelineArchived));

    /// <summary>Localized <c>PipelineSteps</c>.</summary>
    public string PipelineSteps => this.Get(nameof(this.PipelineSteps));

    /// <summary>Localized <c>PipelineNewStep</c>.</summary>
    public string PipelineNewStep => this.Get(nameof(this.PipelineNewStep));

    /// <summary>Localized <c>PipelineAddStep</c>.</summary>
    public string PipelineAddStep => this.Get(nameof(this.PipelineAddStep));

    /// <summary>Localized <c>PipelineStepName</c>.</summary>
    public string PipelineStepName => this.Get(nameof(this.PipelineStepName));

    /// <summary>Localized <c>PipelineColor</c>.</summary>
    public string PipelineColor => this.Get(nameof(this.PipelineColor));

    /// <summary>Localized <c>PipelineBack</c>.</summary>
    public string PipelineBack => this.Get(nameof(this.PipelineBack));

    /// <summary>Localized <c>PipelineTargetPipeline</c>.</summary>
    public string PipelineTargetPipeline => this.Get(nameof(this.PipelineTargetPipeline));

    /// <summary>Localized <c>PipelineTargetStep</c>.</summary>
    public string PipelineTargetStep => this.Get(nameof(this.PipelineTargetStep));

    /// <summary>Localized <c>PipelineConfirmArchive</c>.</summary>
    public string PipelineConfirmArchive => this.Get(nameof(this.PipelineConfirmArchive));

    /// <summary>Localized text for <c>QuickActionSearchShortLabel</c>.</summary>
    public string QuickActionSearchShortLabel => this.Get(nameof(this.QuickActionSearchShortLabel));

    /// <summary>Localized text for <c>QuickActionProfileShortLabel</c>.</summary>
    public string QuickActionProfileShortLabel => this.Get(nameof(this.QuickActionProfileShortLabel));

    /// <summary>Localized text for <c>QuickActionMuteShortLabel</c>.</summary>
    public string QuickActionMuteShortLabel => this.Get(nameof(this.QuickActionMuteShortLabel));

    /// <summary>Localized text for <c>QuickActionUnmuteShortLabel</c>.</summary>
    public string QuickActionUnmuteShortLabel => this.Get(nameof(this.QuickActionUnmuteShortLabel));

    /// <summary>Localized text for <c>QuickActionPinShortLabel</c>.</summary>
    public string QuickActionPinShortLabel => this.Get(nameof(this.QuickActionPinShortLabel));

    /// <summary>Localized text for <c>QuickActionUnpinShortLabel</c>.</summary>
    public string QuickActionUnpinShortLabel => this.Get(nameof(this.QuickActionUnpinShortLabel));

    /// <summary>Localized text for <c>QuickActionAddShortLabel</c>.</summary>
    public string QuickActionAddShortLabel => this.Get(nameof(this.QuickActionAddShortLabel));

    /// <summary>Localized text for <c>QuickActionManageShortLabel</c>.</summary>
    public string QuickActionManageShortLabel => this.Get(nameof(this.QuickActionManageShortLabel));

    /// <summary>Localized text for <c>QuickActionCreateGroupShortLabel</c>.</summary>
    public string QuickActionCreateGroupShortLabel => this.Get(nameof(this.QuickActionCreateGroupShortLabel));

    /// <summary>Localized text for <c>AssigneeRemoveConfirmButton</c>.</summary>
    public string AssigneeRemoveConfirmButton => this.Get(nameof(this.AssigneeRemoveConfirmButton));

    /// <summary>Localized mode of the composer: the text goes to the customer.</summary>
    public string ReplyModeCustomer => this.Get(nameof(this.ReplyModeCustomer));

    /// <summary>Localized screen-reader state of the chosen composer mode.</summary>
    public string ReplyModeSelected => this.Get(nameof(this.ReplyModeSelected));

    /// <summary>Localized mark of a customer who is not a friend of the channel account.</summary>
    public string CustomerStrangerPill => this.Get(nameof(this.CustomerStrangerPill));
}
