// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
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
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _resources.GetString(key, this.ActiveCulture) ?? key;
    }

    /// <summary>Formats a localized template string by <paramref name="key"/> from <c>Strings.resx</c>.</summary>
    public string Format(string key, params object?[] args)
        => string.Format(this.ActiveCulture, this.Get(key), args);

    /// <summary>Returns localized text for the active locale when no dynamic resource key is used.</summary>
    public string Pick(string vi, string en) => _locale == AppLocale.Vietnamese ? vi : en;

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

    /// <summary>Localized SSO divider label.</summary>
    public string OrDividerLabel => this.Get(nameof(this.OrDividerLabel));

    /// <summary>Localized Google button label.</summary>
    public string GoogleButtonLabel => this.Get(nameof(this.GoogleButtonLabel));

    /// <summary>Localized Entra button label.</summary>
    public string EntraButtonLabel => this.Get(nameof(this.EntraButtonLabel));

    /// <summary>Localized pre-provisioned account notice.</summary>
    public string PreProvisionedNotice => this.Get(nameof(this.PreProvisionedNotice));

    /// <summary>Localized showcase button label.</summary>
    public string ShowcaseButtonLabel => this.Get(nameof(this.ShowcaseButtonLabel));

    /// <summary>Localized SSH TOFU modal title.</summary>
    public string TofuModalTitle => this.Get(nameof(this.TofuModalTitle));

    /// <summary>Localized SSH TOFU endpoint label.</summary>
    public string TofuEndpointLabel => this.Get(nameof(this.TofuEndpointLabel));

    /// <summary>Localized SSH TOFU fingerprint label.</summary>
    public string TofuFingerprintLabel => this.Get(nameof(this.TofuFingerprintLabel));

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
}
