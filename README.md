# Nordwin Attendance

Attendance, overtime and leave management for **Nordwin Textiles Ltd.**, a fictional garment manufacturer with
about 120 staff in Dhaka and Chittagong. Raw punches come in from the web, a phone or a biometric-device export.
A processing engine turns them into one attendance record per employee per day, under configurable shift, overtime
and leave rules. Every human decision (a leave approval, an overtime sign-off, a corrected punch) goes through an
approval workflow and lands in an append-only audit log, and HR closes each month with a period lock.
The users are employees (punch, leave, own attendance), line managers (approvals, rosters, team view), HR
(processing, reports, period lock, policy) and IT (users and roles, punch imports, audit log, settings).

ASP.NET Core 10 Web API · EF Core 10 · SQL Server · Hangfire · Next.js 16 (App Router, TypeScript) as a
backend-for-frontend. All company, employee and punch data is invented.

## Screenshots

These were taken from the demo company after setting up a 09:00–18:00 shift, a Friday weekly off and three leave
types, and importing a month of generated punches (6,753 rows) through the punch-import API.

| HR dashboard | Monthly muster roll |
|---|---|
| [![HR dashboard: today's live counts, a 30-day attendance trend, departments worst first and what needs attention](docs/screenshots/hr-dashboard.png)](docs/screenshots/hr-dashboard.png) | [![Muster roll: employees down the rows, the days of November across, status letters in the cells, frozen totals on the right](docs/screenshots/muster-roll.png)](docs/screenshots/muster-roll.png) |
| **Approvals inbox** (keyboard: J/K, A, R, X) | **Punch screen on a phone** |
| [![Approvals inbox: pending leave on the left, the application with the balance after approval on the right](docs/screenshots/approvals-inbox.png)](docs/screenshots/approvals-inbox.png) | [![Punch screen at 390px: server clock, a round Punch out button with the elapsed time, geofence confirmation](docs/screenshots/punch-mobile.png)](docs/screenshots/punch-mobile.png) |

## Tech stack

| Layer | Choice | Why |
|---|---|---|
| API | ASP.NET Core 10 Web API, controllers | LTS runtime; Swagger UI with JWT bearer in Development |
| Data | EF Core 10 on SQL Server, migrations only | Parameterized queries; 11 migrations applied by a startup guard or a one-shot migrate container |
| Commands and queries | Hand-rolled `ICommandHandler<,>` / `IQueryHandler<,>` with a validation decorator | No MediatR (now commercially licensed); validation runs before every handler |
| Validation | FluentValidation | Each validator sits beside its command |
| Mapping | Mapperly | Source-generated, no reflection |
| Background jobs | Hangfire 1.8 (SQL Server storage) | Nightly processing, manual runs, report exports, the notification outbox |
| Excel / PDF | ClosedXML / QuestPDF | Server-side exports of all six reports |
| Logging | Serilog | JSON in production, a correlation ID on every request |
| Auth | JWT bearer, `PasswordHasher<T>` (PBKDF2) | Permission claims; refresh tokens rotate and are stored hashed |
| Tests | xUnit v3, FluentAssertions, Testcontainers, ArchUnitNET | Integration tests run against a real SQL Server |
| Client | Next.js 16 App Router, React 19, TypeScript | Route Handlers are the BFF, so tokens stay in httpOnly cookies |
| UI | Tailwind CSS v4, shadcn/ui (Radix) | |
| Data grids | TanStack Table v8 + TanStack Virtual | The muster roll: frozen columns, only visible rows rendered |
| Server state / forms | TanStack Query, React Hook Form + Zod 4 | The same Zod schemas validate in the browser and in the Route Handlers |
| Charts, dates, strings | Recharts, date-fns + date-fns-tz, next-intl | Asia/Dhaka throughout; UI strings in one table, ready for Bangla |
| Delivery | Docker (multi-stage, non-root), Docker Compose, GitHub Actions, Dependabot | |

## Run it in one command

Needs Docker with Compose v2 (Docker Desktop, or Docker Engine with the compose plugin) and about 4 GB of memory
for SQL Server. Ports 3000 and 5216 (localhost only) must be free.

```bash
git clone <this repository> && cd <its folder>
cp .env.example .env
```

Fill in the three secrets in `.env` (letters, digits and `- _ !` only):

| Variable | What |
|---|---|
| `MSSQL_SA_PASSWORD` | SQL Server's `sa` password: 8+ characters with upper case, lower case and a digit |
| `JWT_SIGNING_KEY` | 32+ random characters, e.g. `openssl rand -hex 32` |
| `DEMO_PASSWORD` | 12+ characters: every demo account signs in with it |

```bash
docker compose up --build
```

The first start pulls and builds the images (a few minutes). Then:

1. `sqlserver` starts and turns healthy once it answers a query;
2. `migrate` applies the EF Core migrations, seeds roles, permissions, the default OT rules and the demo company
   (into an empty database only), then exits;
3. `api` starts and turns healthy (`/health/ready`);
4. `client` starts on **http://localhost:3000**.

Sign in with `DEMO_PASSWORD` as:

| Account | Role | Try |
|---|---|---|
| `farhana.rahman@nordwin.example` | HR manager | HR dashboard, processing, muster roll, period lock and unlock, reports, leave and OT policy |
| `tanvir.ahmed@nordwin.example` | HR officer | Processing, regularizations, period lock (not unlock), OT review, reports |
| `nusrat.jahan@nordwin.example` | Line manager, Sewing Dhaka (23 active direct reports) | Approvals inbox, team dashboard, roster, OT authorization |
| `rafiq.islam@nordwin.example` | Employee in Nusrat's team | Punch, my attendance, leave, overtime, correction requests |
| `admin@nordwin.example` | IT admin, no employee record | Users and roles, punch import, audit log, system settings |

The seed is the organization only: 120 employees in 6 departments with their logins (3 of them leavers). It has
no shifts, leave types or punches yet, so the dashboards start empty. To get screens like the ones above, create a
shift and a weekly-off pattern on the Setup screens, assign them (each employee's Shift tab, or the roster), add
leave types, and import a punch
file on **Attendance → Punch import** (CSV or JSON with `EmployeeCode`, `PunchTime`, `ExternalRef`, optional
`PunchType` and `DeviceId`). Importing the same file twice adds nothing.

```bash
bash scripts/compose-smoke-test.sh   # waits for health, checks headers, signs in through the client, re-runs migrate
docker compose logs -f api           # API logs (JSON, one event per line)
docker compose down -v               # stop and delete the database and uploaded files
```

SQL Server images are amd64 only (Docker Desktop on Apple silicon emulates them). The stack serves plain HTTP on
localhost, which browsers treat as secure; anywhere else, put HTTPS in front of it.

<details>
<summary>Run without Docker</summary>

Needs the .NET 10 SDK, Node.js 22+ and SQL Server (Express is enough).

```bash
dotnet tool restore
dotnet user-secrets set "Jwt:SigningKey" "<32+ random characters>" --project src/Attendance.Api
dotnet user-secrets set "DemoData:Password" "<12+ characters>" --project src/Attendance.Api
dotnet run --project src/Attendance.Api      # http://localhost:5216; Swagger at /swagger, Hangfire at /hangfire

cd client
cp .env.example .env.local
npm install
npm run dev                                  # http://localhost:3000
```

The development connection string in `src/Attendance.Api/appsettings.Development.json` points at `.\SQLEXPRESS`
with Windows authentication; override it with `ConnectionStrings__Attendance`.
</details>

## Architecture

```
 Browser ──── HTTPS · httpOnly cookies (access + refresh token) · CSRF token
    │
┌───▼──────────────────────────────────────────────────────────┐
│  Next.js 16 app                                              │
│  Pages and screens · Route Handlers = BFF (allowlisted       │
│  routes, Zod-validated bodies, token refresh, CSP nonce)     │
└───┬──────────────────────────────────────────────────────────┘
    │ HTTP · Authorization: Bearer <JWT>
┌───▼──────────────────────────────────────────────────────────┐
│  ASP.NET Core Web API (one deployable)                       │
│  ┌────────────────────────────────────────────────────────┐  │
│  │ Api: controllers, permission policies, middleware      │  │
│  ├────────────────────────────────────────────────────────┤  │
│  │ Application: commands, queries, validators, DTOs       │  │
│  │  Organization · Scheduling · Capture · Processing      │  │
│  │  Leave · Overtime · Periods · Reporting · Dashboards   │  │
│  │  Notifications · Auditing · Identity · Settings        │  │
│  ├────────────────────────────────────────────────────────┤  │
│  │ Domain: entities and pure business rules (no EF Core)  │  │
│  ├────────────────────────────────────────────────────────┤  │
│  │ Infrastructure: EF Core, Hangfire jobs, email, files,  │  │
│  │ Excel and PDF rendering                                │  │
│  └────────────────────────────────────────────────────────┘  │
└───┬───────────────────────────────┬──────────────────────────┘
    │                               │
┌───▼───────────────┐      ┌────────▼──────────────────────────┐
│ SQL Server        │◄─────┤ Hangfire (in the API process)     │
│ app schema +      │      │ nightly processing · manual runs  │
│ Hangfire schema   │      │ report exports · notification     │
└───────────────────┘      │ outbox                            │
                           └───────────────────────────────────┘
```

**A modular monolith, on purpose.** One API, one database, one deployment, with module boundaries inside it.
The dependency rule is Domain → nothing; Application → Domain (and the small Shared project); Infrastructure and
Api → Application; and Api touches Infrastructure only in `Program.cs`, to register it. Five ArchUnitNET tests in
[`ArchitectureTests.cs`](tests/Attendance.Domain.Tests/ArchitectureTests.cs) fail the build if any of that slips.

**Why not microservices.** The reasons are specific to this domain:

- **The modules share transactions.** Approving leave reserves and then consumes a balance, marks the dates
  `OnLeave`, and that changes the day's overtime. Submitting a leave application reserves the balance in the
  same transaction that stores the application, and a unique index plus concurrency tokens stop two overlapping
  applications from both succeeding (there is a test that fires them in parallel). Across services, that one
  transaction becomes a saga with compensating actions, and the "two requests spend the same balance" bug comes
  back as an eventual-consistency problem.
- **Recalculation has to converge.** A roster edit, a punch import, an approved correction, approved or cancelled
  leave and an OT authorization all raise the same domain event, `AttendanceRecalculationRequested`, and the
  engine re-processes the affected dates. In one process with one database, "every change converges to the same
  result" is easy to test. With a message bus between services it becomes a question of ordering and
  delivery guarantees.
- **The scale doesn't need it.** The target is 150–2,000 employees. A month for 2,000 people is 62,000
  employee-days, which the engine processes in batches of 100 employees, one transaction per batch. One team, one
  database and one deployment is cheaper to run and to reason about than five of each.
- **The seams are there if needed.** The processing engine is a pure function (`AttendanceCalculator.Calculate`)
  behind a command handler and a job queue. If it ever had to scale on its own, it could move to a worker without
  a rewrite. Until then, splitting it would only add network failures.

## The attendance processing engine

```
ProcessAttendanceCommand(from, to, employees?)       nightly job · manual run · recalculation event
        │
        ├─ skip locked months                        re-read before every batch of 100 employees
        ├─ resolve the calendar                      holiday at the employee's location? weekly off? roster override?
        ├─ resolve the effective shift               roster ?? default shift
        ├─ resolve approved leave                    full day / first half / second half
        ├─ load raw punches                          the shift's punch window, night-shift aware
        ├─ overlay approved corrections              raw punches are never changed
        ├─ pair punches                              cut to the minute, de-duplicate, IN/OUT pairs
        ├─ compute                                   worked, late-in, early-out, anomalies
        ├─ derive the status                         Present · Absent · HalfDay · OnLeave · WeeklyOff · Holiday · Pending
        ├─ evaluate the OT rule                      threshold, rounding, multiplier, daily and monthly caps
        └─ upsert AttendanceDaily + OvertimeRecord   unique on (EmployeeId, AttendanceDate)
```

Everything from "overlay" to "evaluate" is one pure function, `AttendanceCalculator.Calculate(AttendanceInput)` in
`Attendance.Domain`, with no database access. The command handler around it loads the inputs for a batch of
employees, calls it for each employee-day and writes the results.

**Why it is idempotent.** Re-running processing for the same dates is safe and normal: the nightly job, a manual
run and a recalculation event can overlap.

- The output tables are keyed by `(EmployeeId, AttendanceDate)` with unique indexes, so a re-run updates the
  row instead of adding one.
- `AttendanceDaily.Apply` writes only when a calculated value actually differs. A second run over unchanged input
  leaves every row byte-for-byte the same, `ProcessedAtUtc` included, and reports it as `unchanged`. The API test
  `Processing_the_same_dates_twice_leaves_every_row_exactly_as_it_was_FR_4_5` checks this with a snapshot.
- Raw punches are insert-only. An `INSTEAD OF UPDATE, DELETE` trigger refuses every change, including raw SQL and
  EF Core bulk updates, so the input can't drift under the engine. Device imports are idempotent too, through a
  unique index on `(EmployeeId, ExternalRef)`.
- When two runs collide (a duplicate key, a concurrency token or a SQL Server deadlock), the batch is retried
  from a clean change tracker after a short random pause, up to 5 attempts.

**Night shifts.** A shift that starts at 22:00 Monday and ends at 06:00 Tuesday belongs entirely to Monday.
Each date has a punch window (from *punch-window-before* ahead of the start to *punch-window-after* past the end).
Where a night shift's window overlaps the next day's shift, the two are split halfway between the earlier shift's
end and the later one's start. The engine loads punches from the day before to two days after, and a night shift
stays `Pending` until its window has closed the next morning. The nightly job processes yesterday *and* the day
before, so those shifts are closed one run later.

**Grace periods.** Late-in counts only past the grace, and then in full from the shift start: with a 10-minute
grace, 10 minutes late is 0 and 11 minutes late is 11. Seconds never count, so 10 minutes 59 seconds is still
inside the grace. Early-out works the same way at the other end. With first-half leave, the expected start moves
to mid-shift.

**Holiday and weekly-off multipliers.** OT rules are rows, not code: one per day type (Working, WeeklyOff,
Holiday), company-wide or per department, effective-dated (`EffectiveFrom`/`EffectiveTo`). The seeded defaults are
1.5× / 2.0× / 2.5×, a 30-minute threshold, 15-minute rounding down, a 4-hour daily cap and a 60-hour monthly cap.
On a working day, OT is the paired time after *shift end + threshold*. On a weekly off or a holiday, every worked
minute is OT at that day's multiplier, provided there is at least the threshold. A holiday that falls on a weekly
off counts as a holiday, the higher rate. A record keeps the rule it was first calculated with, so a later rule
change never rewrites history. OT above a cap is recorded in full and flagged, never truncated, and it isn't
payroll-ready until HR releases it with a reason (and its manager has approved it).

**Tests.** [`AttendanceCalculatorTests.cs`](tests/Attendance.Domain.Tests/Processing/AttendanceCalculatorTests.cs)
(64 cases) covers the attendance side: grace boundaries, half days, half-day leave plus attendance making one paid
day, night shifts across midnight, overlapping punch windows, duplicate taps, corrections, missing punches and
"same input, same output". [`OvertimeCalculationTests.cs`](tests/Attendance.Domain.Tests/Overtime/OvertimeCalculationTests.cs)
(31 cases) covers the threshold, rounding at eight boundaries, weekly-off and holiday multipliers, the daily cap
and pre-approved OT.

## Security

Mapped to the OWASP Top 10 and the usual extras:

| Risk | What this code does |
|---|---|
| Broken access control | Permission policies on every endpoint, checked by a test that fails for any new action without one (unless it is deliberately listed as public or signed-in only); data scoping applied in SQL; IDOR tests for scoped `{publicId}` routes |
| Cryptographic failures | PBKDF2 password hashing (`PasswordHasher<T>`); refresh and reset tokens stored only as SHA-256 hashes; HSTS and HTTPS redirection outside Development; the JWT key and passwords come from env vars or user-secrets, and none are in the committed `appsettings*.json` |
| Injection | EF Core LINQ throughout; the only raw SQL (bulk roster writes) uses interpolated `SqlQuery`, which EF turns into parameters |
| Insecure design | Nobody approves their own leave, OT or correction, or sets their own leave balance, whatever their role or scope; raw punches are immutable; locked months refuse every change, checked inside each handler |
| Security misconfiguration | Separate Development and Production config; errors are ProblemDetails, and outside Development a 500 carries no exception detail; the client sends a per-request nonce CSP, `X-Content-Type-Options`, `X-Frame-Options: DENY`, `Referrer-Policy` and `Permissions-Policy`; the API sends its own on every response, errors included (a CSP that allows nothing, `nosniff`, `DENY`, `no-referrer`); `AllowedHosts` lists the host names the API answers to (set it per deployment) |
| Vulnerable components | CI fails on any vulnerable NuGet package, direct or transitive (`dotnet list package --vulnerable`); Dependabot for NuGet, npm, Docker and Actions |
| Authentication failures | 5 failures lock an account for 15 minutes; sign-in is rate-limited to 5 per minute per IP; unknown email, wrong password, locked and inactive accounts all get the same 401 and cost the same password check; refresh rotation with reuse detection |
| Data integrity | Every create, update and delete on business data is written to an audit log with old and new values, by an EF Core interceptor; the set-based roster writes, which bypass it, record their own entries in the same transaction. The table is append-only, enforced by a database trigger |
| Logging failures | Serilog with correlation IDs and auth events; commands and request DTOs override `ToString()` so secrets never reach a log; users are logged by PublicId, never by email or name (a notification email logs its kind, not its subject); the audit trail redacts hashes and tokens and masks emails and phone numbers |
| SSRF | The server never fetches a URL a user supplied |
| CSRF | SameSite cookies, plus every state-changing Route Handler requires a same-origin request and an `X-CSRF-Token` header that matches a cookie |
| File uploads | Extension and MIME whitelists, size caps, magic-byte checks (leave attachments, Excel's ZIP signature, strict UTF-8 for punch files); stored outside the web root under generated names and served only through scoped endpoints |
| Mass assignment | Dedicated request DTOs; the BFF re-serializes the parsed body, so unknown fields never reach the API |
| Enumeration | Routes use a random `PublicId` (UUID v4); the internal `BIGINT` keys never leave the API |

**Refresh-token rotation with reuse detection.** Signing in issues a 15-minute JWT and a 7-day refresh token
(64 random bytes) in httpOnly, Secure, SameSite=Lax cookies that the Next.js Route Handlers set. Browser
JavaScript never sees either token. Only a SHA-256 hash of the refresh token is stored, with a family ID. Each
refresh revokes the presented token, links it to its replacement and issues a new one in the same family. If a
revoked token is ever presented again, someone holds a copy, so the whole family is revoked and the user signs in
again ([`RefreshTokenCommandHandler.cs`](src/Attendance.Application/Identity/Refresh/RefreshTokenCommandHandler.cs)).
`RevokedUtc` is a concurrency token, so if the same token is presented twice at the same moment, the loser is
treated as reuse as well. The BFF single-flights refreshes per session so that parallel requests from one tab
don't trip this.

**Permission-based authorization.** Endpoints check permission codes, never role names:
`[Authorize(Policy = Permissions.Leave.Approve)]`. The codes are defined once in
[`Permissions.cs`](src/Attendance.Domain/Identity/Permissions.cs) and mirrored for the client in
`client/lib/permissions.ts`. Roles are bundles of codes. Admins can edit them in a permission matrix, with two
server-side rules: nobody can add a permission to a role they hold, and the last user manager can't lose that
permission. The access token carries one `permission` claim per code and no roles. With the seeded bundles, only
the HR manager can unlock a month, and the IT admin can manage users but can't approve anything.

**Server-side data scoping.** Who can see whom is decided in the query, not the UI. An `EmployeeScope` is
resolved from the caller's permissions: company-wide with `scope.company` (HR), otherwise yourself plus your
reporting tree (managers), otherwise yourself (employees). Every repository that reads employee data applies it
in SQL. An employee outside your scope is a **404, indistinguishable from one that doesn't exist**. A 403 means
only that you lack the permission.

**IDOR is tested, not assumed.** The integration tests sign in as a manager and call real endpoints with another
team's IDs, for example:

- `A_manager_gets_404_not_403_for_an_employee_outside_their_reporting_tree` and
  `An_out_of_scope_employee_is_indistinguishable_from_a_nonexistent_one`
  ([`EmployeeScopingTests.cs`](tests/Attendance.Api.Tests/Organization/EmployeeScopingTests.cs))
- `Another_employees_day_is_not_found_IDOR` (attendance), `Requests_are_scoped_and_one_outside_the_scope_is_a_404_on_every_route`
  (corrections), `Applications_are_data_scoped_and_unreachable_outside_the_scope_FR_8_3` (leave; the
  attachment download has its own test), `OT_outside_the_callers_scope_is_not_found_and_an_employee_cant_decide_any` (overtime),
  and the same for schedules, calendars, rosters, punch imports and manual processing runs.

## Testing

| Project | Tests | Runs against |
|---|---|---|
| `Attendance.Domain.Tests` | 328 | Pure functions and entities: nothing to set up |
| `Attendance.Application.Tests` | 136 | Handlers, the EF model and interceptors on SQLite, file readers, the demo-data generator |
| `Attendance.Api.Tests` | 315 | The real HTTP pipeline (`WebApplicationFactory`) on a real SQL Server |
| **Total** | **779** | All passing on 4 Dec 2026 |

**The domain suite**, by area (test cases):

| Area | Cases | Covers |
|---|---|---|
| Processing | 83 | The calculator (64), the idempotent `Apply`, the live "today" status on the dashboards |
| Overtime | 68 | Threshold, rounding, multipliers, caps, pre-approved OT, rule resolution by date and department, the monthly cap, approval and reprocessing of decided records |
| Scheduling | 57 | Calendar precedence (holiday > roster > weekly-off pattern), alternate-Saturday patterns, night-shift dates |
| Capture | 47 | Geofence distance, punch immutability, correction requests and their time rules |
| Leave | 36 | Working-day counting with half days and year ends, policy checks, balance reservation and release |
| Identity, periods, notifications | 32 | Lockout, refresh and reset tokens, period lock rules, outbox retry backoff |
| Architecture | 5 | The dependency rule |

**The integration suite** covers what only a real database shows: imports that are idempotent across two
uploads, the punch immutability trigger against raw SQL, two overlapping leave applications fired in parallel
(exactly one wins), deadlocked processing runs that retry, period locks refusing each kind of change, Excel and
PDF exports opened and checked, a notification that disappears when its approval rolls back, and the IDOR tests
above.

```bash
dotnet test --project tests/Attendance.Domain.Tests/Attendance.Domain.Tests.csproj
dotnet test --project tests/Attendance.Application.Tests/Attendance.Application.Tests.csproj
dotnet test --project tests/Attendance.Api.Tests/Attendance.Api.Tests.csproj   # real SQL Server
```

The API tests start SQL Server with Testcontainers (Docker). Without Docker, set `ATTENDANCE_TEST_SQLSERVER` to a
connection string without a database name; each run creates and drops its own database.

CI (`.github/workflows/ci.yml`) runs on every push to `main` and every pull request: restore → fail on any
vulnerable package → build → domain, application and API tests (Testcontainers) → client lint and typecheck →
`docker compose build` → a fresh `docker compose up` checked by `scripts/compose-smoke-test.sh`.

## What is deliberately out of scope

| Left out | Why |
|---|---|
| Salary calculation and payslips | Payroll is a separate system with its own rules and audits. This system's job ends at trustworthy inputs: a locked month of attendance and overtime that a named person approved. Doing pay here would mean owning statutory rules it has no business owning |
| Tax and provident fund | The same boundary: these are payroll's, and they change with law, not with attendance policy |
| Recruitment (ATS) and performance appraisal | Different users and a different lifecycle. The employee record is the only thing they share with attendance, and it is maintained here or imported from Excel |
| Direct biometric-device SDKs | Every vendor's SDK is different and needs the hardware to test. Every device can export its log, so the system imports CSV and JSON exports idempotently instead; re-importing a file, or an export that overlaps the last one, adds only the new punches |
| Multi-company tenancy | One company, one time zone (Asia/Dhaka) and one currency. Tenancy would add a tenant filter to every query and a second dimension to every scoping test, for a requirement nobody has |

**Not built yet** (in scope, still to do): the monthly payroll export of locked months and payroll-ready OT;
deployment to a public host; a list of your active sessions with a revoke button; a demo seed with shifts and three
months of punches (the compose stack seeds the organization only); manual punches on behalf of floor workers
without a login. `docker compose up` itself has not been run end to end yet: the images, the migrate step and the
smoke test were checked piece by piece on a machine without Docker, and the first CI run is the full test.

## Project structure

```
Attendance.sln
├── src/
│   ├── Attendance.Domain/            # entities and pure rules; no project or package references
│   │   ├── Processing/               # AttendanceCalculator, PunchWindow, AttendanceDaily
│   │   ├── Overtime/                 # OvertimeTerms, OvertimeRule(Book), OvertimeRecord, caps
│   │   ├── Leave/  Scheduling/  Capture/  Periods/  Identity/ ...
│   ├── Attendance.Application/       # command and query handlers, validators, DTOs, interfaces, per module
│   ├── Attendance.Infrastructure/    # EF Core (DbContext, migrations, interceptors, repositories, seeding),
│   │                                 # Hangfire jobs, email, file storage, Excel/PDF renderers
│   ├── Attendance.Api/               # controllers, permission policies, middleware, Program.cs, Dockerfile
│   └── Attendance.Shared/            # Result/Error types, paging
├── tests/
│   ├── Attendance.Domain.Tests/      # the calculation suite + ArchitectureTests
│   ├── Attendance.Application.Tests/ # handlers and persistence on SQLite
│   └── Attendance.Api.Tests/         # integration tests on SQL Server (Testcontainers)
├── client/                           # Next.js app
│   ├── app/(auth)/                   # sign-in and password screens
│   ├── app/(app)/                    # every other screen
│   ├── app/api/                      # Route Handlers: the BFF (auth cookies, the allowlisted API proxy)
│   ├── components/                   # screens' components by module, shadcn/ui in components/ui
│   ├── lib/                          # API client and hooks, Zod schemas, BFF internals, permissions mirror
│   ├── proxy.ts                      # per-request CSP nonce, CSRF cookie, token refresh before render
│   └── Dockerfile
├── docs/screenshots/
├── scripts/compose-smoke-test.sh
├── docker-compose.yml
└── .github/                          # CI workflow, Dependabot
```
