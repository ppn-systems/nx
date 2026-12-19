# Isolation and permission tests

## Why

Nx's top risk is that one organization sees another's data. Each organization lives on one node, but a SaaS node hosts many organizations in one PostgreSQL database.
TBD: database-per-organization vs a shared schema with `organization_id`. These rules assume the shared schema. If it becomes database-per-organization, keep the tests anyway, because they also catch connection-routing bugs.

## Layer 1 — static guard: SQL catalog scan

- All SQL lives in `const string` fields of static `*Sql` classes in `Nx.Infrastructure` (rule from `csharp-aot`).
- A unit test enumerates those constants **through the compiled assembly at test time**. Reflection is fine in tests.
  Each statement must satisfy one of the following:
  - it references `organization_id` in a predicate, or in the column list of an `INSERT`, or
  - it is on an allowlist (`TenantScopeAllowlist`) whose entry carries a written reason (e.g. the `organizations` table itself, the migration history).
- Strip SQL comments (`--` and `/* */`) before matching, so that a comment cannot satisfy the guard.
- The allowlist can only shrink without review. Adding an entry triggers a security review (`review-gates`).

## Layer 2 — behavioral cross-organization test per repository method

Template (integration, real PG):

```csharp
[Fact]
public async Task GetMessage_IdFromOtherOrganization_ReturnsNull()
{
    await using TestOrganizationPair organizations = await this.Fixture.SeedTwoOrganizationsAsync();
    MessageId foreign = await organizations.B.PostMessageAsync("hello");

    MessageRow? row = await this.Repository.GetMessageAsync(organizations.A.OrganizationId, foreign, CancellationToken.None);

    Assert.Null(row);
}
```

Required variants per aggregate: get-by-id, list/page, search, count/unread, update, delete/recall, and any join that crosses tables
(e.g. a reaction on a message whose channel belongs to organization B). For mutations, assert **both** the refusal and that B's row is unchanged.

## Layer 3 — handler/permission tests (in-process Nalix)

The minimum set for every handler:

1. A member with the required role succeeds.
2. A member without the role is denied, with a typed error code and no data.
3. A user from another organization is denied for every id parameter swapped to organization B's ids.
4. A deactivated or removed member is denied, including on an already-open connection after deactivation (session revocation).

Where relevant, add these cases:
- Private channel: a non-member cannot read, search, or see pins or thread replies.
- Oversee mode: reads succeed, writes are denied, and an audit row is written.
- `@all`: restricted roles cannot use it, if a policy exists. TBD: the `@all` permission policy.
- Omnichannel: an agent sees only conversations assigned to them or to their team, per policy. TBD: the visibility policy for unassigned queues.

## Fan-out isolation

Connect two clients in organization A and one client in organization B to the same in-process server. Send in A.
Assert that B receives **nothing** within a bounded wait, using a short timeout plus a positive control: a later message that B *should* get arrives first-in-order.
Do not use a bare sleep.
