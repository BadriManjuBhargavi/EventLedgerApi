# Event Ledger – Event Gateway API, Account Service & C# Test Automation

Two independent ASP.NET Core (.NET 10) microservices plus a production-style **C# API automation framework**
(MSTest + RestSharp + FluentAssertions, AAA structure, Docker-orchestrated). The automation suite runs against the **real** Event Gateway and the **real** Account Service – no mocks or stubs; failures are produced by a test-only fault-injection hook inside the real Account Service. Moq is used only in the unit-test project.


---

## 1. Architecture

```
 Client / Automation / Bruno / Swagger
              │  POST /events, GET /events, GET /accounts/{id}/balance
              ▼
 ┌────────────────────────────┐   REST/HTTP + Trace-ID header   ┌────────────────────────────┐
 │  Event Gateway (public)    │ ───────────────────────────────▶ │  Account Service (internal)│
 │  :5000  SQLite: events     │   timeout · retry/backoff ·      │  :5001  SQLite: accounts,  │
 │  JSON logs · /metrics      │   circuit breaker                │         transactions       │
 └────────────────────────────┘                                  │  JSON logs · /metrics      │
                                                                 └────────────────────────────┘
```

| Concern | Event Gateway | Account Service |
|---|---|---|
| Responsibility | Request validation, **idempotency**, event persistence, calling the Account Service, error handling, trace propagation, graceful degradation | Account balances and applied transactions; idempotent on `eventId`; atomic balance update |
| Data ownership | `events` table (own SQLite file) | `accounts` + `transactions` tables (own SQLite file) |
| Communication | HTTP/REST client with `Trace-ID` header | HTTP/REST server |
| Config / logs / health | `appsettings.json`, `logs/event-gateway.log`, `GET /health` | `appsettings.json`, `logs/account-service.log`, `GET /health` |

The services share **no code, no in-memory state, no database**. (`JsonLoggerProvider`, `TimeFormat` etc. are intentionally duplicated rather than shared.)

### Gateway API (`http://localhost:5000/swagger`)
| Method | Endpoint | Description |
|---|---|---|
| POST | `/events` | Submit a transaction event. `201` new · `200` idempotent replay · `400` validation/malformed JSON · `409` same eventId, different payload · `422` rejected by Account Service · `503` Account Service unavailable/timeout/circuit open |
| GET | `/events/{id}` | Retrieve an event (local) |
| GET | `/events?account={accountId}` | Applied events of an account, **ordered by `eventTimestamp`** (local) |
| GET | `/accounts/{accountId}/balance` | Balance through the Account Service (`404` unknown account, `503` downstream failure) |
| GET | `/health` | Health (own DB; deliberately independent of the Account Service) |
| GET | `/metrics` | Prometheus-style custom metrics |
| POST/GET | `/admin/circuit[/reset]` | Test support; **404 unless `AccountService:AllowAdminReset=true`** |

### Account Service API (`http://localhost:5001/swagger`)
| Method | Endpoint | Description |
|---|---|---|
| POST | `/accounts/{accountId}/transactions` | Apply a transaction. `201` applied · `200` duplicate (balance unchanged) · `409` conflict · `422` currency mismatch · `400` invalid |
| GET | `/accounts/{accountId}/balance` | Current balance |
| GET | `/accounts/{accountId}` | Account information |
| GET | `/health`, `/metrics` | Health, metrics |
| PUT/DELETE/GET | `/admin/faults`, `/admin/requests` | **Test support only** (404 unless `FaultInjection:Enabled=true`): inject a failure for one account / read the request journal |

> The Account Service is *internal* in the intended architecture. It is published on a port only so you can use
> Swagger/Bruno and so the automation can do provider-level verification.

### Payload & validation (Gateway `POST /events`)
```json
{ "eventId": "evt-001", "accountId": "acct-123", "type": "CREDIT", "amount": 150.00, "currency": "USD",
  "eventTimestamp": "2026-05-15T14:02:11Z", "metadata": { "source": "mainframe-batch", "batchId": "B-9042" } }
```
`eventId`, `accountId`: non-empty (≤128) · `type`: exactly `CREDIT`/`DEBIT` · `amount` > 0 · `currency`: 3 upper-case letters ·
`eventTimestamp`: ISO-8601 **with `Z`/offset** (timestamps without a zone are rejected as ambiguous) · `metadata`: optional JSON object.

Error body (all endpoints):
```json
{ "code": "VALIDATION_ERROR", "message": "Request validation failed.", "traceId": "abc123",
  "errors": [ { "field": "amount", "message": "amount must be greater than 0." } ] }
```
Codes: `VALIDATION_ERROR`, `MALFORMED_JSON`, `EVENT_NOT_FOUND`, `ACCOUNT_NOT_FOUND`, `EVENT_ID_CONFLICT`, `TRANSACTION_REJECTED`,
`DOWNSTREAM_UNAVAILABLE`, `DOWNSTREAM_TIMEOUT`, `DOWNSTREAM_INVALID_RESPONSE`, `CIRCUIT_OPEN`, `INTERNAL_ERROR`.

---

## 2. Repository layout

```
EventLedger.sln                      open in Visual Studio 2026
docker-compose.yml                   account-service, event-gateway
docker-compose.tests.yml             adds the containerised automation runner
run-tests.ps1 / run-tests.sh         one-command "run the whole suite in Docker"
src/
  EventLedger.Gateway/               Controllers, Services (EventService), Data (SQLite), Resilience, Observability, Infrastructure
  EventLedger.AccountService/        Controllers, Data (AccountLedgerStore), Models, Observability, Infrastructure
test/
  EventLedger.Tests/                 MSTest + Moq + FluentAssertions UNIT tests  (dotnet test)
  EventLedger.Automation/            API automation framework
    SmokeTests/  Docker/  ExpectedResponses/  Helpers/  TestData/  Tests/  Clients/  Configuration/  Models/
    appsettings.json  AssemblySpecific.cs  Dockerfile
bruno/EventLedger/                   Bruno collection + environment
```

---

## 3. Prerequisites

* **Visual Studio 2026** with the *ASP.NET and web development* workload (.NET 10 SDK)
* **Docker Desktop** (Linux containers)
* Optional: **Bruno** (https://www.usebruno.com)

---

## 4. Running the application

### Option A – Docker (recommended)
```bash
docker compose up --build
```
| URL | What |
|---|---|
| http://localhost:5000/swagger | Event Gateway Swagger UI |
| http://localhost:5001/swagger | Account Service Swagger UI |

Reset all data: `docker compose down -v` (and delete `artifacts/`).

### Option B – Visual Studio 2026 (debugging)
1. Open `EventLedger.sln`.
2. Choose the **"Gateway + Account Service"** startup profile (from `EventLedger.slnLaunch`), or *Solution → Configure Startup Projects → Multiple startup projects* and start `EventLedger.AccountService` and `EventLedger.Gateway`.
3. F5. Swagger opens at `http://localhost:5000/swagger` and `http://localhost:5001/swagger`.
   (Stop the Docker stack first – the ports are the same.)

### Testing the endpoints in Bruno
*Open Collection* → `bruno/EventLedger` → choose environment **Local** → run requests or the whole collection
(`Gateway/*` and `AccountService/*`; includes negative cases and the out-of-order demo).

---

## 5. Running the automation

### Fully in Docker
```powershell
./run-tests.ps1          # Windows PowerShell
```
```bash
./run-tests.sh           # Linux / macOS / Git Bash
# equivalent to:
docker compose -f docker-compose.yml -f docker-compose.tests.yml up --build --abort-on-container-exit --exit-code-from automation
```
This builds both services, starts them, waits for their health checks, then runs `dotnet test` in an `automation` container.
The exit code of the script is the test result. Reports: `artifacts/test-results/automation.trx`; service logs: `artifacts/logs/...`.

### From Visual Studio Test Explorer
Build the solution, open **Test Explorer**, run `EventLedger.Automation`.
`Automation:Docker:ManageEnvironment=true` (default in `appsettings.json`) makes the suite run
`docker compose up -d --build --wait` itself before the first test. Or start the stack yourself and set it to `false`.

### Unit tests
```bash
dotnet test test/EventLedger.Tests          # validator, circuit breaker, retry/timeout client, EventService (Moq), SQLite ledger
```

### Useful filters
```bash
dotnet test test/EventLedger.Automation --filter TestCategory=Smoke
dotnet test test/EventLedger.Automation --filter "TestCategory=Resiliency|TestCategory=Degradation"
# categories: Smoke Functional Validation Negative Idempotency Concurrency OutOfOrder Integration
#             Resiliency Degradation LocalQuery DownstreamDependent Recovery Trace Observability Contract AccountService
```

---

## 6. Testing strategy (how each requirement is covered)

| Area | Where | What is asserted |
|---|---|---|
| **Functional** | `FunctionalTests` | CREDIT/DEBIT creation, get by id, list by account, balance = signed sum, negative balance allowed, metadata round-trip, UTC normalisation, currency mismatch, 404s |
| **Negative / validation** | `ValidationTests` | Missing eventId/accountId/type/amount/currency/timestamp, invalid type, zero & negative amount, malformed timestamp, malformed JSON, wrong JSON types, empty body/object, metadata not an object – **HTTP status + error code + field names + traceId + nothing persisted** |
| **Idempotency** | `IdempotencyTests` | Same `eventId` ×5 → one 201 then 200s with identical body; event count = 1; balance = 100 (not 200/300); conflict (409) for same id/different payload; Account-Service-level idempotency |
| **Out-of-order** | `OutOfOrderTests` | `10:05/10:03/10:04` → ordered 10:03,10:04,10:05 and balance 130; `evt-103/101/104/102` example; offset-aware ordering; stable ties; arrival-order-independent balance |
| **Concurrency** | `ConcurrencyTests` | 5 and 20 simultaneous identical submissions, repeated rounds, 25 concurrent distinct events (no lost updates), mixed duplicates, provider-level concurrency |
| **Integration / E2E** | `IntegrationTests` | CREDIT 100, CREDIT 50, DEBIT 30 → 120 verified via Gateway **and** directly in the Account Service (balance, transaction count, last timestamp) |
| **Resiliency** | `ResiliencyTests` | 500/502/503/504 retried then deliberate 503; timeout → `DOWNSTREAM_TIMEOUT` within a bound; dropped connection; transient failure recovered by retry (and really applied once); retry budget boundaries; 4xx not retried; garbage response → controlled 503; circuit opens & fails fast; automatic recovery; failed half-open probe re-opens; metrics |
| **Graceful degradation** | `GracefulDegradationTests` | Account Service made unreachable (connection dropped on every call for the test's account – the same symptom as a stopped service). `LocalQuery` tests (GET event, list, health) keep working; `DownstreamDependent` tests (POST event, GET balance) fail fast with 503; recovery after restart |
| **Trace propagation** | `TraceTests` | Echo/generate/sanitise `Trace-ID`; the real Account Service's request journal proves the header reaches it on every retry; real-stack logs of **both** services contain the same traceId |
| **Observability** | `ObservabilityTests` | `/metrics` on both services (request count, failures, latency sum/count, downstream failures, circuit state, created/duplicate counters), log lines are JSON with `timestamp, level, service, traceId, message` |
| **Contract** | `ContractTests` | Consumer side: the real Account Service records method, path, headers (`Trace-ID`, `Content-Type`, `Accept`) and body of the Gateway's call – verified against the contract (exact payload property set/values); status-mapping table. Provider side: real Account Service vs executable response shapes in `ExpectedResponses/*.json` |
| **Account Service API** | `AccountServiceApiTests` | Positive/negative direct tests, exact decimal arithmetic, 409/422 paths |
| **Smoke** | `SmokeTests` | Health of services, Swagger documents list every endpoint |

All tests follow **Arrange / Act / Assert** with the sections marked by comments.

---

## 7. Design decisions

**Framework structure.** `Clients/` (one typed client per service on a shared `BaseApiClient`) · `TestData/EventBuilder` (valid-by-default fluent builder – tests state only what matters) ·
`Helpers/` (assertions, `Eventually`, `ConcurrentRunner`, id generator, log/metrics parsers, response-shape validator) · `Helpers/AccountFaults` (failure-simulation vocabulary for the real Account Service) ·
`Docker/` (compose orchestration) · `Configuration/` (settings, env-var overrides) · `ExpectedResponses/` (contract shapes). No hard-coded HTTP in tests.

**API client design.** RestSharp wrapped once: every call returns an `ApiResponse` (status, body, headers, elapsed, transport error). Transport failures become data, not exceptions.
`ApiResponse.Describe()` is attached to every assertion, so a failure prints *request → status → body* – **readable failure messages without re-running**.

**Test-data strategy / isolation.** Each test creates its own account and event ids (`TestIds`: run-id + counter + guid). Nothing depends on or clears previous data,
so repeated runs against a long-lived environment pass. Counter assertions use *before/after deltas*. Reset everything with `docker compose down -v` if desired.
Tests run sequentially because a few scenarios observe shared state (metrics, the Gateway circuit breaker, injected faults).

**Failure simulation – no mocks, real services everywhere.** The automation talks to the real Gateway and the real Account Service in every suite.
To produce failures the Account Service has a **test-only fault-injection feature** (`FaultInjection:Enabled`, off by default, switched on in `docker-compose.yml`):
`PUT /admin/faults` makes the real service, for ONE account only, answer with an HTTP status (500/503/422…), be slow, drop the connection (a "crashed" service) or answer with a malformed body – for a limited number of calls (so the
service then *recovers by itself*) or until cleared. `GET /admin/requests?accountId=` returns a journal of what the service really received (headers, body, path), which is how the suite verifies trace propagation, retry counts and the
Gateway→Account Service contract. Because faults are scoped to the account a test created, tests cannot disturb each other. The same behaviour can be seen manually by stopping the container: `docker compose stop account-service`.

**Resiliency approach (Gateway).** Per-attempt timeout (2 s) → retry with exponential backoff (50 ms, 100 ms; 2 retries in the test environment, 100/200 ms by default) for timeouts/connection errors/5xx/408/429 →
circuit breaker (opens after N consecutive failed calls, half-open single probe after the break duration). Retrying POST is safe because the Account Service is idempotent on `eventId`.
Failures map to deliberate answers: `503` + `Retry-After` + code, never a raw 500; a global handler guarantees even bugs produce a controlled `INTERNAL_ERROR` without a stack trace.
Failed events are stored as `FAILED` (visible by id, excluded from the applied-ledger list) and re-processed when the client retries the same `eventId`.

**Idempotency & concurrency (Gateway).** `eventId` is the primary key. A striped per-eventId async lock makes concurrent duplicates queue behind the winner, who persists `PENDING` → calls the
Account Service → marks `APPLIED`; the others then read the committed result and get a `200` replay (no second downstream call). The primary key is the cross-instance safety net, and the Account Service
independently de-duplicates inside a single SQLite transaction.

**Avoiding flaky tests.** (1) unique data per test; (2) no `Sleep`-based waiting – `Eventually` polls an observable condition with a deadline; (3) concurrency tests release all clients from a start gate
once every worker is ready and assert **invariants** (exactly one 201, one record, balance changed once) rather than timing or which client won; (4) the Gateway commits before it responds, so state checks need no polling;
(5) injected faults are scoped to the test's own account and attempt counts are read from the real Account Service's request journal (recorded on arrival, so even abandoned/timed-out attempts are counted exactly);
(6) the circuit breaker is global Gateway state, so every failure test resets it (and clears all faults) before and after it runs; (7) log assertions poll with a deadline and are `Inconclusive` (not red) if log files aren't mounted.

**Ordering & balance.** Events are returned ordered by the UTC instant (`event_timestamp`, then arrival, then id). Balance is the sum of signed amounts, so it is independent of arrival order. Decimals are stored as exact text.

**Contract testing.** Pragmatic, executable contracts: the real Account Service's request journal (what the Gateway really sent) + provider response shapes (`ExpectedResponses/*.json`). A formal Pact (PactNet) step can be layered on later.

**Tracing & logs.** `Trace-ID` header: accepted (sanitised) or generated, echoed on every response, forwarded on every downstream attempt, present in every JSON log line (`timestamp, level, service, traceId, category, message`).
OpenTelemetry was not added (optional); the middleware is the single place where it would be plugged in.

**Metrics.** Gateway: `gateway_requests_total`, `gateway_request_failures_total`, `gateway_request_duration_ms_{sum,count}`, `gateway_downstream_{calls,failures,retries}_total`, `gateway_circuit_open_rejections_total`, `gateway_events_created_total`, `gateway_duplicate_events_total`, `gateway_circuit_state` (0 closed, 1 half-open, 2 open).
Account Service: `account_requests_total`, `account_request_failures_total`, `account_request_duration_ms_{sum,count}`, `account_transactions_applied_total`, `account_duplicate_transactions_total`, `account_rejected_transactions_total`.

---

## 8. Configuration reference

Gateway (`appsettings.json`, override with env vars such as `AccountService__TimeoutMs`):
`ConnectionStrings:Sqlite`, `AccountService:{BaseUrl,TimeoutMs,MaxRetries,RetryBaseDelayMs,AllowAdminReset,CircuitBreaker:{FailureThreshold,BreakDurationMs}}`, `Logging:JsonFile:Path`.
Account Service: `ConnectionStrings:Sqlite`, `Logging:JsonFile:Path`.
Automation (`test/EventLedger.Automation/appsettings.json`, env prefix `Automation__`): base URLs, `Resilience:*` (**must mirror** the `AccountService__*` settings of the `event-gateway` service in `docker-compose.yml` / the Gateway launch profile), `Docker:*`, `Logs:*`.

## 9. Assumptions & notes
* Overdrafts are allowed (the spec's out-of-order example needs a DEBIT to be applicable before its preceding CREDIT arrives).
* An account's currency is fixed by its first transaction; a different currency is rejected (`422`).
* Package versions use floating majors (e.g. `10.*`) so restore picks current patch releases; pin them (or add a `packages.lock.json`) for fully reproducible builds.
  FluentAssertions is pinned to the 7.x line (Apache-2.0).
* This code base was authored without access to a .NET SDK/NuGet in the generation environment, so it was reviewed carefully but **not compiled there**.
  First step on your machine: `dotnet build EventLedger.sln` – if any package API differs slightly in your resolved version, the compiler will point to the exact line.

## 10. Troubleshooting
| Symptom | Fix |
|---|---|
| Port 5000/5001 in use | Stop the other stack (Docker vs Visual Studio) or change the port mappings |
| `docker` not found when running from VS | Start Docker Desktop, or set `Automation:Docker:ManageEnvironment=false` and run `docker compose up --build` yourself |
| Log-based tests show *Inconclusive* | `artifacts/logs/*` not present – make sure the stack was started with this repo's `docker-compose.yml` |
| Failure tests fail in *setup* with "test-support endpoints are not available" / "Could not reset the circuit breaker" | The stack was not started with this repository's `docker-compose.yml` (needs `FaultInjection__Enabled=true` on the Account Service and `AccountService__AllowAdminReset=true` on the Gateway). From Visual Studio use the `AccountService` and `Gateway` launch profiles, which set them |
| Stale data confusion | `docker compose down -v` and delete `artifacts/` |
