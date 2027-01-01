# Known gaps

This is a practice model and is not production-ready.

## Mocks
- Dataverse is mocked. No real Dataverse behavior is modeled beyond alternate-key upsert and 429s, plus injected 503s and a few request checks.
- There is no real Logics export format. The JSON file and its status codes are invented.
- SQLite stands in for the target and for the migration bookkeeping, in one database file.
- There is no real authentication or authorization.

## Consistency
- No transactional guarantees across systems. The upsert, audit event and record results are separate writes, so a crash can leave a written case with no audit event or an unfinished batch.
- A retry after a timeout can repeat a write that already succeeded. This can raise Version twice or report Updated instead of Created.
- The target check and the upsert are separate calls. A change made between them can be overwritten; no ETag or If-Match is sent.
- Concurrent migration runs are not supported.

## Sync rules
- The conflict rule compares source timestamps only. An edit made directly in the target does not move SourceLastModifiedUtc, so a later source change overwrites it.
- Change detection uses the stored ContentHash. A direct target edit is not repaired by migration; reconciliation reports it as a mismatch.
- ContentHash excludes LastModified, so a timestamp-only change leaves the target's SourceLastModifiedUtc as it was.
- Deletions in the source are not propagated.
- Reconciliation reads the source as it is now, not as it was when the batch ran.

## Data handling
- Client names and amounts are stored unencrypted in SQLite.
- The case number is treated as an ID and logged. A source row with personal data typed into that field would have it stored and possibly logged.
- All commas are stripped from amounts, so badly grouped values such as "1,2,3" are accepted.

## Scale
- The whole source is read into memory, and records are written one at a time.
- Reconciliation lists the whole target in one call, with no paging.
