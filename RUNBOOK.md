# Runbook

Local practice setup: Functions host, Azurite and SQLite. Commands are PowerShell.

The API database is `%LOCALAPPDATA%\TraCaseSync\tracase.db`. The CLI uses `tracase.db` in the folder it is run from.

## Follow one batch by correlation ID

Every API response has an `X-Correlation-Id` header. To choose your own, send that header with `POST /migrations`.

1. `GET /api/v1/migrations/{batchId}` shows counts. `finishedUtc` stays null until every record has a result.
2. In the `func start` output, search for the correlation ID (`Processing batch ...`) and for the batch ID (failed records).
3. Query the database. This needs Python:

```powershell
$env:CORRELATION_ID = "paste-the-id-here"
@'
import os, sqlite3
db = sqlite3.connect(os.environ["LOCALAPPDATA"] + r"\TraCaseSync\tracase.db")
cid = os.environ["CORRELATION_ID"]
for batch_id, total, done, failed in db.execute(
        "select BatchId, Total, FinishedUtc, Failed from ImportBatches where CorrelationId = ?", (cid,)):
    print("batch", batch_id, "total", total, "finished", done, "failed", failed)
    for row in db.execute(
            "select CaseNumber, Outcome, Reason from ImportRecordResults where BatchId = ? and Reason is not null", (batch_id,)):
        print("  ", row)
for row in db.execute("select OccurredUtc, Actor, Action, Metadata from AuditEvents where CorrelationId = ?", (cid,)):
    print(row)
'@ | python -
```

`Outcome` is stored as a number: 0 Created, 1 Updated, 2 Unchanged, 3 Skipped, 4 Failed.

## Inspect and replay poison messages

A message that fails 5 times moves to `migration-batches-poison` (or `batch-notifications-poison`). Malformed messages go there at once.

To see them, install Azure Storage Explorer (`winget install --id Microsoft.Azure.StorageExplorer`), then open **Emulator & Attached > Storage Accounts > Emulator (default ports) > Queues**.

1. Find the cause first. Search the `func start` output for the batch ID or `Malformed`.
2. Fix the cause. Replaying without a fix only poisons the message again.
3. To replay, copy the message text, add a message with that text to the original queue with Base64 encoding turned on, then remove it from the poison queue.

Replaying a batch message is safe: records that already have a result are skipped.

Do not replay these; delete them instead:
- Malformed messages.
- `Source changed since batch ... was queued`. The positions no longer match. Start a new migration.
- `Batch ... not found`. The database was reset after the message was queued.

## Re-run a migration safely

1. Wait for the current batch to finish, or confirm its messages are in the poison queue. Do not run two at once.
2. `POST /api/v1/migrations` (or `dotnet run --project TraCaseSync.Cli -- migrate`).

A new run does not duplicate cases. Unchanged cases are not written. `Status` and `AssignedAgentId` are never overwritten. Before cutover, name and amount edits made in the target are overwritten if the legacy record changed with an equal or newer timestamp.

A re-run does not retry only the failures. It processes every record again.

## Rotate the webhook secret with no downtime

Two secrets are accepted while `WebhookSecretPrevious` is set.

1. Set `WebhookSecretPrevious` to the current secret and `WebhookSecret` to the new one. Apply the settings.
2. Change the sender to sign with the new secret.
3. Confirm webhooks succeed, then clear `WebhookSecretPrevious` and apply again.

Settings are read at startup. Locally, restarting `func start` interrupts requests briefly. A hosted setup needs a rolling restart or slot swap to avoid that.

If the old secret has leaked, skip the overlap: set only the new secret. Requests signed with the old one get 401.

## The Dataverse mock returns many 429s

1. Check the configured rates. The CLI reads `MOCK_429_RATE` and `MOCK_503_RATE`. The API has no setting for them and injects no faults.
2. Look for retry warnings in the output. The client retries up to 5 times and honors `Retry-After`.
3. Check failed records. `target error (HTTP 429)` means retries ran out. `processing error (BrokenCircuitException)` means the circuit breaker opened.
4. Stop starting new runs until the throttling ends, then re-run the migration. These records are not retried by the queue.

Against a real Dataverse, also check service protection limits and reduce concurrency. `batchSize` in `host.json` is already 1.

## Reconciliation fails

Read `reasons` in the report, then:

| Reason | Check |
|---|---|
| batch did not finish | Messages still queued or poisoned |
| batch processed N records but source has M | The source changed, or the batch is unfinished. Run a new migration |
| record(s) missing in target | Failed records with `target error` or `processing error`, or a deleted row. Re-run the migration |
| record(s) in target but not in source | Cases created by the webhook but absent from the export, or removed from the source. Deletions are not propagated |
| field mismatch(es) | A direct edit in the target. Migration does not repair it while the legacy record is unchanged. Correct the record in Logics with a newer `LastModified`, then migrate |

Reconciliation reads the source as it is now, so reconcile soon after a run.
