# 581: chat search finds numbers, addresses and accented words with digits

**Type:** fix (search)
**Scope:** full-text search of internal messages: how a body is indexed and how a query is built. One migration.
**Depends on:** nothing open.
**Declared paths:**
- `server/Nx.Infrastructure/Migrations/Scripts/0051_message_search_text.sql`
- `server/Nx.Infrastructure/Persistence/Chat/MessageSearchSql.cs`, and the store that binds its parameters if they change
- `tests/server/Nx.Application.Tests/` (`ChatSearchStoreIntegrationTests.cs`, `PostgresChatStoreIntegrationTests.cs`, the test files pinned to the migration set, `Snapshots/schema-catalog.txt`), `tests/server/Nx.Server.TestDoubles/`
- `docs/execution/581-search-finds-numbers-and-addresses.md`

## Findings

1. Both statements in `MessageSearchSql.cs` drop every non-alphanumeric character from each word of the query and match the rest as a prefix. The index (`0001_baseline.sql:320`, `to_tsvector('nx_vi', coalesce(body, ''))`) uses the default parser, which keeps or splits the same text differently. Reproduced on PostgreSQL 16 with the real migrations; none of these is found, although the body holds exactly what is searched: `0912-345-678`, `1.500.000`, `24/12`, `1.2.3` in `v1.2.3`, `an.nguyen@example.test`, `covid-19` in `COVID-19`, `e-mail`. Neither does `0912345678` find `0912.345.678`, nor `0912 345 678` find `0912345678`.
2. `nx_vi` maps only the word token types to `unaccent` (`0001_baseline.sql:16-24`). A word that mixes letters and digits is indexed with its accents: `tầng3`, `họp2`, `Lớp10Đ` are not found by `tang3`, `hop2`, `lop10d`. A file name, host or address in a body is one lexeme, so a part of it is not found. D11 makes unaccented search a first-class requirement.
3. `ix_message_fts` serves no query of the application. `message` has forced row-level security and the match operator is not leakproof, so the runtime role `nx_app` cannot use the index ahead of the policy; measured on the real schema with 400,000 rows. Every insert still pays for it.

## Decided

- The body is folded before it is parsed: `nx_unaccent`, then every run of characters that are neither letters nor digits becomes one space. A second vector is appended in which separators between two digits (space, dot, comma, hyphen, slash) are removed, so that written forms of one number meet.
- The query goes through the same folding (one SQL function for the shared part, `IMMUTABLE`, `PARALLEL SAFE`, so that the two sides cannot drift apart). The parts of one word typed by the member must follow each other (`<->`); the words are joined with `&`; the last part of each word keeps its prefix match. A query that is a number written with separators or spaces also matches the joined form.
- Only letters and digits ever reach `to_tsquery`. A query without any answers no rows and throws nothing.
- `search_tsv` is dropped and added again as a generated column; `ix_message_fts` is dropped and not created again (finding 3). Rewriting the table is accepted: there is no released installation with a large history. Say in the migration's comment that it rewrites `message`.
- What is found today is still found: accented query on accented text, unaccented on accented, prefix, several words in any order.
- Search stays full-text. No `LIKE` over bodies.

## Tasks

1. The migration, the shared folding and both statements.
2. The in-memory double of the search follows the same rule as far as its users need it.
3. Update the comment above the statements.

## Definition of done

- [ ] Store tests on PostgreSQL through both statements (one room, all rooms): every pair in findings 1 and 2, both directions of accents (`tầng3` finds `tầng3`, `tang3` finds `tầng3`), a part of a file name and of an address, and the cases that work today.
- [ ] A word whose parts lie apart in the body is not found by the joined form (`covid-19` does not match "covid … 19" with other words between).
- [ ] Characters with a meaning in a tsquery (`& | ! ( ) : * ' \ <`) and a query of punctuation or emoji only do not throw.
- [ ] The migration runs on a database that already holds messages, and they are found afterwards.
- [ ] The filters (sender, time), paging, hidden, recalled and deleted-room cases still pass.
- [ ] Each rule above fails a test when it is taken out. List the breaks you tried.

## Constraints

- `AGENTS.md` D7, D9, D11. Skills `postgres-and-tenancy`, `chat-rules`, `testing`. Never edit a recorded script.
- Use invented numbers and `example.test` addresses in tests.

## Verification

`tests/server/Nx.Application.Tests` and `tests/architecture/Nx.Architecture.Tests`. A PostgreSQL is needed for the store tests; if there is no Docker, use a local throwaway PostgreSQL as earlier executors did and say what you ran.

## Out of scope

- Search of customer messages, its unused columns and indexes; the plan of the all-rooms search; highlighting in the client.
