# TraCaseSync

A portfolio project that models migrating cases from a legacy CRM (called Logics) into Dynamics 365 / Dataverse and keeping them in sync.

**This is a practice model. It is not anyone's real design.**

- The legacy system is a **MOCK**: a JSON file of invented records.
- Dataverse is a **MOCK**: an in-process handler, shaped like part of the Web API, that stores rows in SQLite. No network calls are made.
- Authentication is a **stand-in** for Microsoft Entra ID. The current stage has no hosted endpoints and does no authentication at all.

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

To make the MOCK Dataverse throttle or fail some calls, set `MOCK_429_RATE` and `MOCK_503_RATE` to a fraction:

```powershell
$env:MOCK_429_RATE = "0.1"; $env:MOCK_503_RATE = "0.05"
```

## Architecture

```mermaid
flowchart LR
    json[(legacy_cases.json)] --> source[MockLogicsSource - MOCK]
    cli[Cli] --> migration[MigrationService]
    cli --> reconciliation[ReconciliationService]
    source --> migration
    source --> reconciliation
    migration --> client[MockDataverseClient + retry, breaker, timeout]
    reconciliation --> client
    client --> handler[MockDataverseHandler - MOCK Web API]
    handler --> db[(SQLite tracase.db)]
    migration --> store[Batches, results, failures, audit]
    store --> db
    reconciliation --> report[(reports/*.json)]
```

| Project | Contents |
|---|---|
| TraCaseSync.Core | Models, interfaces, mapper, migration and reconciliation services |
| TraCaseSync.Infrastructure | EF Core, mock source, mock Dataverse, resilience policy |
| TraCaseSync.Cli | Command line entry point |
| TraCaseSync.Tests | xUnit tests |

See [KNOWN_GAPS.md](KNOWN_GAPS.md) for limitations.
