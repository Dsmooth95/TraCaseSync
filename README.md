# TraCaseSync

A portfolio project that models migrating cases from a legacy CRM (called Logics) into Dynamics 365 / Dataverse and keeping them in sync.

**This is a practice model. It is not anyone's real design.**

- The legacy system is a **MOCK**: JSON files of invented records and an in-process case detail API.
- Dataverse is a **MOCK**: an in-process handler, shaped like part of the Web API, that stores rows in SQLite. No network calls are made to it.
- Authentication is a **stand-in** for Microsoft Entra ID. The case and migration endpoints take a shared `X-Api-Key` and trust whatever role the caller puts in `X-User-Role`. A real system would validate an Entra ID JWT and take the role from its claims.

## Run

Requires the .NET 8 SDK. Run from the repository root.

```powershell
dotnet build
dotnet test
dotnet run --project TraCaseSync.Cli -- reset
dotnet run --project TraCaseSync.Cli -- migrate
dotnet run --project TraCaseSync.Cli -- reconcile <batchId>
dotnet run --project TraCaseSync.Cli -- failed
```

`migrate` prints the batch ID. `reconcile` also writes `reports/reconciliation_<batchId>.json`.

To make the MOCK Dataverse throttle or fail some CLI calls, set `MOCK_429_RATE` and `MOCK_503_RATE` to a fraction:

```powershell
$env:MOCK_429_RATE = "0.1"; $env:MOCK_503_RATE = "0.05"
```

## Run the API

Requires Azure Functions Core Tools v4 and Azurite (`npm install -g azurite`). Copy `local.settings.example.json` to `local.settings.json` in `TraCaseSync.Functions`, set `WebhookSecret` and `ApiKey` to your own random values, then:

Start Azurite in one terminal. The flag is needed when the Azure SDK is newer than Azurite:

```powershell
azurite --silent --skipApiVersionCheck --location "$env:LOCALAPPDATA\TraCaseSync\azurite"
```

Then start the API in another:

```powershell
cd TraCaseSync.Functions
func start
```

The API keeps its database and reports in `%LOCALAPPDATA%\TraCaseSync`, separate from the CLI's `tracase.db`.

| Route (under `/api/v1`) | Headers | Purpose |
|---|---|---|
| `POST /webhooks/case-updates` | `X-Webhook-Timestamp`, `X-Webhook-Signature`, `Idempotency-Key` | Sync one case from Logics |
| `POST /migrations` | `X-Api-Key`, `X-User-Role` | Queue a migration, return 202 and the batch ID |
| `GET /migrations/{batchId}` | `X-Api-Key`, `X-User-Role` | Batch counts |
| `GET /migrations/{batchId}/reconciliation` | `X-Api-Key`, `X-User-Role` | Reconciliation report |
| `GET /cases/{idOrLegacyId}` | `X-Api-Key`, `X-User-Role` | Merged case view |
| `POST /cases/{id}/activities` | `X-Api-Key`, `X-User-Role` | Log a Call or Note |
| `POST /cases/{id}/assign` | `X-Api-Key`, `X-User-Role: Manager` | Assign, with `expectedVersion` |

`X-Webhook-Timestamp` is Unix seconds, no more than 5 minutes old. `X-Webhook-Signature` is the hex HMAC-SHA256 of `<timestamp>.<raw body>`.

## Asynchronous processing

`POST /migrations` queues one message per 20 records, holding only the batch ID, record positions and correlation ID. `MigrationWorker` processes each message and skips records that already have a result. A batch with failures publishes a notification, which `NotificationWorker` hands to a MOCK notifier. A message that fails 5 times moves to `migration-batches-poison`.

The queue is behind `ICaseEventPublisher`, implemented with Azure Storage Queues. Swapping to Azure Service Bus is planned and not implemented.

See [RUNBOOK.md](RUNBOOK.md) for operations.

## System of record

Dataverse holds a thin record. Richer case detail stays in Logics. `LogicsCaseId` ties them together. The same table is in `SystemOfRecordPolicy`.

| Data | Owner |
|---|---|
| Status, AssignedAgentId, Activities, audit events, permissions | Dataverse |
| TaxYearsOwed, IrsCaseType, LegacyBalance, LastContactDate | Logics |
| ClientFullName, TaxDebtAmount | Logics until cutover, Dataverse after (`CutoverComplete`) |

Migration and the webhook follow the table: Status and AssignedAgentId are set from Logics only when a case is created, and after cutover existing cases are not rewritten. Reconciliation compares only the fields Logics owns.

## Architecture

```mermaid
flowchart LR
    caller[API caller] --> functions[Functions + middleware]
    cli[Cli] --> services
    functions --> services[Core services]
    json[(legacy_cases.json)] --> source[MockLogicsSource - MOCK] --> services
    services --> dv[MockDataverseClient + retry, breaker, timeout]
    services --> lg[MockLogicsCaseClient + retry, breaker, timeout]
    dv --> handler[MockDataverseHandler - MOCK Web API] --> db[(SQLite)]
    lg --> logics[MockLogicsHandler - MOCK detail API]
    services --> store[Batches, audit, idempotency keys] --> db
    services --> queue[[Azure Storage Queues - Azurite]] --> functions
    functions --> notifier[MockNotifier - MOCK]
    services --> report[(reports/*.json)]
```

| Project | Contents |
|---|---|
| TraCaseSync.Core | Models, interfaces, mapper, application services |
| TraCaseSync.Infrastructure | EF Core, mocks, resilience policies |
| TraCaseSync.Cli | Command line entry point |
| TraCaseSync.Functions | HTTP functions and middleware |
| TraCaseSync.Tests | xUnit tests |

See [KNOWN_GAPS.md](KNOWN_GAPS.md) for limitations.
