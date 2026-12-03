# Handoff

## Status

- Updated: 2026-12-03T21:44:11Z
- In flight: none.
- Verified 2026-11-30 on macOS arm64, or earlier where noted by the branch history:
  - Build: no errors or warnings.
  - Tests: 217 unit, 547 integration, and 51 script tests passed. No message has
    been sent through a real SMTP server.
  - Chrome on a desktop, light mode, after the tooling changes: sign-in, a
    refused passkey, registration, password reset, authenticator sign-in,
    company and production saves, an invitation, both photo uploads, cropping and
    its warnings, the form checks, signing, marking reviewed, a profile contact,
    email settings, and a refused company limit. Other producer, profile, and
    administrator pages were only loaded. Real passkeys and touch were not tried.
  - Chrome on a desktop, light mode: choosing combined email, a time, and a time
    zone. The combined email itself is covered by automated tests only.
  - Chrome on a desktop, light mode: accepting a co-producer invitation, and the
    co-producer page as a co-producer and as the primary owner. Inviting,
    leaving, removing, and the read-only record pages are covered by automated
    tests only.
  - Chrome on a desktop, dark mode: the email settings tab, the administration
    warning, and the refused email list. Saving a limit in the browser and the
    completion notice are covered by automated tests only.
  - Chrome on a desktop, light mode: inviting by email, the delivery tag,
    reminders up to the daily limit and its refusal, and the month's count on the
    company page. Resubmission by email, completion notices, and the monthly
    limit refusal are covered by automated tests only.
  - Chrome on a desktop, light mode: confirming an opt-out from a suspension
    email, the result page, an invalid link, and an administrator removing the
    block. Opting out without accepting cookies is covered by automated tests
    only.
  - Chrome on a desktop, dark mode: saving the plan limits, recording and
    revoking a payment, saving and clearing an override, the owner's plan
    section, and the refusal to create a production. Other refusals are covered
    by automated tests only.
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
- CI runs only when started by hand (D-65). It was started on 2026-11-30 for the
  notice fix and updated action versions and passed: .NET tests, script checks,
  Markdown lint, and image build. Code scanning also passed. The notice fix was
  not checked in a browser.
- Confirmed by the owner on earlier branches: passkeys and authenticator codes
  in a real browser, the production form, a full `dotnet format` check, and an
  arm64 image build.

## Resume here

Take the next item under Outstanding work with the owner. H-7, H-8, and H-5 need
the owner's devices, services, or legal review for much of their work; H-6 can
start without them. To run CI for a branch:
`ghx workflow run CI --ref <branch>`.

```bash
dotnet test SignMy2257.slnx
```

Starting the application with old development data queues deletion warnings for any
production within 30 days of its date. To try the current work, run the
application, create a new invitation, open it in a private window, add photos,
enter details, sign, and submit. Then choose "View record" on the production's
performers page. Plan limits are at `/admin/plans`. Use made-up details and test
pictures only. Starting the application applies pending database migrations
after copying the database to `Data/backups/`. No application or test server was
left running by the agent.

```bash
dotnet run --project src/SignMy2257.Web
```

## In progress

None.

## Outstanding work

In priority order. Owner of every item: Byron Scott Jones.

| ID | Work | Reason | Done when | Blocked by | Updated |
| --- | --- | --- | --- | --- | --- |
| H-7 | Finish verifying the foundation: passkeys in the other supported browsers, real SMTP delivery through the provider that will be used (the application has been run against Mailpit with STARTTLS, a login, and certificate checking, in a test stack on the owner's machine outside the repository; see the known issues), keyboard and screen reader review, and HEIC from real phones. The container image and the Compose deployment have been run (see the known issues) | Not yet run, and these need real browsers, devices, and a mail server | The manual checks are recorded | A person with those browsers, devices, and a mail server | 2026-12-03T21:44:11Z |
| H-8 | Finish checking the pages: a real phone at 320 to 400 pixels, touch dragging of crop corners, touch signing, the producer's record and review pages, the profile pages, other browsers, keyboard and screen reader review, saved ZIP files opened from disk, the deletion, closing, and warning pages at phone width and in dark mode, and the plan pages at phone width and in light mode | Checked only in Chrome on a desktop | REQ-UI-4, REQ-IMG-8, REQ-SIG verified on those devices | Nothing | 2026-11-28T22:50:09Z |
| H-20 | Send administrators an instant notification through [Pushover](https://pushover.net/api) as soon as an event happens: honeypot hits above an adjustable threshold, and problems with producer and company account creation, deletion, and payment. Producers keep email until SMS is enabled | Administrators only learn of events by email | Each of those events posts to `https://api.pushover.net/1/messages.json` within seconds, to a configured group key; failures, including a 429 at the monthly limit, are retried and logged; a daily cap keeps the free quota of 10,000 messages a month from being used up; messages hold no personal data (REQ-SEC-5) and fit 1,024 characters; the app token and group key are kept as configuration or secret files and never in the repository; hits are already logged (`logs/honeypot.log`) but not counted, so the counting per address is part of this item; the honeypot threshold is two settings, by default 10 hits from one address in 10 minutes, with one message per address per window | Nothing | 2026-12-03T15:20:00Z |
| H-24 | Finish checking, on a deployment behind Cloudflare, that the visitor's real address reaches the application with the repository's `Caddyfile` and `cloudflare-ips.caddy`. A first test ran through a Cloudflare tunnel (`cloudflared`, then Caddy, then the container image, from Podman) with a test `Caddyfile` that trusted only the `cloudflared` container: the honeypot log named the visitor's address, a forged `X-Forwarded-For` through Cloudflare was ignored, and forged `CF-Connecting-IP` and `X-Forwarded-For` sent straight to Caddy were ignored. Cloudflare itself refused a client-set `CF-Connecting-IP` with a 403. That test does not use Cloudflare's published ranges, so `caddy validate` has since passed on the real `Caddyfile` with the ranges file, so what remains is sending a request from Cloudflare's edge to a Caddy with a public address over HTTPS. The test tunnel `signmy2257-test`, the DNS record `tunnel-test.signmy2257.com`, and the stopped containers of the test remain and should be deleted when no longer wanted | Behind Cloudflare the visitor's address is otherwise lost, and the per-address rate limit (REQ-SEC-7) would count all visitors together | A request from Cloudflare's published ranges to the real `Caddyfile` shows the visitor's address, not Cloudflare's, in `logs/honeypot.log` and as the rate-limit key; a forged `CF-Connecting-IP` or `X-Forwarded-For` sent straight to Caddy does not; any needed correction is made; the test tunnel and DNS record are deleted | A deployment with a public address to test with | 2026-12-03T19:56:17Z |
| H-23 | Ban repeat honeypot visitors from `logs/honeypot.log`, and rotate that file on the host. Behind Cloudflare the host firewall sees only Cloudflare's addresses, so a firewall ban would block the wrong address; the ban must be made at Cloudflare instead, for example with fail2ban's Cloudflare action or a Cloudflare rule. Add the filter, jail, rotation, and Cloudflare credentials handling (never in the repository), and describe them in `DEPLOYMENT.md` | Repeated probes should be blocked before they reach real pages | A hit from a test address is banned at Cloudflare by fail2ban on the host; the filter, jail, rotation, and log path are documented | H-24, and a host running fail2ban | 2026-12-03T15:30:55Z |
| H-17 | Have a lawyer review the statements in `src/SignMy2257.Core/Statements.cs` the storage request, and performer addenda; the data handling statement does not yet mention addenda or the 24 hours unsigned details are kept; then change the statement version and remove the "still being built" notice on the performer pages | Owner decision (D-29): no real data before this | Reviewed wording is in the application | The owner arranging the review | 2026-11-27T22:55:34Z |
| H-5 | Launch: restore drill, privacy policy, terms, legal review, accessibility and load checks | Real data | Section 11 of `ENGINEERING.md` passes | Nothing | 2026-11-27T18:16:19Z |

## Decisions needed

- Whether the application should keep checking the SMTP server's certificate for
  revocation. It does, which is the default of the mail library, and it refuses a
  certificate that has no CRL distribution point (see the known issues). Keeping
  the check is stricter but can stop all email with a server whose certificate
  lacks one; turning it off (`CheckCertificateRevocation`) lets a revoked
  certificate through. Check the real provider's certificate first.

## Known issues, risks, and unverified areas

Updated: 2026-12-03T21:44:11Z.

- Do not use real data yet: the statements are unreviewed.
- The change that makes Caddy trust Cloudflare's ranges has run only through a
  Cloudflare tunnel with a test `Caddyfile`, not with the real `Caddyfile`
  and the range list from Cloudflare's edge. `caddy validate` passes on it (H-24). Without
  that change the application sees Cloudflare's address for every visitor, so
  the rate limit counts them together and the honeypot log names the wrong
  address. The ranges are a copy of Cloudflare's lists and must be refreshed
  with `tools/cloudflare-ranges.sh`.
- The honeypot log is never pruned by the application and gets a line for each
  hit; the host must rotate it (H-23). Its line format has not been tried with
  fail2ban.
- Pushover notices (REQ-SEC-10) were checked once against the real Pushover: a
  honeypot notice from a locally run application reached a phone. Only a honeypot
  notice was sent; the account and company notices, a 429, and the daily limit
  have not been tried there. Notices are lost if the application stops before
  they are sent.
- The application checks the SMTP server's certificate for revocation, and
  refuses one with no CRL distribution point with "unable to get certificate CRL";
  no email is then delivered. This was found against Mailpit with a test
  certificate, and is avoided there by giving the certificate a CRL distribution
  point. The owner expects production to have a properly configured SMTP server
  (STARTTLS, DKIM, and the other usual settings), which makes this unlikely to
  matter, but the real provider's certificate has not been checked (H-7). The log
  names only `SslHandshakeException`, not the reason, so a failure
  is hard to diagnose.
- The container image and the real `compose.yaml` and `Caddyfile` were run on
  Podman with the domain `localhost`, host ports 8080 and 8443, and an unreachable
  SMTP host. They showed: the image runs as user 1654 with a read-only file
  system, no capabilities, and no new privileges; the time zone data is
  present; health checks pass; plain HTTP is redirected to HTTPS; the decoy
  paths are refused and logged; the daily backup folder is made; data and the
  honeypot log survive a restart and a `docker compose down` and `up`; and the
  closure commands in the README run. Not shown: HSTS (ASP.NET leaves it off for
  localhost), real certificates, ports 80 and 443, and signing up or in, which
  needs a working mail server.
- CI does not run on its own, so a pull request shows no test result unless it
  is started for the branch. CodeQL default setup is configured separately in
  the repository settings and still runs automatically.
- Failed member invitations, completion notices, and suspension notices are
  logged but no page lists them.
- The message log is never pruned, and used or expired co-producer invitations
  keep their address until the production is deleted.
- A co-producer's downloaded copies stay with it after it is removed. Cover this
  in the statement review and privacy policy.
- Opt-out blocks and links depend on the master key.
- Messages carry no `List-Unsubscribe` header, so mail programs show no
  unsubscribe button of their own.
- The wording of the storage request has not had legal review. Include it with
  the statements, privacy policy, and terms.
- Declining relies on `Clear-Site-Data` to remove download receipt cookies; a
  browser that ignores it keeps them until the browser closes.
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
- The script tests run in a simulated page: layout, touch, canvas drawing, and
  real passkeys are not covered.
- The check for null-forgiving operators reads text rather than parsing code, so
  an operator before an unusual character could be missed.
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
- A completion notice skipped at the monthly limit leaves no trace, and none is
  sent if the form is submitted before the invitation email is marked sent.
- The refused email list shows which account holders companies invited; cover it
  in the privacy policy.
- Saved performer images will be held with no expiry; cover this in the privacy
  policy.

## Environment and access notes

Updated: 2026-11-29T22:06:46Z.

- The owner pushes, or asks for a push; the agent's permission check blocked its
  push on 2026-11-28.
- The GitHub repository is public by the owner's decision (2026-11-28, MIT
  licensed). The owner accepts the commit email address (confirmed 2026-11-27).
- Development data and the development master key are in `Data/` (ignored by
  Git). Deployment secrets are read from files in `secrets/` (ignored by Git).
- The official domain is `signmy2257.com`; deploy with
  `SIGNMY_DOMAIN=signmy2257.com`.
- The owner may self-host the SMTP server.
- The owner's agent permission rules deny `rm -rf`; use new temporary folders.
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

Updated: 2026-11-29T21:57:13Z.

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
- Branches merged into `main` may still exist on GitHub. The owner asked for
  them to be deleted; the agent's safety check blocked it. List them with
  `git branch -r --merged origin/main` and delete them by hand, keeping `main`.
