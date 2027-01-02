// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using Nx.Application.Identity.Sessions;
using Nx.Application.Omnichannel.Contacts;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Tags;
using Nx.Application.Push;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.People.C2S;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords.C2S;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.Contracts.Storage.C2S;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Omnichannel.Tags;
using Nx.Domain.Storage;
using Xunit;

namespace Nx.Application.Tests.Wire;

/// <summary>
/// Contracts must not reference <c>Nx.Domain</c>, so wire bounds duplicate the service limits; this test ties them.
/// A wire bound below a service limit would reject valid requests as <c>MALFORMED_PACKET</c>; one far above it would defeat the bound.
/// </summary>
public sealed class C2SBoundsDomainTieTests
{
    public static TheoryData<string, int, int, bool> Rows()
    {
        TheoryData<string, int, int, bool> rows = [];

        // Arrays and untrimmed values: wire == service.
        rows.Add("AddRoomMembers.MemberIds", AddRoomMembers.MaxMemberIds, ChatDomainPolicy.MaxMemberIdsPerRequest, false);
        rows.Add("CreateChannel.InitialMemberIds", CreateChannel.MaxInitialMemberIds, ChatDomainPolicy.MaxMemberIdsPerRequest, false);
        rows.Add("EditMessage.Body(bytes)", EditMessage.MaxBodyUtf8Bytes, ChatDomainPolicy.MaxMessageBodyUtf8Bytes, false);
        rows.Add("SendMessage.Body(bytes)", SendMessage.MaxBodyUtf8Bytes, ChatDomainPolicy.MaxMessageBodyUtf8Bytes, false);
        rows.Add("SendMessage.MentionIds", SendMessage.MaxMentionIds, ChatDomainPolicy.MaxMentionsPerMessage, false);
        rows.Add("SetRoomConversationLabels.LabelIds", SetRoomConversationLabels.MaxLabelIds, ChatDomainPolicy.MaxLabelsPerMember, false);
        rows.Add("UpsertConversationLabel.RoomIds", UpsertConversationLabel.MaxRoomIds, ChatDomainPolicy.MaxRoomsPerLabel, false);
        rows.Add("SetReaction.Emoji", SetReaction.MaxEmoji, 16, false); // ReactionEmoji.TryNormalize rejects Length > 16 (contracts, literal).
        rows.Add("AuthenticateSession.SessionToken", AuthenticateSession.MaxSessionToken, Private(typeof(SessionToken), "MaxTokenLength"), false);
        rows.Add("ChangeOwnPassword.CurrentPassword", ChangeOwnPassword.MaxCurrentPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("ChangeOwnPassword.NewPassword", ChangeOwnPassword.MaxNewPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("ProvisionMember.InitialPassword", ProvisionMember.MaxInitialPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("ProvisionMember.RoleGrants", ProvisionMember.MaxRoleGrants, RoleAuthorizationPolicy.MaxRolesPerMember, false);
        rows.Add("SetMemberRoles.RoleGrants", SetMemberRoles.MaxRoleGrants, RoleAuthorizationPolicy.MaxRolesPerMember, false);
        rows.Add("SetMemberRoles.BaseGrants", SetMemberRoles.MaxBaseGrants, RoleAuthorizationPolicy.MaxRolesPerMember, false);
        rows.Add("RegisterPushDevice.Token", RegisterPushDevice.MaxToken, Private(typeof(PushDeviceService), "MaxTokenLength"), false);
        rows.Add("RegisterPushDevice.AppId", RegisterPushDevice.MaxAppId, Private(typeof(PushDeviceService), "MaxAppIdLength"), false);
        rows.Add("ResetMemberPassword.NewPassword", ResetMemberPassword.MaxNewPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("SetOrganizationUnitMembers.AddMemberIds", SetOrganizationUnitMembers.MaxAddMemberIds, OrganizationUnitRules.MaxAssignedMembers, false);
        rows.Add("SetOrganizationUnitMembers.RemoveMemberIds", SetOrganizationUnitMembers.MaxRemoveMemberIds, OrganizationUnitRules.MaxAssignedMembers, false);
        rows.Add("SignInWithPassword.OrganizationSlug", SignInWithPassword.MaxOrganizationSlug, IdentityValidationPolicy.MaxSlugLength, false);
        rows.Add("SignInWithPassword.Email", SignInWithPassword.MaxEmail, IdentityValidationPolicy.MaxEmailLength, false);
        rows.Add("SignInWithPassword.Password", SignInWithPassword.MaxPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("UpsertOrganizationRole.Permissions", UpsertOrganizationRole.MaxPermissions, RoleAuthorizationPolicy.MaxCustomRolePermissions, false);
        rows.Add("UpsertOrganizationRole.Inherits", UpsertOrganizationRole.MaxInherits, RoleAuthorizationPolicy.MaxCustomRoleInherits, false);
        rows.Add("BulkTagConversations.ConversationIds", BulkTagConversations.MaxConversationIds, TagService.MaxBulkConversations, false);
        rows.Add("BulkTagConversations.AddTagIds", BulkTagConversations.MaxAddTagIds, TagService.MaxBulkTags, false);
        rows.Add("BulkTagConversations.RemoveTagIds", BulkTagConversations.MaxRemoveTagIds, TagService.MaxBulkTags, false);
        rows.Add("FindChannelFriendByPhone.Phone", FindChannelFriendByPhone.MaxPhone, ChannelFriendRequestPolicy.MaxPhoneInputChars, false);
        rows.Add("ConnectAccessTokenAccount.ExternalAccountId", ConnectAccessTokenAccount.MaxExternalAccountId, AccessTokenCredentials.MaxExternalAccountIdLength, false);
        rows.Add("ConnectAccessTokenAccount.AccessToken", ConnectAccessTokenAccount.MaxAccessToken, AccessTokenCredentials.MaxTokenLength, false);
        rows.Add("MergeContacts.SourceContactIds", MergeContacts.MaxSourceContactIds, ContactService.MaxMergeSources, false);
        rows.Add("SetConversationAssignees.AssigneeMemberIds", SetConversationAssignees.MaxAssigneeMemberIds, Private(typeof(ConversationAssignmentService), "MaxAssignees"), false);
        rows.Add("SetConversationTags.TagIds", SetConversationTags.MaxTagIds, TagService.MaxTagsPerConversation, false);
        rows.Add("RoutingSettingsWire.Agents", RoutingSettingsWire.MaxAgents, RoutingSettingsRules.MaxAgents, false);
        rows.Add("QuickReplyWire.Body", QuickReplyWire.MaxBody, QuickReplyRules.BodyMaxLength, false);
        rows.Add("QuickReplyWire.AttachmentObjectIds", QuickReplyWire.MaxAttachmentObjectIds, QuickReplyRules.MaxAttachments, false);
        rows.Add("RequestObjectUploadTicket.ContentType", RequestObjectUploadTicket.MaxContentType, StorageDomainPolicy.MaxContentTypeLength, false);
        rows.Add("SetOrganizationName.Name", SetOrganizationName.MaxName, OrganizationNamePolicy.MaxLength, true);

        // Trimmed text: wire == service + TextSlack.
        rows.Add("CreateChannel.Name", CreateChannel.MaxName, ChatDomainPolicy.MaxRoomNameLength, true);
        rows.Add("CreateChannel.Topic", CreateChannel.MaxTopic, ChatDomainPolicy.MaxRoomTopicLength, true);
        rows.Add("SearchRoomMessages.Query", SearchRoomMessages.MaxQuery, ChatDomainPolicy.MaxSearchQueryLength, true);
        rows.Add("SendFriendRequest.Greeting", SendFriendRequest.MaxGreeting, FriendshipPolicy.MaxGreetingLength, true);
        rows.Add("UpdateRoomProfile.Name", UpdateRoomProfile.MaxName, ChatDomainPolicy.MaxRoomNameLength, true);
        rows.Add("UpdateRoomProfile.Topic", UpdateRoomProfile.MaxTopic, ChatDomainPolicy.MaxRoomTopicLength, true);
        rows.Add("UpsertConversationLabel.Name", UpsertConversationLabel.MaxName, ChatDomainPolicy.MaxLabelNameLength, true);
        rows.Add("UpsertRoomBoardItem.Title", UpsertRoomBoardItem.MaxTitle, ChatDomainPolicy.MaxBoardTitleLength, true);
        rows.Add("UpsertRoomBoardItem.Content", UpsertRoomBoardItem.MaxContent, ChatDomainPolicy.MaxBoardContentLength, true);
        rows.Add("CreateDataSubjectRequest.Confirmation", CreateDataSubjectRequest.MaxConfirmation, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("CreateDataSubjectRequest.TargetProviderUserId", CreateDataSubjectRequest.MaxTargetProviderUserId, GroupSenderPolicy.MaxProviderUserIdLength, true);
        rows.Add("DeleteOrganizationRole.Slug", DeleteOrganizationRole.MaxSlug, IdentityValidationPolicy.MaxSlugLength, true);
        rows.Add("RoleGrantWire.Slug", RoleGrantWire.MaxSlug, IdentityValidationPolicy.MaxSlugLength, true);
        rows.Add("ProvisionMember.Email", ProvisionMember.MaxEmail, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("ProvisionMember.DisplayName", ProvisionMember.MaxDisplayName, IdentityValidationPolicy.MaxDisplayNameLength, true);
        rows.Add("SignInWithPassword.DeviceName", SignInWithPassword.MaxDeviceName, IdentityValidationPolicy.MaxDeviceNameLength, true);
        rows.Add("UpdateMemberByAdmin.DisplayName", UpdateMemberByAdmin.MaxDisplayName, IdentityValidationPolicy.MaxDisplayNameLength, true);
        rows.Add("UpdateMemberByAdmin.Email", UpdateMemberByAdmin.MaxEmail, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("UpdateOwnProfile.DisplayName", UpdateOwnProfile.MaxDisplayName, IdentityValidationPolicy.MaxDisplayNameLength, true);
        rows.Add("UpdateOwnProfile.BioDescription", UpdateOwnProfile.MaxBioDescription, IdentityValidationPolicy.MaxBioDescriptionLength, true);
        rows.Add("UpdateOwnProfile.PhoneNumber", UpdateOwnProfile.MaxPhoneNumber, IdentityValidationPolicy.MaxPhoneNumberLength, true);
        rows.Add("UpsertOrganizationUnit.Name", UpsertOrganizationUnit.MaxName, ChatDomainPolicy.MaxRoomNameLength, true);
        rows.Add("UpsertOrganizationRole.Slug", UpsertOrganizationRole.MaxSlug, IdentityValidationPolicy.MaxSlugLength, true);
        rows.Add("UpsertOrganizationRole.DisplayName", UpsertOrganizationRole.MaxDisplayName, IdentityValidationPolicy.MaxDisplayNameLength, true);
        rows.Add("AddInternalNote.Body", AddInternalNote.MaxBody, OutboundMessageRules.MaxBodyLength, true);
        rows.Add("SendChannelMessage.Body", SendChannelMessage.MaxBody, OutboundMessageRules.MaxBodyLength, true);
        rows.Add("ConnectAccessTokenAccount.DisplayName", ConnectAccessTokenAccount.MaxDisplayName, AccessTokenCredentials.MaxDisplayNameLength, true);
        rows.Add("SendChannelFriendRequest.Greeting", SendChannelFriendRequest.MaxGreeting, ChannelFriendRequestPolicy.MaxGreetingChars, true);
        rows.Add("UpdateContact.DisplayName", UpdateContact.MaxDisplayName, ContactService.MaxDisplayNameLength, true);
        rows.Add("UpdateContact.Phone", UpdateContact.MaxPhone, IdentityValidationPolicy.MaxPhoneNumberLength, true);
        rows.Add("UpsertTag.Name", UpsertTag.MaxName, TagRules.NameMaxLength, true);
        rows.Add("QuickReplyWire.Shortcut", QuickReplyWire.MaxShortcut, QuickReplyRules.ShortcutMaxLength, true);
        rows.Add("QuickReplyWire.Title", QuickReplyWire.MaxTitle, QuickReplyService.TitleMaxLength, true);
        rows.Add("RequestObjectUploadTicket.OriginalFileName", RequestObjectUploadTicket.MaxOriginalFileName, StorageDomainPolicy.MaxFileNameLength, true);
        rows.Add("ChangeStaffFile.Name", ChangeStaffFile.MaxName, StaffFileLimits.MaxName, true);
        rows.Add("CompleteStaffFileUpload.Name", CompleteStaffFileUpload.MaxName, StaffFileLimits.MaxName, true);
        rows.Add("RequestStaffFileUpload.ContentType", RequestStaffFileUpload.MaxContentType, StorageDomainPolicy.MaxContentTypeLength, false);
        rows.Add("CreateStaffRecord.Name", CreateStaffRecord.MaxName, StaffRecordPolicy.MaxName, true);
        rows.Add("CreateStaffRecord.Email", CreateStaffRecord.MaxEmail, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("SaveStaffPersonal.Email", SaveStaffPersonal.MaxEmail, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("ListPeople.Search", ListPeople.MaxSearch, StaffRecordPolicy.MaxText, true);
        rows.Add("GiveSignIn.Email", GiveSignIn.MaxEmail, IdentityValidationPolicy.MaxEmailLength, true);
        rows.Add("GiveSignIn.DisplayName", GiveSignIn.MaxDisplayName, IdentityValidationPolicy.MaxDisplayNameLength, true);
        rows.Add("GiveSignIn.Password", GiveSignIn.MaxPassword, IdentityValidationPolicy.MaxPasswordLength, false);
        rows.Add("GiveSignIn.RoleGrants", GiveSignIn.MaxRoleGrants, RoleAuthorizationPolicy.MaxRolesPerMember, false);
        rows.Add("SaveStaffContract.Number", SaveStaffContract.MaxNumber, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffEventEntry.Text", SaveStaffEventEntry.MaxText, StaffRecordPolicy.MaxLongText, true);
        rows.Add("SaveStaffLeaving.Reason", SaveStaffLeaving.MaxReason, StaffRecordPolicy.MaxLongText, true);
        rows.Add("SaveStaffPapers.IdNumber", SaveStaffPapers.MaxIdNumber, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffPapers.IssuePlace", SaveStaffPapers.MaxIssuePlace, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPay.PayGrade", SaveStaffPay.MaxPayGrade, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPayInsurance.TaxCode", SaveStaffPayInsurance.MaxTaxCode, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffPayInsurance.Bank", SaveStaffPayInsurance.MaxBank, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPayInsurance.AccountNumber", SaveStaffPayInsurance.MaxAccountNumber, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffPersonal.Name", SaveStaffPersonal.MaxName, StaffRecordPolicy.MaxName, true);
        rows.Add("SaveStaffPersonal.Nationality", SaveStaffPersonal.MaxNationality, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPersonal.Residence", SaveStaffPersonal.MaxResidence, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPersonal.Phone", SaveStaffPersonal.MaxPhone, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffPersonal.EmergencyName", SaveStaffPersonal.MaxEmergencyName, StaffRecordPolicy.MaxName, true);
        rows.Add("SaveStaffPersonal.EmergencyRelation", SaveStaffPersonal.MaxEmergencyRelation, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffPersonal.EmergencyPhone", SaveStaffPersonal.MaxEmergencyPhone, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffWork.EmployeeCode", SaveStaffWork.MaxEmployeeCode, StaffRecordPolicy.MaxCode, true);
        rows.Add("SaveStaffWork.Position", SaveStaffWork.MaxPosition, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffWork.Department", SaveStaffWork.MaxDepartment, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffWork.Qualification", SaveStaffWork.MaxQualification, StaffRecordPolicy.MaxText, true);
        rows.Add("SaveStaffWork.SkillGrade", SaveStaffWork.MaxSkillGrade, StaffRecordPolicy.MaxText, true);

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void WireBound_AtLeastServiceLimit_AndAtMostServiceLimitPlusSlack(string field, int wire, int service, bool trimmed)
    {
        Assert.True(wire >= service, $"{field}: wire bound {wire} is below the service limit {service}.");
        int expected = trimmed ? service + WireBounds.TextSlack : service;
        Assert.True(wire == expected, $"{field}: wire bound {wire} must equal {expected} (trimmed={trimmed}).");
    }

    [Fact]
    public void FixedProductBounds_AreAtLeastTheirRealMaximum()
    {
        Assert.True(WireHello.MaxBuild >= 32);
        Assert.True(RegisterPushDevice.MaxLocale >= "vi-VN".Length);
        Assert.True(UpsertOrganizationRole.MaxPermissionsItemLength >= 34, "longest catalogued permission is 34 characters");
        Assert.True(UpsertOrganizationRole.MaxInheritsItemLength >= IdentityValidationPolicy.MaxSlugLength);
    }

    private static int Private(Type owner, string name)
    {
        FieldInfo? field = owner.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(field);
        return (int)field.GetRawConstantValue()!;
    }
}
