# Known gaps

This is a practice model and is not production-ready.

## Mocks
- Dataverse is mocked. No real Dataverse behavior is modeled beyond alternate-key upsert and 429s, plus injected 503s and a few request checks.
- There is no real Logics export format. The JSON file and its status codes are invented.
- SQLite is not production. It stands in for the target and for the migration bookkeeping, in one database file.
- Header roles are not real authentication. The API key is shared, and the role header is trusted as sent.

## Consistency
- No transactional guarantees across systems. The upsert, audit event and record results are separate writes, so a crash can leave a written case with no audit event or an unfinished batch.
- A retry after a timeout can repeat a write that already succeeded. This can raise Version twice or report Updated instead of Created.
- The target check and the upsert are separate calls. A change made between them can be overwritten; no ETag or If-Match is sent.
- Concurrent migration runs are not supported.

## Sync rules
- The conflict rule can't detect edits made in the new CRM after migration. It compares source timestamps only, so before cutover a later source change overwrites name and amount edits.
- Change detection uses the stored ContentHash. A direct target edit is not repaired by migration; reconciliation reports it as a mismatch.
- LastModified is excluded from the content hash, so the stored source timestamp can go stale.
- Deletions in the source are not propagated.
- Reconciliation reads the source as it is now, not as it was when the batch ran.

## Data handling
- Client names and amounts are stored unencrypted in SQLite.
- The case number is treated as an ID and logged. A source row with personal data typed into that field would have it stored and possibly logged.
- All commas are stripped from amounts, so badly grouped values such as "1,2,3" are accepted.

## Scale
- The whole source is read into memory, and records are written one at a time.
- Reconciliation lists the whole target in one call, with no paging.

## Ownership
- Status and AssignedAgentId are copied from Logics only when a case is created. Later Logics changes to them are ignored, and no endpoint changes Status.
- With CutoverComplete true, sync only creates cases, and reconciliation checks presence but no field values.
- The CLI always runs with CutoverComplete false.
- The MOCK Logics detail is a fixed file. The webhook does not change it, so before cutover the case view can show an older name or amount than Dataverse holds.

## API
- The migration endpoints accept any role.
- Activities record the caller's role, not a user identity. No endpoint lists them.
- No rate limiting, and no request size limit beyond the host defaults.
- Idempotency keys are never expired. A crash mid-request leaves a key answering 409 until it is removed by hand.
- The idempotency record, case write and audit event are separate writes.
- A retried assignment that had already succeeded returns 409.
- A read running at the same moment as an update can cache the old record for up to 60 seconds.
- The in-memory cache is per instance. The CLI and other instances do not evict it.

## Queue processing
- No transactional outbox: a write can succeed while its queue message fails. If publishing stops partway, the batch never finishes.
- Records that fail because the target is unavailable are recorded as failed. The queue does not retry them.
- The source must not change between queueing and processing, or the messages are poisoned.
- A poisoned message leaves its batch unfinished. Nothing alerts on the poison queues.
- Queue delivery is at least once. A notification can be sent twice, and two workers on the same message at once could write a case twice.
- The notifier is a MOCK that only logs.
- The CLI runs migrations inline, with no queue and no notifications.
