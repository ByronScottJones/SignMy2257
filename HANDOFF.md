# Handoff

## Status

- Updated: 2026-11-28T22:33:03Z
- In flight: step 2 of H-3 (plans, payments, and limits) is written but its
  behavior is untested. See In progress.
- Verified 2026-11-28 on macOS arm64, or earlier where noted by the branch history:
  - Build: no errors.
  - Tests: 126 unit and 358 integration tests passed, none of them covering
    plans, payments, or limits. Warnings have not been sent
    through a real SMTP server.
  - Chrome on a desktop, with made-up data: account deletion, manual deletion,
    company closing with cancellation and confirmation, the administrator
    production and warning pages, a delivered warning email, automatic deletion,
    and restoring a closed company with the commands. Dates and warning status
    were changed in the database to reach those states. ZIP contents were read
    inside the browser; no ZIP was saved and opened. Phone width and dark mode
    were not checked on these pages.
  - Whitespace formatting and Markdown lint passed.
  - Chrome on a desktop: administrator company search, suspension, the owner's
    company, member, production, and performer pages while suspended, the dead
    performer link, the suspension email written to a file, and restoring.
  - Chrome on a desktop: photo adjustment, drawn signature, and submission.
  - A generated PDF was inspected visually, and macOS Vision read its QR code.
    The signed-out record page was checked over HTTP.
  - Review, rejection, resubmission, and change flags are covered by automated
    tests only.
  - Chrome on a desktop: accepting and declining browser storage; the photo page
    upload confirmation and unsaved adjustment warning; the performer form
    checks, locked signature box, and a submission; saving photos, applying them
    to a form, and the performer record list; the contact grid (edit, save,
    confirmed delete, and its stacked layout in a window about 400 pixels wide); and the
    redirect to the moved security page; and, in light mode at that width, the
    details form, review page, going back with details kept, addendum, drawn
    signature, and submission. No PDF holding an addendum was inspected visually.
- CI passed on 2026-11-28: Linux build, 111 unit and 287 integration tests with
  none skipped, full `dotnet format`, Markdown lint, and amd64 and arm64 image
  builds (built, not run). Code scanning reported no open alerts.
- Confirmed by the owner on earlier branches: passkeys and authenticator codes
  in a real browser, the production form, a full `dotnet format` check, and an
  arm64 image build.

## Resume here

Continue step 2 of H-3 on `feature/plans`, which is stacked on
`feature/admin-companies`. Start with the tests listed under In progress.

```bash
dotnet test SignMy2257.slnx
```

Starting the application with old development data queues deletion warnings for any
production within 30 days of its date.

To try the current work, run the application, create a new invitation, open it
in a private window, add photos, enter details, sign, and submit. Then choose
"View record" on the production's performers page. Use made-up details and test
pictures only. Starting the application applies pending database migrations
after copying the database to `Data/backups/`. No application or test server was
left running by the agent.

```bash
dotnet run --project src/SignMy2257.Web
```

## In progress

Step 2 of H-3. Written, building, and with the `AddCompanyPlans` migration: tier
limits (`/admin/plans`), overrides, payments and revocation on the administrator
company page, the plan and usage section on the company page, and enforcement in
`PlanService` and its callers. Closure SQL includes the new company tables.

Remaining:

1. Unit tests for `Core/Plans.cs`: limit, amount (999.99 maximum), date, and
   paid-through parsing and edges.
2. Integration tests: each limit refused with its message; lowered limits and
   expiry keep data readable; paid, expired, revoked, and overridden companies;
   storage full still accepting a submission on an issued link; member limit with
   pending and repeated invitations and at acceptance; administrator validation
   and access; the member plan view; closure and restore keeping overrides and
   payments.
3. Confirm that every limit message reaches its page, including restoring a
   production and requesting resubmission.
4. Try the new pages in a browser. The override form has a checkbox and a value
   per limit; check that it reads well.
5. Update REQ-PLAN-9 to say the limit applies once it is reached (the code
   refuses at or over it), then the verification and changelog entries.

Email limits are editable and shown, but nothing counts messages until step 4,
so no monthly email usage appears.

## Outstanding work

In priority order. Owner of every item: Byron Scott Jones.

| ID | Work | Reason | Done when | Blocked by | Updated |
| --- | --- | --- | --- | --- | --- |
| H-7 | Verify the foundation: run the container images, Compose deployment, passkeys in the other supported browsers, real SMTP delivery, keyboard and screen reader review, HEIC from real phones | Not yet run | The manual checks are recorded | Nothing | 2026-11-28T14:16:00Z |
| H-8 | Finish checking the pages: a real phone at 320 to 400 pixels, touch dragging of crop corners, touch signing, the producer's record and review pages, the profile pages, other browsers, keyboard and screen reader review, saved ZIP files opened from disk, and the deletion, closing, and warning pages at phone width and in dark mode | Checked only in Chrome on a desktop | REQ-UI-4, REQ-IMG-8, REQ-SIG verified on those devices | Nothing | 2026-11-28T19:27:59Z |
| H-17 | Have a lawyer review the statements in `src/SignMy2257.Core/Statements.cs` the storage request, and performer addenda; the data handling statement does not yet mention addenda or the 24 hours unsigned details are kept; then change the statement version and remove the "still being built" notice on the performer pages | Owner decision (D-29): no real data before this | Reviewed wording is in the application | The owner arranging the review | 2026-11-27T22:55:34Z |
| H-3 | Plans, email, and administration, remaining steps: (2) plans, payments, and limits, (3) opt-out and message log (H-10), (4) emailed invitations, reminders, and completion notices. The owner agreed the rules on 2026-11-28 | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | Nothing | 2026-11-28T20:10:40Z |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | Nothing | 2026-11-28T18:52:06Z |
| H-5 | Launch: restore drill, privacy policy, terms, legal review, accessibility and load checks | Real data | Section 11 of `ENGINEERING.md` passes | H-3, H-4 | 2026-11-27T18:16:19Z |
| H-10 | Build message opt-out as step 3 of H-3. SMS is not yet in scope | Requested by the owner; needed before invitations are emailed | REQ-MSG-7 verified | H-3 step 2 | 2026-11-28T20:10:40Z |
| H-16 | Close gaps with the project guidance: run Prettier and ESLint on the scripts and add tests for them; add tests that fail when text quoted in `ENGINEERING.md` drifts and when `CHANGELOG.md` holds git facts, with a command that prints those facts; comment or remove null-forgiving operators. The owner approved Prettier reformatting as a separate change | `agents/` rules not met | Each check runs in CI and passes | Nothing | 2026-11-27T22:55:34Z |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | Nothing | 2026-11-28T18:52:06Z |

## Decisions needed

Owner: Byron Scott Jones. The agent chose these; confirm or change them.

- Storage full blocks new performers, new or reissued links, and resubmission
  requests, but not member invitations, which store no records.
- Restoring an archived production counts against the active production limit.
- A suspended company can still edit company and production details, its pending
  member invitations cannot be accepted, and restoring it sends no email.

## Known issues, risks, and unverified areas

Updated: 2026-11-28T22:33:03Z.

- Do not use real data yet: the statements are unreviewed.
- The wording of the storage request has not had legal review. Include it with
  the statements, privacy policy, and terms.
- Declining relies on `Clear-Site-Data` to remove download receipt cookies; a
  browser that ignores it keeps them until the browser closes.
- A new invitation link after a rejection is not emailed; the producer copies it
  (H-3).
- A performer who submits without signing in and misses the 30-minute download
  cannot get a copy later; the producer can download it.
- Files that nothing refers to are removed a day later. Restoring a database
  older than its files therefore loses the newer files (D-33).
- A QR code holds the public base URL. Real records must be made with
  `https://signmy2257.com` (D-22), which must then keep serving them. DNS, the
  certificate, and a deployment at that address have not been set up or checked
  here.
- Anyone holding a record's code or link sees the production title, date, and
  primary producer (D-21). Cover this in the privacy policy and statement review.
- The QR code has not been scanned with a phone camera or from paper.
- Chinese, Japanese, Korean, right-to-left scripts, and emoji are refused,
  because the record font cannot print them correctly.
- KillerPdf.Engine is young and changes often (its license changed from GPL-3.0
  to MPL-2.0 in 1.9.5). Check the license before upgrading. The font is read
  from resources inside the package; a test fails if they move.
- Images are processed one at a time and need about 1 GiB of free memory.
  Behavior under many simultaneous uploads is unmeasured.
- The Linux container images build in CI but have not been run since photo
  editing and PDF generation were added.
- HEIC decoding is tested with a generated file only (H-7).
- Legal review is needed for the retention period, the drawn signature, the
  form content, privacy obligations, and the effect of court rulings on 2257.
- The performer form checks run in the browser repeat some server rules, so a
  rule changed in `Performers.cs` must also be changed in `readiness.js`.
- The browser checks have no automated tests.
- The 90 percent coverage target for core rules has not been measured.
- `dotnet list package --vulnerable` hangs in the macOS command sandbox; the
  restore audit still fails the build on high severity advisories.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.
- Review status is not part of the PDF, so downloaded copies do not show it.
- The logo is a raster crop of artwork supplied by the owner (550 by 480). A
  vector original would be sharper at large sizes; its usage rights were not
  checked.
- Passkeys have not been tried since the security page moved to
  `/profile/security`.
- `LICENSE` holds the MIT text under the prototype's heading, which names an FBI
  form, and names no copyright holder; GitHub does not recognize it as MIT.
- Unsigned details are held for up to 24 hours after the last `Continue`; hourly
  cleanup removes them.
- After an account is deleted, another signed-in browser lasts up to 5 minutes,
  and a form it submits then can fail with an error.
- Preparing a closure builds the whole ZIP while the owner waits; large
  companies may exceed a proxy timeout. This is unmeasured.
- Closure files keep what an administrator or retention deletes after they were
  made, until the owner cancels or the files expire. A confirmation is refused.
- A closed company's files cannot be read by the operator without restoring it.
- Restore is tested on the current schema only; a later migration adding a
  required column would need old restore scripts handled by hand.
- Daily backups copy closure folders too, so removed records stay in backups for
  up to 14 days.
- Deletion depends on email: with SMTP broken, expired productions are kept
  until a final warning is delivered.
- The administrator company search reads every company and matches in memory;
  this is unmeasured with many companies. The production list has no search.
- A suspension is not shown in the downloaded records, and restoring a company
  does not email its owners.
- Storage use is measured by reading the size of every record file of a company
  each time it is needed; this is unmeasured for large companies.
- Saved performer images will be held with no expiry; cover this in the privacy
  policy.

## Environment and access notes

Updated: 2026-11-28T22:33:03Z.

- The owner pushes, or asks for a push; the agent's permission check blocked its
  push on 2026-11-28.
- The GitHub repository is public by the owner's decision (2026-11-28, MIT
  licensed). The owner accepts the commit email address (confirmed 2026-11-27).
- Development data and the development master key are in `Data/` (ignored by
  Git). Deployment secrets are read from files in `secrets/` (ignored by Git).
- The official domain is `signmy2257.com`; deploy with
  `SIGNMY_DOMAIN=signmy2257.com`.
- The owner may self-host the SMTP server.
- In the macOS command sandbox, build with `-m:1`; set
  `DOTNET_hostBuilder__reloadConfigOnChange=false` to run the application there.
  Full `dotnet format` and Docker do not run in it; check formatting with
  `dotnet format whitespace . --folder --exclude '**/Migrations/**'`.
- In that sandbox, point `DOTNET_CLI_HOME`, `NUGET_PACKAGES`, and
  `NUGET_HTTP_CACHE_PATH` into the temporary directory, set
  `MSBUILDDISABLENODEREUSE=1` and `DOTNET_CLI_USE_MSBUILD_SERVER=0`, and pass
  `--disable-build-servers`.
- Add a migration after building: `dotnet-ef migrations add <Name>` with
  `--project` and `--startup-project` both `src/SignMy2257.Infrastructure`,
  `--output-dir Persistence/Migrations`, and `--no-build`. The installed tool is
  older than the runtime and warns when it differs.

## Cleanup debt

Updated: 2026-11-28T22:33:03Z.

- `Data/` mixes current development data with folders left by the prototype. Keep
  `dev-master.key`, `signmy2257.db`, `files/`, `keys/`, `backups/`, and
  `dev-mail/`: without the key the stored records cannot be read.
- `logs/`, `bin/`, `obj/`, `wwwroot/`, and `appsettings.Development.json` in the
  repository root are ignored prototype leftovers.
- A Git stash holds prototype edits made before the rebuild.
- `ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`, and `assets/`
  are untracked and have been left as they are.
- Temporary browser test instances, with made-up data only, are in the agent
  session's scratch folder. Their servers are stopped.
- Branches merged into `main` still exist locally and on GitHub. The owner asked
  for them to be deleted; the agent's safety check blocked it. List them with
  `git branch -a --merged origin/main` and delete them by hand, keeping `main`.
