# 598: group chats do not use up an agent's share of customers

**Type:** fix (server, routing)
**Scope:** the load that automatic assignment reads for each agent.
**Depends on:** nothing open.
**Declared paths:**
- `server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs`
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Server.TestDoubles/`
- `docs/execution/598-groups-do-not-count-in-the-load.md`

## Findings

1. `RoutingSql.GetLoads` counts every conversation of an agent that waits for a reply. Assignment, the queue, the escalation and the care figures all look at single customers only; this statement alone has no filter on the kind.
2. A group waits after any message of any of its members. An agent who answers once in a group nobody holds becomes its assignee by that answer.
3. So an agent who looks after a few busy Zalo groups reaches the cap `max_unreplied_per_agent` and gets no new customer, and in the mode "least loaded" is passed over even without a cap. The figures of the team show nobody waiting for them.

## Decided

- The load counts single customers only, with the constant the neighbouring statements use. An agent without any still appears with 0.
- The availability page of the portal shows the same number and changes with it.

## Definition of done

- [ ] On PostgreSQL: an agent with three waiting groups and one waiting customer has a load of 1; an agent with groups only has 0 and is in the list.
- [ ] Through the assignment: with a cap of 1 an agent with waiting groups gets the next customer; "least loaded" picks them over an agent with one waiting customer.
- [ ] The in-memory double follows the same rule. Taking the filter out, and moving it to where agents without a row disappear, each fails a test.
- [ ] The plan of the statement is not worse; say how you looked.

## Constraints

- `AGENTS.md` D7, D9, D14. Skills `omnichannel`, `postgres-and-tenancy`, `testing`. No migration.

## Verification

`tests/server/Nx.Application.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `server/Nx.Host`.

## Out of scope

- Whether answering in a group should assign it.
