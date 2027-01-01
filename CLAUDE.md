# CLAUDE.md

# Build rules
- Build exactly what each prompt asks, nothing extra.
- Do not explain concepts or teach. Keep chat output short: one line per file created, then the build and test result.
- Do not re-read files you just wrote. Do not print full files back.
- Keep comments to the minimum needed.
- Keep KNOWN_GAPS.md honest. Do not call anything production-ready.
- Skip LESSONS.md. I will write my own notes.

Project: TraCaseSync, a portfolio project that models migrating cases from a legacy CRM (called Logics) into Dynamics 365 / Dataverse and keeping them in sync. It is a practice model. The legacy system and Dataverse are MOCKS shaped like the real thing. Authentication is a stand-in for Microsoft Entra ID. The README must say all of this plainly and must not claim it is anyone's real design.

Stack: .NET 8, C# 12, EF Core with SQLite, Microsoft.Extensions.Http.Resilience (Polly), ILogger structured logging with correlation IDs, xUnit with NSubstitute or Moq. Later stages add Azure Functions v4 isolated worker and Azure Storage Queues via Azurite.

Solution layout:
- TraCaseSync.Core: entities, DTOs, enums, interfaces, the mapper, validation rules, and application services (MigrationService, ReconciliationService). No Azure or EF types here.
- TraCaseSync.Infrastructure: AppDbContext, migrations, mock legacy source, mock Dataverse client, resilient HTTP wrappers.
- TraCaseSync.Cli: a small console app to run migration and reconciliation (added in Stage 1).
- TraCaseSync.Functions: thin HTTP and queue functions (Stages 2 and 3). No business logic in functions.
- TraCaseSync.Tests: xUnit tests.

Rules for every stage:
- Business logic lives in Core services so it is testable without Azure.
- Pure functions (mapper, validation) have no side effects.
- Every migration run is idempotent: running it twice gives the same final state and no duplicates.
- One bad record never stops a batch. It is recorded as failed with a reason and the run continues.
- Never log client names, SSNs, or debt amounts tied to a person. Log IDs and correlation IDs only.
- Use async/await with CancellationToken throughout.
- After finishing the stage, run dotnet build and dotnet test and show me the results.

# Git workflow
- Never commit or push directly to main.
- When asked to push: create a branch from up-to-date main, commit, push it, open a pull request, and give me the link.
- Never merge a pull request. I review and merge.

# Environment
- Windows 11 (x64). The primary shell is PowerShell.

| Tool | Needed from | Check |
|---|---|---|
| .NET 8 SDK | Stage 1 | `dotnet --list-sdks` |
| Azure Functions Core Tools v4 | Stage 2 | `func --version` |
| Azurite | Stage 3 | `azurite --version` |

Before writing code for a stage, check that the tools it needs are installed and print their versions. If one is missing, give the exact Windows install command and stop without writing project files.
