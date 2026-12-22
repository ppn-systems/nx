// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat.Contacts;

namespace Nx.Socket.Chat;

/// <summary>
/// Real-time notification that contacts, friend requests, group invitations, or privacy changed.
/// </summary>
public sealed record ContactsChangedPush(ContactsChangeKind ChangeKind, Guid SubjectId);
