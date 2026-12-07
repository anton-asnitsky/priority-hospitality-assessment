# Test coverage

F-33 (S-06). Every CI run measures coverage for the backend and the frontend. The report for a run is in
the run's artifacts, and a summary is on its job page. This file records the baseline and the rules that
apply to it.

## Baseline

Measured on `main` at `df000db` (after F-31), 2026-12-07.

### Backend (coverlet + ReportGenerator)

275 tests: 126 unit and 149 integration tests (Testcontainers PostgreSQL 18).

| Assembly | Line coverage | Branch coverage | Covered / coverable lines |
|----------|--------------:|----------------:|--------------------------:|
| **Booking.Domain** | **97.1 %** | 94.4 % | 169 / 174 |
| **Booking.Application** | **96.8 %** | 88.7 % | 279 / 288 |
| Booking.Infrastructure | 96.8 % | 87.9 % | 274 / 283 |
| Booking.Api | 97.9 % | 80.0 % | 440 / 449 |
| **Total** | **97.3 %** | **85.4 %** | 1162 / 1194 |

The target is **at least 80 % line coverage for Domain and Application**
([technical environment](../../aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md), section 5;
[ADR 0003](../architecture/adr/0003-clean-architecture-in-services.md)). Both layers are well above it.

The numbers leave out the following code:

- EF Core migrations and `DesignTimeDbContextFactory`, which are generated or used only by `dotnet ef`.
  Every integration test still applies the migrations.
- Source-generated files under `obj/`, such as the `LoggerMessage` generators.

### Frontend (Vitest, v8 provider)

93 tests in 10 files (React Testing Library + MSW).

| Metric | Coverage | Covered / total |
|--------|---------:|----------------:|
| Lines | **95.65 %** | 418 / 437 |
| Statements | 93.18 % | 465 / 499 |
| Functions | 91.66 % | 143 / 156 |
| Branches | 85.64 % | 346 / 404 |

The frontend numbers leave out the following files:

- `src/main.tsx`
- test helpers
- type declarations, including the generated `*.module.d.css.ts`
- the Orval-generated client `src/api/generated`

## Gates in CI

| Stack | Rule | Where |
|-------|------|-------|
| Backend | `Booking.Domain` and `Booking.Application` must each reach at least 80 % line coverage, or the `backend` job fails | [`scripts/coverage.sh`](../../scripts/coverage.sh) |
| Frontend | lines 90 %, statements 90 %, functions 85 %, branches 80 %. These floors sit a few points under the baseline so that a drop fails the `frontend` job | `test.coverage.thresholds` in [`frontend/vite.config.ts`](../../frontend/vite.config.ts) |

The Definition of Done says that coverage must not regress (see [teams](../teams/README.md#definition-of-done)).
After coverage rises a lot, raise the frontend floors in the same PR and update this file.

## Where to find the report

| What | Where |
|------|-------|
| Backend HTML report | Artifact `coverage-backend`, file `coverage-report/index.html`. Raw Cobertura and trx files are under `TestResults/` |
| Backend summary | The `backend` job summary on the Actions run page (per assembly and class) |
| Frontend HTML report | Artifact `coverage-frontend`, file `index.html`. It also contains `lcov.info` and `cobertura-coverage.xml` |
| Frontend summary | The `frontend` job summary on the Actions run page |

## Running it locally

```bash
dotnet tool restore
sh scripts/coverage.sh               # all backend tests (needs Docker), then coverage-report/index.html and the gate
sh scripts/coverage.sh --no-test     # report only, from the TestResults/ of an earlier run with --collect "XPlat Code Coverage"

cd frontend
npm run test:coverage                # coverage/index.html; fails under the thresholds
```

On Windows, run `scripts/coverage.sh` from Git Bash, as you would `db/generate-script.sh`. The script needs `jq`.

## Known gaps

These spots are below 90 % lines. They are listed so they stay visible, not because a gate requires it.

| Code | Lines | What is not exercised |
|------|------:|-----------------------|
| `Booking.Application.Validation.ValidationError` | 8 / 11 | `Equals` and `GetHashCode`, which no handler or test compares |
| `Booking.Api.Errors.GlobalExceptionHandler` | 22 / 27 | The branch for a request the client aborted (499) and the branch for `BadHttpRequestException` |
| `Booking.Infrastructure.Auditing.AuditInterceptor` | 16 / 20 | The synchronous `SavingChanges` override, because the app only saves asynchronously, and the guard for a null context |
| `Booking.Infrastructure.Pricing.StaticPricingProvider` | 2 / 3 | A constant's declaration line that coverlet counts. No logic is missed |
| `frontend/src/app/ErrorPages.tsx` | 29 % | `RouteError`, the route error boundary for errors other than 404, with its Retry button |
| `frontend/src/app/App.tsx` | 0 % | The root component. Tests build the router themselves in `src/test/render.tsx` |
