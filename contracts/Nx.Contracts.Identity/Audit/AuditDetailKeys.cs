// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Audit;

/// <summary>
/// The names of the keys in the JSON detail of an audit entry. Stored rows keep them, so a text here never changes.
/// </summary>
public static class AuditDetailKeys
{
    /// <summary><c>slug</c>.</summary>
    public const string Slug = "slug";

    /// <summary><c>priority</c>.</summary>
    public const string Priority = "priority";

    /// <summary><c>permissions</c>.</summary>
    public const string Permissions = "permissions";

    /// <summary><c>inherits</c>.</summary>
    public const string Inherits = "inherits";

    /// <summary><c>roles</c>.</summary>
    public const string Roles = "roles";

    /// <summary><c>fields</c>.</summary>
    public const string Fields = "fields";

    /// <summary><c>via</c>.</summary>
    public const string Via = "via";

    /// <summary><c>count</c>.</summary>
    public const string Count = "count";

    /// <summary><c>filters</c>.</summary>
    public const string Filters = "filters";

    /// <summary><c>state</c>.</summary>
    public const string State = "state";

    /// <summary><c>reason</c>.</summary>
    public const string Reason = "reason";

    /// <summary><c>before</c>.</summary>
    public const string Before = "before";

    /// <summary><c>after</c>.</summary>
    public const string After = "after";

    /// <summary><c>minPasswordLength</c>.</summary>
    public const string MinPasswordLength = "minPasswordLength";

    /// <summary><c>sessionIdleDays</c>.</summary>
    public const string SessionIdleDays = "sessionIdleDays";

    /// <summary><c>sessionMaxDays</c>.</summary>
    public const string SessionMaxDays = "sessionMaxDays";

    /// <summary><c>maxDevices</c>.</summary>
    public const string MaxDevices = "maxDevices";

    /// <summary><c>failure</c>.</summary>
    public const string Failure = "failure";

    /// <summary><c>lockoutSeconds</c>.</summary>
    public const string LockoutSeconds = "lockoutSeconds";

    /// <summary><c>kind</c>.</summary>
    public const string Kind = "kind";

    /// <summary><c>added</c>.</summary>
    public const string Added = "added";

    /// <summary><c>removed</c>.</summary>
    public const string Removed = "removed";

    /// <summary><c>roomAdded</c>.</summary>
    public const string RoomAdded = "roomAdded";

    /// <summary><c>roomRemoved</c>.</summary>
    public const string RoomRemoved = "roomRemoved";

    /// <summary><c>owner</c>.</summary>
    public const string Owner = "owner";

    /// <summary><c>closed</c>.</summary>
    public const string Closed = "closed";

    /// <summary><c>afterRoomId</c>.</summary>
    public const string AfterRoomId = "afterRoomId";

    /// <summary><c>beforeSeq</c>.</summary>
    public const string BeforeSeq = "beforeSeq";

    /// <summary><c>limit</c>.</summary>
    public const string Limit = "limit";

    /// <summary><c>fromSeq</c>.</summary>
    public const string FromSeq = "fromSeq";

    /// <summary><c>toSeq</c>.</summary>
    public const string ToSeq = "toSeq";

    /// <summary><c>survivorId</c>.</summary>
    public const string SurvivorId = "survivorId";

    /// <summary><c>mergedIds</c>.</summary>
    public const string MergedIds = "mergedIds";

    /// <summary><c>conversationCount</c>.</summary>
    public const string ConversationCount = "conversationCount";

    /// <summary><c>channelKind</c>.</summary>
    public const string ChannelKind = "channelKind";

    /// <summary><c>warningVersion</c>.</summary>
    public const string WarningVersion = "warningVersion";

    /// <summary><c>channelAccountId</c>.</summary>
    public const string ChannelAccountId = "channelAccountId";

    /// <summary><c>proxyId</c>.</summary>
    public const string ProxyId = "proxyId";

    /// <summary><c>requestId</c>.</summary>
    public const string RequestId = "requestId";

    /// <summary><c>conversationId</c>.</summary>
    public const string ConversationId = "conversationId";

    /// <summary><c>messageId</c>.</summary>
    public const string MessageId = "messageId";

    /// <summary><c>pollAct</c>.</summary>
    public const string PollAct = "pollAct";

    /// <summary><c>pollLimit</c>.</summary>
    public const string PollLimit = "pollLimit";

    /// <summary><c>refusal</c>.</summary>
    public const string Refusal = "refusal";

    /// <summary><c>row</c>.</summary>
    public const string Row = "row";

    /// <summary><c>change</c>.</summary>
    public const string Change = "change";

    /// <summary><c>reminder</c>.</summary>
    public const string Reminder = "reminder";

    /// <summary><c>hiddenUntil</c>.</summary>
    public const string HiddenUntil = "hiddenUntil";

    /// <summary><c>value</c>.</summary>
    public const string Value = "value";

    /// <summary><c>leavingDate</c>.</summary>
    public const string LeavingDate = "leavingDate";

    /// <summary><c>termMonths</c>.</summary>
    public const string TermMonths = "termMonths";

    /// <summary><c>fileId</c>.</summary>
    public const string FileId = "fileId";

    /// <summary><c>fileKind</c>.</summary>
    public const string FileKind = "fileKind";

    /// <summary><c>filesContract</c>.</summary>
    public const string FilesContract = "filesContract";

    /// <summary><c>filesIdCardFront</c>.</summary>
    public const string FilesIdCardFront = "filesIdCardFront";

    /// <summary><c>filesIdCardBack</c>.</summary>
    public const string FilesIdCardBack = "filesIdCardBack";

    /// <summary><c>filesDegree</c>.</summary>
    public const string FilesDegree = "filesDegree";

    /// <summary><c>filesCv</c>.</summary>
    public const string FilesCv = "filesCv";

    /// <summary><c>filesDecision</c>.</summary>
    public const string FilesDecision = "filesDecision";

    /// <summary><c>filesHealthCertificate</c>.</summary>
    public const string FilesHealthCertificate = "filesHealthCertificate";

    /// <summary><c>filesOther</c>.</summary>
    public const string FilesOther = "filesOther";

    /// <summary><c>storageLimitBytes</c>.</summary>
    public const string StorageLimitBytes = "storageLimitBytes";

    /// <summary><c>sort</c>.</summary>
    public const string Sort = "sort";

    /// <summary><c>placeKind</c>.</summary>
    public const string PlaceKind = "placeKind";

    /// <summary><c>mediaKind</c>.</summary>
    public const string MediaKind = "mediaKind";

    /// <summary><c>senderId</c>.</summary>
    public const string SenderId = "senderId";

    /// <summary><c>roomId</c>.</summary>
    public const string RoomId = "roomId";

    /// <summary><c>contactId</c>.</summary>
    public const string ContactId = "contactId";

    /// <summary><c>fromUnixMs</c>.</summary>
    public const string FromUnixMs = "fromUnixMs";

    /// <summary><c>toUnixMs</c>.</summary>
    public const string ToUnixMs = "toUnixMs";

    /// <summary><c>minSizeBytes</c>.</summary>
    public const string MinSizeBytes = "minSizeBytes";

    /// <summary><c>fromDirect</c>.</summary>
    public const string FromDirect = "fromDirect";

    /// <summary><c>objectId</c>.</summary>
    public const string ObjectId = "objectId";

    /// <summary><c>objectIds</c>.</summary>
    public const string ObjectIds = "objectIds";

    /// <summary><c>refusedCount</c>.</summary>
    public const string RefusedCount = "refusedCount";

    /// <summary><c>sizeBytes</c>.</summary>
    public const string SizeBytes = "sizeBytes";

    /// <summary><c>fileLimit</c>.</summary>
    public const string FileLimit = "fileLimit";
}
