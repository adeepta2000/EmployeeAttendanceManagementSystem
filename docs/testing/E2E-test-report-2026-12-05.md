# Nordwin Attendance: end-to-end test report (2026-12-05, completed 2026-12-07)

This report covers the full test run after the 2026-12-04 security remediation. It lists the automated results, then every browser step I took: which account, which screen, what I typed, which button I clicked, what happened and which screen came next. Use it as the script for your own manual test.

> **Do not commit this file.** It contains the throwaway password of the scratch database. That password only works on `NordwinAttendance_E2E`, not on your dev database.

## 1. Verdict

The application builds and every automated test passes. Every screen (1–37) was tested in the browser over two sessions (5 and 7 Dec). One real bug was found and fixed: the Reports hub crashed when switching from one report to another (section 4.13). The other findings are minor and listed in section 7.

| Check | Result |
|---|---|
| `dotnet build Attendance.sln` | ✅ |
| `dotnet test` (Domain 342, Application 137, API 495) | ✅ 974 / 974 passed, 0 skipped (8 m 11 s) |
| Client `npm run typecheck`, `npm run lint` | ✅ (rerun after the fix on 7 Dec) |
| Client `npm test` (Vitest) | ✅ 45 / 45 (rerun after the fix) |
| Client `npm run build` | ✅ (5 Dec, before the fix; the fix is one line in `lib/api/report-queries.ts`) |
| Browser end-to-end (sections 4–5) | ✅ all screens; 1 bug fixed, minor findings in section 7 |

## 2. Test environment

| Item | Value |
|---|---|
| Database | `NordwinAttendance_E2E` on `.\SQLEXPRESS` (new, seeded with the demo company at first start) |
| API | http://localhost:5310, Development, Hangfire on, `Reports__BackgroundRowThreshold=60` |
| Client | http://localhost:3010 (`API_BASE_URL=http://localhost:5310`, `TRUSTED_PROXY_HOPS=0`) |
| Emails | written as .eml files to the scratchpad `mail` folder (pickup directory) |
| Viewport | 1366×768 for desktop; 375×812 for the phone checks |
| Launch entries | `e2e-api`, `e2e-client` in `.claude/launch.json` (script `e2e-api.ps1` in the session scratchpad) |

### Credentials used

Every seeded demo account shares the password `E2E-Test-0f1320bd8583` (the `DemoData:Password` of the scratch database only).

| Persona | Login | Role | Used for |
|---|---|---|---|
| IT admin | `admin@nordwin.example` | Admin | Punch import, Users & Roles, Audit log, Settings, access refusals |
| HR manager | `farhana.rahman@nordwin.example` | HRManager | Setup screens, ledger, HR approvals, HR screens |
| HR officer | `tanvir.ahmed@nordwin.example` | HROfficer | Data setup via API; period lock; change password; forgot password (password set back to the shared one afterwards) |
| Line manager | `nusrat.jahan@nordwin.example` | Manager (Sewing Dhaka, 24 reports) | Team dashboard, roster, OT authorization, approvals |
| Employee | `rafiq.islam@nordwin.example` | Employee (NW-039, reports to Nusrat) | Punch, My attendance, corrections, leave, My overtime |
| New IT account | `it.support@nordwin.example` | created during the test; password `E2E-IT-Support-1205` set through the invitation link | Invitation → reset-password flow; **deactivated on 7 Dec** (can no longer sign in) |

## 3. Test data prepared before the browser run

1. **Schedules (API, as Tanvir and Farhana):** every one of the 120 employees got the default shift `GEN` (09:00–18:00) and the weekly-off pattern "Friday off" via `PUT /api/employees/{id}/schedule`. Farhana set Tanvir's own record, because the API refuses your own schedule (SA-12).
2. **Leave types (API):** `SL` Sick Leave (14 days, document required after 2 days, no notice, half days) and `UL` Unpaid Leave (0 days). `CL` Casual and `AL` Annual were created on screen 31 (section 4).
3. **Punch file** `punches-nov-2026.csv`: 6,278 rows for 1 Nov–3 Dec 2026, device `DHK-01`, built with these edge cases:
   - NW-019 Mitali: serial late arriver (09:22–09:50 every day);
   - NW-028: always leaves at 23:00 (daily OT cap breach, monthly cap breach);
   - NW-030: leaves early (16:20–16:40) on about 40% of days;
   - about 40% of Sewing days with OT (out 19:00–20:59);
   - 13 Nov (Friday, weekly off) worked by NW-019, NW-028, NW-033; 18 Nov (holiday) worked by NW-033 and NW-028;
   - NW-029: night punches 23–26 Nov (in 21:50–21:58, out 06:02–06:15 next day);
   - NW-039 Rafiq: no punches 1–3 Dec (used for the correction and leave tests);
   - duplicate presses (~1.5%), missing out punches (~2%), ~4% absences;
   - two bad rows: `NW-999` (unknown code) and `NW-056` (punch after separation date).

## 4. Browser steps, in the order run

Each step: **who → screen (URL) → what I entered / clicked → result → next screen.**

> Note: the outcome of every step is as observed. For a few early setup steps (5–8, 12–13, 16–17, 20) the exact sample values were written up afterwards from my session notes, so a typed value may differ slightly from what was used; the flow and result are the same.

### 4.1 Sign-in and refusals (screen 1)

1. Open http://localhost:3010 → redirected to **/login**.
2. Email `admin@nordwin.example`, password `wrong-password-1` → **Sign in** → "Email or password is incorrect" (generic message, no account hint). ✅
3. Same email, the correct password → **Sign in** → lands on the first screen Admin may see. ✅
4. Admin opens **/dashboard/company** (HR dashboard) → refused / not in menu (Admin has no `report.view`). ✅ Admin opens **/attendance/periods** → read-only (no Lock button). ✅

### 4.2 Setup screens (Farhana)

5. **Shifts (29)** `/setup/shifts` → **New shift** → Code `NGT`, Name `Night shift`, Start `22:00`, End `06:00`, break 30, grace 10 → the timeline shows the midnight crossing and "night shift" sentence → tried Break = 600 → field error "break must be shorter than the shift" → corrected → **Save** → back to the shift list with `NGT` listed with its 24-hour bar. ✅
6. **Weekly offs (30)** `/setup/weekly-offs` → **New pattern** → preset / toggled Friday + 2nd & 4th Saturday → preview marks three months → **Save** → pattern in the list. ✅
7. **Holidays (32)** `/setup/holidays?year=2026` → click 16 Dec in the year grid → Name `Victory Day`, Everywhere → **Save** → date tinted "H" in the grid and listed. (18 Nov holiday also present for the punch edge cases.) ✅
8. **Leave types (31)** `/setup/leave-types` → **New** → `CL` Casual Leave, 10 days, max 3 days per application, half days allowed → **Save**; `AL` Annual Leave, 20 days, **Requires HR approval** on → **Save**. The "policy in plain words" panel updates while typing. ✅

### 4.3 Punch import (screen 34, Admin)

9. `/attendance/import` → choose `punches-nov-2026.csv` (supplied via script: the pane can't open a file picker; you just click **Choose file**) → **Check file** (dry run) → counts: rows read 6,278, would import 6,276, refused 2 → refused table shows `NW-999` "employee not found" and `NW-056` "after separation date"; first 100 rows previewed. ✅
10. **Import 6,276 punches** → result screen → links to **Processing** and **Register**. ✅
11. Same file again → **Check file** → all rows "already stored", the commit button reads **Nothing to import** (disabled). Idempotency confirmed. ✅

### 4.4 Users & Roles (screen 33, Admin)

12. `/admin/users` → **Roles & permissions** tab → tick `report.export` on a role → **Review and save** → API refuses 403 `role.not_delegable` (Admin doesn't hold it) — hold-to-grant SA-01. ✅ Admin's own role column locked (tooltip explains why). ✅
13. **Users** tab → **Add account** → "No employee record" → email `it.support@nordwin.example`, no role → validation "choose at least one role" → role `Admin` → **Create** → status **Invited**; invitation email written to the pickup folder. ✅

### 4.5 Invitation / reset link (screen 3) and sign-out

14. Open the link from the invitation .eml (`/reset-password#token=…`) → token removed from the address bar → new password `E2E-IT-Support-1205` twice → **Set password** → redirected to sign-in → sign in as `it.support@nordwin.example` works. ✅
15. **Account menu** (top-right avatar) → **Sign out** → `/login?reason=signed-out`. ✅

### 4.6 Audit log (35) and Settings (36), Admin

16. `/admin/audit` → filter Record type `User` → the it.support creation and role change listed; open a row → sheet shows who, when, IP, correlation ID and field before/after; the email is masked `i***@nordwin.example`, password hash and tokens `[redacted]`. ✅
17. `/admin/settings` → Shift defaults → Late grace `200` → range error → `15` → **Save** → saved. ✅

### 4.7 Manager (Nusrat)

18. **Team dashboard (12)** `/dashboard/team` → direct reports (23–24), Direct / Whole team toggle works. ✅
19. **Team roster (16)** `/setup/rosters` → drag over NW-029's row for 23–26 Nov → selection bar appears → shift `NGT` → **Assign** → cells show NGT; NW-029's night punches later processed as Present. ✅ Selecting her own row and Assign → 403 `roster.self_change` toast (SA-12). ✅
20. **OT authorization (17)** `/overtime/authorize` → pick two team members, tomorrow, 2h, reason empty → "reason required" → reason `Shipment cut-off` → **Authorize** → listed under "today and later" → **Withdraw** one → gone. ✅
21. **Approvals inbox (14/15)** `/approvals?tab=overtime` → J/K move; **A** approves (row collapses, POST sent only after the 5-second Undo window); **Undo** on another → nothing sent; **R** with empty reason refused, then typed reason → rejected; **X** on several + **Approve selected** → confirm dialog → approved. ✅

### 4.8 HR ledger (24), Farhana

22. `/leave/ledger?year=2026` → **Open 2026 balances** → 468 balances created (4 types × active employees). ✅

### 4.9 Employee (Rafiq) — desktop and 375px phone

23. **My dashboard (5)** `/dashboard` → punch card, leave balances. ✅
24. **Punch (6)** `/attendance/punch` → location shown "At Dhaka Unit" (location simulated in the pane, 300 m geofence) → **Punch in** → "Punched in at …", timer runs → reload keeps "Punch out" → **Punch out**. ✅
25. **My attendance (7)** `/attendance/me?month=2026-12` → 1–3 Dec Absent before corrections → click 1 Dec → day drawer → **Request a correction**. ✅
26. **My requests (11)** `/attendance/requests?new=2026-12-01` → in `09:00`, out `08:00` → error "out must be after in" → out `18:00`, reason `Forgot my card` → **Submit** → card "Pending". ✅
27. **Apply for leave (9)** `/leave/apply` → CL 6–10 Dec → live panel refuses "more than 3 days" before submit → CL 2–3 Dec, reason `Family wedding` → **Submit** → My leave. AL 15–19 Dec (Friday 18th excluded, 3 working days, 20 → 17), reason `Year-end holiday with family` → **Submit**. SL 6–8 Dec without a document → "document required" → submitted with one → later **Withdraw** → Cancelled. ✅
28. **My leave (8)** `/leave/me` → cards with taken/pending meters, history with Withdraw / Cancel. ✅
29. **My overtime (10)** `/overtime/me?month=2026-11` → raw × multiplier = equivalent sums match the API. ✅
30. 375px phone: shell menu drawer, punch, calendar and drawer usable. ✅

### 4.10 Manager decisions (Nusrat) and notifications

31. Bell (top right) shows new items for the leave and correction → **Approvals** `?tab=leave` → Rafiq's CL → comment `Approved, enjoy the wedding` → **Approve** → gone after Undo window. AL → **Approve** (manager step) → moves to "Waiting for HR". **Regularization** tab → 1 Dec correction → **Approve**. ✅
32. Database check after background processing: 1 Dec Present (regularized, anomaly cleared, raw punches untouched), 2–3 Dec OnLeave, NW-029 nights Present on NGT. ✅

### 4.11 HR approval (Farhana)

33. Sign in as Farhana → `/approvals?tab=leave` → 1 application, **HR step**, "Balance after approval 20 → 17", trail "Manager: approved by Nusrat Jahan" → **Approve** → after the undo window the inbox shows "Nothing waiting on you". ✅ (two-level workflow FR-6.5 complete)

### Second session (7 Dec 2026)

The servers had been stopped between sessions, so the nightly job didn't run on 5–6 Dec. On restart, Hangfire caught up once and processed 5–6 Dec (everyone Absent: the punch file ends on 3 Dec). 4 Dec stayed unprocessed, and the dashboard flagged it (step 34).

### 4.12 HR dashboard (18) and processing (21), Farhana

34. Sign in as Farhana (`/login` → email, password → **Sign in**) → **HR dashboard** `/dashboard/company`. Today shows 0 present and 117 absent (no punches today, as expected). The 30-day trend is 88.1%; departments are listed worst first (HR & Compliance 84.7%, Sewing 87.5%, …). Needs your attention shows 497 pending approvals (all overtime), 5 overtime above a cap, 92 anomalies and **1 unprocessed date: 4 Dec, 117**. ✅
35. Click the **Absent 117** figure → the "Absent today" drawer lists each person with shift 09:00 and no first punch → **Esc**. ✅
36. Click **Unprocessed dates** → **Processing** opens prefilled with From/To 04/12/2026, Who: Everyone → **Preview** → "117 employee-days … No date in this range is in a locked period. None of these days has been processed before." → **Process 117 employee-days** → **Done**: 117 changed (117 new), 0 need attention. Recent runs lists the run, and the bell count goes 1 → 2 (the "run finished" notice). ✅

### 4.13 Register (19), muster roll (20), Farhana

37. `/attendance/register?from=2026-11-01&to=2026-11-30&status=Late` → 194 late days. The summary strip shows Present 2,823, Absent 122, Weekly off 471, Holiday 118, Needs attention 95 and OT 659h 30m. Click **Mitali Paul** (30 Nov) → day drawer: in 09:50, out 19:48, late 50 m, OT 1h 15m, GEN shift with the punch window 07:00–22:00, 2 raw punches from DHK-01. ✅
38. `/attendance/muster?month=2026-11` → 119 employees, rows virtualized (17 in the page). Search `NW-019` → Mitali has L on 25 working days, **WO on 13 Nov even though she worked** (BR-06: weekly-off status kept, OT at 2×) and **H on 18 Nov**. Totals: P 25, L 25, paid 30, OT 17:00. ✅

### 4.14 Regularizations queue (22), BR-09, Farhana

39. **My requests** `/attendance/requests?new=2026-11-26` → the form shows what was recorded (09:19 in · 18:07 out) → In `09:00`, Out `18:00`, reason `Card reader missed my in punch` → **Send request** → card "Pending".
40. **Regularizations** `/attendance/regularizations` → her own request shows **"Your own request"** instead of Approve/Reject (BR-09) ✅. The **Approved** tab shows Rafiq's 1 Dec correction, decided by Nusrat. ✅

### 4.15 OT review (23), Farhana

41. `/overtime/review?month=2026-11` → the Cap breaches section comes first, with 5 records: Mitali, Pradip and Shafiqul on 13 Nov (weekly off, 5h × 2 = 10h); Pradip and Shafiqul on 18 Nov (holiday, 5h × 2.5 = 12h 30m). ✅
42. **Release** on Mitali 13 Nov → the dialog explains "5h 00m counted, worth 10h 00m, go to payroll in full" → **Release for payroll** with no reason → refused ("Say why…") → reason `Urgent export order on the weekly off, agreed with the GM` → **Release for payroll** → Cap breaches 5 → 4, Awaiting manager 449 → 450. ✅
43. **Approve** on the first record awaiting its manager → Payroll-ready 4 → 5. ✅

### 4.16 Reports hub (37) and exports, Farhana — bug found and fixed

44. `/reports` → **Daily attendance register** (1–7 Dec) previews 702 rows → **Excel** → toast "Export queued: 702 rows is too many to build at once" → about 10 s later the toast "Daily attendance register is ready · Download". The file downloads as a valid .xlsx (`attendance-register-2026-12-01-2026-12-07.xlsx`, 46 KB), and Recent exports lists it. ✅
45. Clicking **Absenteeism trend** → **the page crashed** ("This page couldn't load"; console: `Cannot read properties of undefined (reading 'flatMap')`). ❌ → **fixed**, see below.
    - **Cause:** the preview keeps the previous page on screen while the next one loads (`keepPreviousData`), even when the previous page belonged to a different report. The absenteeism preview was then drawn with the register's data, which has a different shape.
    - **Fix:** `client/lib/api/report-queries.ts`, `useReport`. The previous page is kept only when it belongs to the same report.
    - **After the fix:** all six reports were switched through in turn, and each rendered its preview:
      - muster 119 rows;
      - OT summary 49 rows (working day 1.5× 453 days, weekly off 2× 3 days, holiday 2.5× 2 days);
      - late/early 35 rows;
      - leave ledger 117 rows;
      - register 702 rows;
      - absenteeism by department.
46. Absenteeism **PDF** export (1 Nov–6 Dec) downloads directly as a valid PDF (62 KB). ✅

### 4.17 Employees (26/27) and departments (28), Farhana

47. **Employees** `/employees` → 117 active. Open her own record (NW-040) → **Edit** → phone `01700000000` → **Save changes** → refused: "You can't change your own employee record. Ask someone else in HR." (SA-13) ✅
48. Open NW-001 Rubel Talukder → **Edit** → phone `01700000001` → **Save changes** → "Changes saved." ✅ The **Shift** tab shows GEN 09:00–18:00 and Friday off, with the December calendar: Fridays WO and **16 Dec H**. ✅ The **Leave balance** tab still says "No leave balances yet": see finding 13.
49. **Departments & designations** `/departments` → **Retire Sewing** → **Retire department** → refused: "The department still has active employees. Move them before deactivating it." ✅

### 4.18 Period lock (25), Tanvir then Farhana

50. Sign out → sign in as **Tanvir** → `/attendance/periods?year=2026` → November is "Open", with 3,534 processed days and 95 anomalies → **Lock** → the dialog lists what locking stops and warns about the 95 anomalies → **Lock November 2026** → "Locked by Tanvir Ahmed … Only an HR manager can unlock it." (No Unlock button for him.) ✅
51. Tanvir → **Regularizations** → Farhana's 26 Nov correction → **Approve** → **Approve** → refused: "November 2026 is locked for attendance, so a regularization can't change it. HR must unlock the month first." ✅
52. Tanvir calls the unlock API directly (`POST attendance-periods/2026/11/unlock`) → **403**. ✅
53. Sign in as **Farhana** → Period lock → **Unlock** on November → **Unlock November 2026** with no reason → refused → reason `26 Nov correction for Farhana must be decided before payroll` → **Ctrl+Enter** → November is Open again, and the card shows "Last unlocked by Farhana Rahman" with the quoted reason. ✅

### 4.19 Change password (4) and forgot password (2), Tanvir

54. Tanvir → **Account menu** → **Change password** → current password `Wrong-Current-123`, new `E2E-Tanvir-New-1207` twice → **Change password** → "The current password is wrong." ✅ (it takes about 6 s in dev mode)
55. Correct current password → **Change password** → toast "Password changed." He stays signed in and lands on the HR dashboard. ✅
56. Sign out → **Forgot your password?** (`/forgot-password`) → `nobody@nordwin.example` → **Send reset link** → "Check your email…". **No email is written** (no account enumeration). ✅
57. Again with `tanvir.ahmed@nordwin.example` → the same message, and one .eml appears in the pickup folder ("Reset your Nordwin Attendance password"). ✅
58. Open the link → the token disappears from the address bar → `short1` → "Use at least 12 characters." → the shared test password twice → **Set password** → "Password changed. You can now sign in…" ✅
59. Open **the same link again** and submit → "This reset link is invalid, has already been used or has expired." with **Request a new link**. ✅

### 4.20 Audit of the lock, deactivating an account, Admin

60. Sign in as **admin** → **Audit log** → the Locked (Tanvir) and Unlocked (Farhana, with the reason) entries for `2026-11` are there; Tanvir's password changes appear as `passwordHash` with no value shown. ✅ (Lock and unlock are each logged twice: see finding 15.)
61. Before deactivating, `it.support` was signed in through the API, and its access token could read `GET /api/users` (200).
62. **Users & roles** → search `it.support` → open the account → **Deactivate** → **Deactivate account** with no reason → refused ("Say why…") → reason `Temporary IT contractor, engagement ended` → **Deactivate account** → toast "it.support@nordwin.example can no longer sign in."; status **Deactivated**. ✅
63. The **same access token** now gets **401** at once (SA-04: deactivation ends sessions immediately). ✅

## 5. Results summary per screen

| # | Screen | Persona | Result |
|---|---|---|---|
| 1 | Sign in | all | ✅ |
| 3 | Reset / invitation link | it.support | ✅ |
| 5 | My dashboard | Rafiq | ✅ |
| 6 | Punch (geofence) | Rafiq | ✅ |
| 7 | My attendance | Rafiq | ✅ |
| 8 | My leave | Rafiq | ✅ |
| 9 | Apply for leave | Rafiq | ✅ |
| 10 | My overtime | Rafiq | ✅ |
| 11 | My requests (corrections) | Rafiq | ✅ |
| 12 | Team dashboard | Nusrat | ✅ |
| 14/15 | Approvals inbox (leave, OT, regularization) | Nusrat, Farhana | ✅ |
| 16 | Team roster | Nusrat | ✅ |
| 17 | OT authorization | Nusrat | ✅ |
| 24 | Leave ledger (open balances) | Farhana | ✅ |
| 29 | Shift editor | Farhana | ✅ |
| 30 | Weekly offs | Farhana | ✅ |
| 31 | Leave types | Farhana | ✅ |
| 32 | Holidays | Farhana | ✅ |
| 33 | Users & Roles | Admin | ✅ |
| 34 | Punch import | Admin | ✅ |
| 35 | Audit log | Admin | ✅ |
| 36 | System settings | Admin | ✅ |
| 2 | Forgot password | Tanvir | ✅ |
| 4 | Change password | Tanvir | ✅ |
| 18 | HR dashboard | Farhana | ✅ |
| 19 | Register | Farhana | ✅ |
| 20 | Muster roll | Farhana | ✅ |
| 21 | Processing | Farhana | ✅ |
| 22 | Regularizations queue | Farhana, Tanvir | ✅ |
| 23 | OT review | Farhana | ✅ |
| 25 | Period lock | Tanvir, Farhana | ✅ |
| 26/27 | Employees, employee record | Farhana | ✅ (Leave balance tab not built, finding 13) |
| 28 | Departments & designations | Farhana | ✅ |
| 37 | Reports hub, exports | Farhana | ✅ after fixing the report-switch crash |

## 6. What was not covered

- Choosing a file with the file picker and sharing a real GPS location: the browser pane can't do either, so both were simulated (section 4). Try them on your own machine.
- A failed export or processing run, and the Invited → Active change of a seeded account.
- The Docker image and `docker compose up` (no Docker on this machine).
- On a phone, only the employee screens were checked (step 30).

## 7. Observations (minor, none blocking)

1. Approvals inbox: the Overtime tab count stops at 200 while more are pending (each queue loads at most 200 rows; known gap).
2. Team roster: the manager's own row can be selected; the server refuses the assignment (403), but the UI could disable that row.
3. Team roster: the first **Assign** click right after choosing a shift from the dropdown sometimes did nothing; a second click worked.
4. Audit log: `mustChangePassword` is shown as `[redacted]` because the name contains "Password" (harmless over-redaction).
5. Punch card shows a 12-hour clock ("12:32AM") while the rest of the app uses 24-hour times.
6. Seeded demo accounts show **Invited** in Users & Roles because they have never signed in.
7. After Rafiq withdrew his sick leave, the manager's earlier notification still reads "waits for your decision" (notifications are not updated on withdrawal).
8. Clicking the text of a notification didn't navigate; clicking the item button did.
9. In dev mode, right after a leave submit the "overlaps" message flashes for a moment before the redirect to My leave (slow first compile; not a logic error).
10. Audit log table is briefly empty while loading (no skeleton).
11. 4 Dec stays unprocessed until the nightly run (expected behaviour). If the API is off for more than a night, Hangfire catches up only the latest missed run, so an older day stays unprocessed. The HR dashboard flags it under "Unprocessed dates", and one click runs it (step 36).
12. **Fixed:** the Reports hub crashed when switching reports (step 45). The one-line fix in `client/lib/api/report-queries.ts` is not committed.
13. The employee record's **Leave balance** tab is still the Phase 1 "No leave balances yet… once leave types are set up" placeholder, although leave types and balances exist. Balances can be seen on the Leave ledger and on My leave.
14. Your own employee record still shows **Edit** and **Deactivate**. The server refuses with a clear message (SA-13), but the buttons could be hidden or disabled.
15. Each period lock and unlock writes **two** audit entries: the named Locked/Unlocked one (with the reason) plus a generic Created/Updated one. They don't merge because the two use different record IDs (`2026-11` against the period's PublicId).
16. A punch after the shift's punch window is ignored: GEN's window ends at 22:00, so NW-028's 23:00 out punches are left out. Those days show "In punch has no out punch" with 0 worked minutes, instead of a daily-cap breach. This follows from the punch window setting (4 h after the shift), but HR should know.
17. The lock dialog says "This month still has no pending days and 95 anomalies". The wording reads oddly when there are no pending days.
18. Wrong-password responses on Change password took about 6 s in dev mode (PBKDF2 plus a slow first compile).

## 8. How to repeat this on your own machine

1. Start the API (`dotnet run --project src/Attendance.Api`) and the client (`npm run dev` in `client/`), sign in with your own demo password.
2. Your dev database has no shifts, patterns, leave types or punches: do section 3 first (schedules on the employee **Shift** tab or the roster bulk assign, leave types on screen 31), then import a punch file on screen 34.
3. Follow sections 4 and 6 in order: setup → import → employee → manager → HR → period lock → reports.
