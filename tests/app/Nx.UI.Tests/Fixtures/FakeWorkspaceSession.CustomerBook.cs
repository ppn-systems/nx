// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    private FakeWorkspaceCustomerBook? _customerBook;

    /// <inheritdoc />
    public ICustomerBook? CustomerBook => _customerBook ??= new FakeWorkspaceCustomerBook(
        _time, _meId, [.. _rooms.Values.Where(static r => r.ExternalChannel is not null).OrderBy(static r => r.RoomId).Select(static r => r.ExternalChannel!.Value)]);

    // Made-up customers; none of the numbers belongs to anyone.
    private sealed class FakeWorkspaceCustomerBook : ICustomerBook
    {
        private const int PageSize = 50;

        private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-00000000c001");
        private static readonly Guid s_messenger = Guid.Parse("01930000-0000-7000-8000-00000000c002");

        private static readonly string[] s_names =
        [
            "Lan Anh", "Tuấn Kiệt", "Cô Thu Hà", "Anh Minh Đức", "Chị Bích Ngọc", "Đặng Quốc Huy", "Phạm Thảo Nhi", "Võ Gia Bảo",
            "Hoàng Yến", "Trần Đức Long", "Lê Mỹ Duyên", "Nguyễn Hải Đăng", "Bùi Thanh Tâm", "Đỗ Khánh Linh", "Ngô Tiến Phát",
            "Dương Ngọc Mai", "Lý Hoàng Phúc", "Vũ Thùy Trang", "Đinh Công Sơn", "Mai Phương Thảo", "Trịnh Văn Khoa",
            "Phan Bảo Châu", "Cao Nhật Minh", "Hồ Diễm Quỳnh", "Lâm Chí Kiên", "Tạ Hồng Nhung", "Đoàn Anh Thư", "Chu Quang Vinh",
            "Kiều Tuyết Mai", "Lương Gia Hân",
        ];

        private readonly TimeProvider _time;
        private readonly List<Customer> _customers = [];
        private event Action<Guid, string, string>? ContactChanged;

        // The channels are those of the seeded conversations.
        public FakeWorkspaceCustomerBook(TimeProvider time, Guid me, IReadOnlyList<ChannelKind> channels)
        {
            _time = time;
            DateTimeOffset now = time.GetUtcNow();
            Guid colleague = Guid.Parse("01930000-0000-7000-8000-000000000105");
            for (int i = 0; i < s_names.Length; i++)
            {
                // The first two are the ones with a conversation in the inbox.
                Guid contactId = i < 2
                    ? Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-00000000900{i + 1}"))
                    : Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-0000000091{i + 20:D2}"));
                bool written = i < 2 || (i % 4) != 3;
                int bought = (i % 5) == 0 ? 3 : (i % 3) == 0 ? 1 : 0;
                _customers.Add(new Customer
                {
                    Added = now.AddDays(-7 * i),
                    Phone = (i % 7) == 6 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"0900000{100 + i}"),
                    Account = !written ? Guid.Empty : (i % 2) == 0 ? s_zalo : s_messenger,
                    Details = new CustomerDetails(1, (i % 3) == 0 ? (byte)(1 + (i % 27)) : (byte)0, (i % 3) == 0 ? (byte)(1 + (i % 12)) : (byte)0,
                        (i % 6) == 0 ? (short)(1980 + i) : (short)0, (i % 4) == 0 ? string.Create(CultureInfo.InvariantCulture, $"khach{i}@example.com") : string.Empty,
                        (i % 2) == 0 ? MemberGender.Female : MemberGender.Male),
                    Row = new CustomerBookRow
                    {
                        ContactId = contactId,
                        Name = s_names[i],
                        StageId = (i % 4) == 2 ? Guid.Empty : Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-00000000a00{1 + (i % 3)}")),
                        TagIds = (i % 3) == 0 ? [Guid.Parse("01930000-0000-7000-8000-000000009101")]
                            : (i % 5) == 1 ? [Guid.Parse("01930000-0000-7000-8000-000000009102"), Guid.Parse("01930000-0000-7000-8000-000000009103")] : [],
                        AssigneeIds = (i % 6) == 5 ? [] : [(i % 2) == 0 ? me : colleague],
                        TimesBought = bought,
                        LastPurchaseAtUtc = bought > 0 ? now.AddDays((-3 * i) - 2) : null,
                        LastMessageAtUtc = written ? now.AddHours((-5 * i) - 1) : null,
                        Channels = !written || channels.Count == 0 ? [] : [channels[i % channels.Count]],
                        ConversationId = i < 2 ? Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-00000000200{i + 1}")) : Guid.Empty,
                    },
                });
            }
        }

        public IReadOnlyList<CustomerChannelAccount> ChannelAccounts { get; } =
            [new(s_zalo, "Zalo bán hàng"), new(s_messenger, "Trang bán hàng")];

        public Task<CustomerBookPage> LoadPageAsync(CustomerBookRequest request, CustomerBookKey? after, CancellationToken ct = default)
        {
            string digits = new([.. request.Text.Where(char.IsAsciiDigit)]);
            string folded = VietnameseTextFolder.Fold(request.Text);
            IEnumerable<Customer> found = _customers.Where(c =>
                (folded.Length == 0 || VietnameseTextFolder.Fold(c.Row.Name).Contains(folded, StringComparison.Ordinal)
                    || (digits.Length > 2 && c.Phone.Contains(digits, StringComparison.Ordinal)))
                && (request.StageId == Guid.Empty || c.Row.StageId == request.StageId)
                && (request.TagIds.Count == 0 || c.Row.TagIds.Any(request.TagIds.Contains))
                && (request.AssigneeMemberId == Guid.Empty || c.Row.AssigneeIds.Contains(request.AssigneeMemberId))
                && (!request.Unassigned || c.Row.AssigneeIds.Count == 0)
                && request.Phone switch
                {
                    InboxPhoneFilter.WithPhone => c.Phone.Length > 0,
                    InboxPhoneFilter.WithoutPhone => c.Phone.Length == 0,
                    InboxPhoneFilter.Any or _ => true,
                }
                && (request.ChannelAccountIds.Count == 0 || request.ChannelAccountIds.Contains(c.Account))
                && request.Bought switch
                {
                    CustomerBoughtFilter.Bought => c.Row.TimesBought > 0,
                    CustomerBoughtFilter.NotBought => c.Row.TimesBought == 0,
                    CustomerBoughtFilter.Any or _ => true,
                }
                && (request.AddedFromUnixMs == 0 || c.Added.ToUnixTimeMilliseconds() >= request.AddedFromUnixMs)
                && (request.AddedToUnixMs == 0 || c.Added.ToUnixTimeMilliseconds() < request.AddedToUnixMs));
            IOrderedEnumerable<Customer> ordered = request.Order switch
            {
                CustomerBookOrder.Name => Order(found, static c => VietnameseTextFolder.Fold(c.Row.Name), request.Ascending),
                CustomerBookOrder.TimesBought => Order(found, static c => c.Row.TimesBought, request.Ascending),
                CustomerBookOrder.LastPurchase => Order(found, static c => c.Row.LastPurchaseAtUtc ?? DateTimeOffset.MinValue, request.Ascending),
                CustomerBookOrder.Added => Order(found, static c => c.Added, request.Ascending),
                CustomerBookOrder.LastMessage or _ => Order(found, static c => c.Row.LastMessageAtUtc ?? DateTimeOffset.MinValue, ascending: false),
            };
            List<Customer> all = [.. ordered.ThenBy(static c => c.Row.ContactId)];
            int start = after is null ? 0 : (int)after.Position;
            List<CustomerBookRow> page = [.. all.Skip(start).Take(PageSize)
                .Select(static c => c.Row with { MaskedPhone = c.Phone.Length > 3 ? "•••" + c.Phone[^3..] : string.Empty })];
            int next = start + page.Count;
            return Task.FromResult(new CustomerBookPage(
                OpStatus.Ok, page, next < all.Count ? new CustomerBookKey(page[^1].ContactId, next) : null, after is null ? all.Count : 0));
        }

        public Task<CustomerAdded> AddAsync(NewCustomer customer, CancellationToken ct = default)
        {
            if (customer.Phone.Length > 0 && _customers.Find(c => c.Phone == customer.Phone) is { } holder)
            {
                return Task.FromResult(new CustomerAdded(OpStatus.Conflict, holder.Row.ContactId));
            }

            Guid contactId = Guid.CreateVersion7();
            _customers.Add(new Customer
            {
                Added = _time.GetUtcNow(),
                Phone = customer.Phone,
                Details = new CustomerDetails(1, customer.BirthDay, customer.BirthMonth, customer.BirthYear, customer.Email, customer.Gender),
                Row = new CustomerBookRow { ContactId = contactId, Name = customer.Name },
            });
            return Task.FromResult(new CustomerAdded(OpStatus.Ok, contactId));
        }

        public Task<CustomerDetailsAnswer> LoadDetailsAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(this.Find(contactId) is { } held
                ? new CustomerDetailsAnswer(OpStatus.Ok, held.Details)
                : new CustomerDetailsAnswer(OpStatus.NotFound, null));

        public Task<CustomerDetailsAnswer> SaveDetailsAsync(Guid contactId, CustomerDetails details, CancellationToken ct = default)
        {
            if (this.Find(contactId) is not { } held)
            {
                return Task.FromResult(new CustomerDetailsAnswer(OpStatus.NotFound, null));
            }

            if (details.Version != held.Details.Version)
            {
                return Task.FromResult(new CustomerDetailsAnswer(OpStatus.Stale, held.Details));
            }

            held.Details = details with { Version = details.Version + 1 };
            this.ContactChanged?.Invoke(contactId, held.Row.Name, held.Phone);
            return Task.FromResult(new CustomerDetailsAnswer(OpStatus.Ok, held.Details));
        }

        public Task<CustomerContact> LoadContactAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(this.Find(contactId) is { } held
                ? new CustomerContact(OpStatus.Ok, held.Row.Name, held.Phone)
                : new CustomerContact(OpStatus.NotFound, string.Empty, string.Empty));

        public IDisposable SubscribeContactChanged(Action<Guid, string, string> onChanged)
        {
            this.ContactChanged += onChanged;
            return new Unsubscriber(() => this.ContactChanged -= onChanged);
        }

        private static IOrderedEnumerable<Customer> Order<T>(IEnumerable<Customer> customers, Func<Customer, T> by, bool ascending)
            => ascending ? customers.OrderBy(by) : customers.OrderByDescending(by);

        private Customer? Find(Guid contactId) => _customers.Find(c => c.Row.ContactId == contactId);

        private sealed class Customer
        {
            public required CustomerBookRow Row { get; init; }

            public required DateTimeOffset Added { get; init; }

            public required string Phone { get; init; }

            public Guid Account { get; init; }

            public required CustomerDetails Details { get; set; }
        }

        private sealed class Unsubscriber(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }
}
