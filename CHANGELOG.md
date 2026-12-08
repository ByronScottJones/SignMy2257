# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## fix/minimatch-advisory: minimatch advisory in the script tooling

- Written: 2026-12-08T16:28:34Z
- Branch and base: `fix/minimatch-advisory` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Opus 5.5, via Claude Code (author)
- What it did:
  - Updated `minimatch`, used only by ESLint, from 11.0.9 to 11.0.10 in `package-lock.json`, which fixes the low-severity cache-key advisory reported by Dependabot (alert 1). 11.0.10 is the first fixed release; 11.0.11 was a day old and was not taken
- Spec and docs: none
- Verification: `npm ci`, `npm audit` (no vulnerabilities), ESLint, and the 51 script tests passed. The application and container image do not use Node.js. The CI workflow was not run
- Follow-up: none

## fix/narrow-tables-and-error-focus: tables at phone width and the deletion code error

- Written: 2026-12-08T16:06:01Z
- Branch and base: `fix/narrow-tables-and-error-focus` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Opus 5.5, via Claude Code (author)
- What it did:
  - Made every record table (performers, co-producers, productions, and the administrator companies, payments, productions, performers, warnings, and refused email lists) stack each row as labelled lines in a narrow box, as the contact grid already did, so the performers table's `View record` no longer sits off the edge at phone width
  - Left the link expiry cell empty when there is no date, so its label is hidden when stacked
  - Opened the deletion page on the code field after a wrong code, with the error moved just above the field
- Spec and docs: a paragraph under "User interface" in `ENGINEERING.md`; the 2026-12-08 page check in `HANDOFF.md`, with H-8 narrowed to what remains
- Verification: 217 unit and 571 integration tests, whitespace format, and Markdown lint passed; one test now expects the cell label, and the wrong-code test checks the focus. Checked in Chrome on a desktop at 380 pixels and at desktop width, with made-up data. The CI workflow was not run
- Follow-up: none

## docs/handoff-remove-h20: remove the finished Pushover item and a stale reference

- Written: 2026-12-08T15:27:20Z
- Branch and base: `docs/handoff-remove-h20` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Opus 5.5, via Claude Code (author)
- What it did:
  - Removed H-20 from the outstanding work in `HANDOFF.md`. It was finished and removed in `feature/pushover-notifications`, and the merge of `docs/handoff-tunnel-test` restored the row
  - Replaced the "Resume here" mention of H-6, finished in `docs/replace-outdated-documents`, with what each remaining item needs from the owner
- Spec and docs: `HANDOFF.md` only
- Verification: H-20's completion criteria were compared with REQ-SEC-10, the "Administrator notices" section, and the code; the 23 notification integration tests passed on `main`. Markdown lint was run
- Follow-up: none

## feature/smtp-revocation-option: certificate revocation check as a setting

- Written: 2026-12-03T22:27:34Z
- Branch and base: `feature/smtp-revocation-option` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added the setting `SignMy2257__Smtp__CheckCertificateRevocation`, on by default, and made the SMTP sender use it
  - Passed it through `compose.yaml` as `SIGNMY_SMTP_CHECK_REVOCATION`
  - Made the configuration test write booleans in lower case
- Spec and docs: the setting in the Configuration table and D-76 in `ENGINEERING.md`; an "Email" section in `DEPLOYMENT.md`; the decision removed from `HANDOFF.md` and the known issue reworded
- Verification: 217 unit and 571 integration tests, whitespace format, and Markdown lint passed. Against a Mailpit server with STARTTLS, a login, and a certificate whose revocation list could not be fetched, mail failed with the check on and was delivered with it off. The CI workflow was not run
- Follow-up: none

## docs/replace-outdated-documents: replace the outdated documents

- Written: 2026-12-03T21:02:29Z
- Branch and base: `docs/replace-outdated-documents` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Deleted `ARCHITECTURE.md`, `PROJECT_STRUCTURE.md`, `PROJECT_SUMMARY.md`, `DELIVERY_SUMMARY.md`, `COMPLETION_CHECKLIST.md`, `QUICKSTART.md`, `INSTALLATION.md`, and `Code_Citations.md`. They described an earlier application, with files, settings, and ways of running it that do not exist, and none of the lines in `Code_Citations.md` is in the current code
  - Rewrote `DEPLOYMENT.md`, `SECURITY.md` (reporting through GitHub's private vulnerability reporting, which is on for the repository), and `CONTRIBUTING.md` to match the application
  - Added the three to the Markdown lint commands in the README, `ENGINEERING.md`, and the CI workflow, and to the document list in the README
- Spec and docs: the lint command in section 10 of `ENGINEERING.md`; H-6 removed from `HANDOFF.md`
- Verification: 217 unit and 571 integration tests and Markdown lint passed. The CI workflow was not run
- Follow-up: none

## fix/caddy-health-interval: a restarted application takes traffic sooner

- Written: 2026-12-03T20:01:42Z
- Branch and base: `fix/caddy-health-interval` from `docs/handoff-container-checks`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Made Caddy check `/health/ready` every 2 seconds, with a 2-second timeout, in the `Caddyfile`
  - Added a test that reads the `Caddyfile` for the interval
- Spec and docs: the paragraph before the Cloudflare one in section 10 and D-75 in `ENGINEERING.md`; the 503 known issue removed from `HANDOFF.md`
- Verification: with the real `compose.yaml` on Podman, the time from start until `/health/ready` answered 200 through Caddy was 31 seconds twice before the change and 3 seconds three times after it; `caddy validate` passed; the faster probe added nothing to the application's log; 217 unit and 571 integration tests, whitespace format, and Markdown lint passed. Removing the interval made the new test fail. The CI workflow was not run
- Follow-up: none

## feature/pushover-notifications: instant notices for administrators

- Written: 2026-12-03T18:10:50Z
- Branch and base: `feature/pushover-notifications` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added a queue and background worker that post notices to Pushover's message API with a token and group key read from files, retrying a 429 or server error and keeping to a daily limit
  - Counted honeypot hits for each address and raised one notice when an address reaches the threshold (default 10 hits in 10 minutes, both adjustable)
  - Raised notices for producer registration, company creation and closing, revoked paid status, and account deletion, holding no personal data
- Spec and docs: REQ-SEC-10, the "Administrator notices" section, the five settings, the verification row, and D-74 in `ENGINEERING.md`; a known issue in `HANDOFF.md`, with H-20 removed
- Verification: 217 unit and 570 integration tests, whitespace format, and Markdown lint passed. Pushover itself was not contacted, only a fake server, and the CI workflow was not run
- Follow-up: H-23 and H-24 are unchanged

## feature/cloudflare-address: the visitor's address behind Cloudflare

- Written: 2026-12-03T15:40:00Z
- Branch and base: `feature/cloudflare-address` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Made Caddy trust Cloudflare's address ranges, and no others, to name the visitor in `CF-Connecting-IP`, and send that one address as `X-Forwarded-For`
  - Added `cloudflare-ips.caddy`, mounted by `compose.yaml`, and `tools/cloudflare-ranges.sh` to rewrite it from Cloudflare's lists or check that it is current
  - Added tests that read the deployment files
- Spec and docs: the Cloudflare paragraph in section 10, the verification row, and D-73 in `ENGINEERING.md`; step 4 of the deployment steps in `README.md`; H-24 and a known issue in `HANDOFF.md`
- Verification: 217 unit, 547 integration, and 51 script tests, whitespace format, ShellCheck, and Markdown lint passed. Removing the forwarded address line, or trusting every address, made tests fail. Caddy, Docker, and Cloudflare were not run, so the change is untested against them, and the CI workflow was not run
- Follow-up: H-24 tests the change on a deployment behind Cloudflare

## feature/honeypot-log: honeypot hit log

- Written: 2026-12-03T15:15:14Z
- Branch and base: `feature/honeypot-log` from `feature/honeypots`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Wrote one line for each request to a decoy path to `logs/honeypot.log` in the data directory: time, client address, method, and path, cut to a fixed set of characters, with no query
  - Made the address the one the trusted proxy setting yields, ignoring forwarded addresses from other senders
  - Kept the refusal when the log cannot be written, and reported that without the line
  - Added the `logs` folder to the data directory and left it out of the daily backup
- Spec and docs: REQ-SEC-9, the honeypot log section with its worked example, the directory layout, D-72, and the verification row in `ENGINEERING.md`; H-22 removed and H-20 and H-23 updated in `HANDOFF.md`
- Verification: 217 unit, 542 integration, and 51 script tests, whitespace format, and Markdown lint passed. Removing the recording, the path cleaning, or the query removal each made tests fail. The pages were not checked in a browser, the CI workflow was not run, and no fail2ban was used
- Follow-up: H-23 adds fail2ban and rotation, after the proxy setup is confirmed

## feature/honeypots: decoy paths

- Written: 2026-12-03T14:26:36Z
- Branch and base: `feature/honeypots` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added 18 decoy paths, such as `/wp-login.php`, `/.env`, and `/api`, that any method refuses with 404 and `Not found.` before routing, cookies, or any other work
  - Added tests for each decoy and method, near misses, no real route being shadowed, and no page or `robots.txt` mentioning a decoy
- Spec and docs: REQ-SEC-9, the decoy paths list, D-71, and the verification row in `ENGINEERING.md`; H-21 removed and H-22 updated in `HANDOFF.md`
- Verification: 217 unit, 528 integration, and 51 script tests, whitespace format, and Markdown lint passed. Removing the middleware, and making a real route a decoy, each made tests fail. The pages were not checked in a browser, and the CI workflow was not run
- Follow-up: H-22 logs each hit for fail2ban

## fix/saved-notice-and-actions: notices and CI action versions

- Written: 2026-11-30T17:57:06Z
- Branch and base: `fix/saved-notice-and-actions` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Stopped success notices named in the address, such as `Saved.`, showing again when a form is posted from that page
  - Updated the CI actions to versions that run on Node.js 24
- Spec and docs: notices after a change in section 5; `HANDOFF.md` known issues
- Verification: 217 unit, 496 integration, and 51 script tests, whitespace format, and Markdown lint passed. The three new tests failed before the fix. The updated CI workflow, started for the branch, passed all four jobs, and code scanning passed. The pages were not checked in a browser
- Follow-up: none

## feature/tooling-gaps: script, document, and null-safety checks

- Written: 2026-11-30T17:09:35Z
- Branch and base: `feature/tooling-gaps` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, decisions); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Formatted the browser scripts with Prettier, as a separate commit, and added ESLint, 51 Vitest tests in jsdom, and a CI job for them
  - Added tests that fail when the specification drifts from the code, and when the changelog or handoff holds git facts; added `tools/changelog-status.sh` to print those facts
  - Replaced repeated null-forgiving operators with a page base class, a signed-in user method, form accessors, and test helpers; commented the rest, with a test that rejects an uncommented one
  - Documented the `/companies` routes and moved REQ-IMG-10 into the requirements
  - Brought `HANDOFF.md` up to date after the previous merge
- Spec and docs: sections 2, 3, 6, 9, 10, and 11, decisions D-68 to D-70; `README.md` and `AGENTS.md` commands; `HANDOFF.md` H-16 removed
- Verification: 217 unit, 493 integration, and 51 script tests, whitespace format, Prettier, ESLint, ShellCheck, npm audit, and Markdown lint passed. Altered specification text and an altered script rule made tests fail. The changed flows were then checked in Chrome on a desktop with made-up data. The CI workflow, started for the branch, passed all four jobs
- Follow-up: update the GitHub action versions that target Node.js 20

## feature/email-consolidation: combined daily email

- Written: 2026-11-30T15:22:50Z
- Branch and base: `feature/email-consolidation` from `feature/manual-ci`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let account holders get performer emails separately or in one email a day at their own time and zone
  - Combined waiting invitations, reminders, and completion notices, with one opt-out link
- Spec and docs: combined email behavior, routes, entities, and decisions D-66 and D-67, for REQ-MSG-11 to 13; `README.md` status; `HANDOFF.md` H-19 removed
- Verification: 217 unit and 457 integration tests, whitespace format, and Markdown lint passed; the setting checked in Chrome
- Follow-up: none

## feature/manual-ci: manual CI

- Written: 2026-11-30T15:18:03Z
- Branch and base: `feature/manual-ci` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Limited the CI workflow to manual runs
  - Brought `HANDOFF.md` up to date after the previous merge
- Spec and docs: build and release section, decision D-65; `HANDOFF.md`
- Verification: Markdown lint passed; the workflow has not been run since the change
- Follow-up: CodeQL default setup still runs automatically

## feature/co-producers: co-producer companies

- Written: 2026-11-30T15:07:58Z
- Branch and base: `feature/co-producers` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let owners of the primary producer invite, withdraw, and remove co-producer companies
  - Let an owner of the invited company accept, and later leave
  - Showed co-producers their role, and linked them back to their own company
  - Stopped co-producer changes marking signed records as changed
  - Recorded the requirements for email consolidation and updated `HANDOFF.md`
- Spec and docs: requirements REQ-PROD-3, REQ-PROD-6, and REQ-MSG-11 to 13, co-producer, message, review, and account deletion behavior, routes, entities, and decisions D-55 to D-64; `README.md` status; `HANDOFF.md` H-4 removed and H-19 added
- Verification: 203 unit and 442 integration tests, whitespace format, and Markdown lint passed; accepting and the co-producer page checked in Chrome
- Follow-up: email consolidation (H-19)

## feature/email-limit-settings: recipient email limits

- Written: 2026-11-29T22:28:37Z
- Branch and base: `feature/email-limit-settings` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let account holders choose how many performer emails they accept a day
  - Warned administrators of emails refused by that limit, with a list
  - Limited completion notices to links the application delivered by email
  - Brought `HANDOFF.md` up to date after the previous merge
- Spec and docs: requirements REQ-MSG-6, REQ-MSG-10, and REQ-ADM-2, the email
  behavior, routes, entities, and decisions D-51 to D-54; `HANDOFF.md`
- Verification: 203 unit and 416 integration tests, whitespace format, and
  Markdown lint passed; the new pages checked in Chrome
- Follow-up: co-producers (H-4)

## feature/emailed-invitations: emailed invitations and reminders

- Written: 2026-11-29T22:18:52Z
- Branch and base: `feature/emailed-invitations` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let producers email invitation links, and send reminders that replace them
  - Told the member who issued a link when its form is submitted
  - Enforced the monthly email limit, showed the month's count, and limited each
    recipient to 3 invitations or reminders a day
  - Showed what became of each performer's email, and withheld waiting messages
    that no longer apply
  - Erased performer addresses on submission and revocation
- Spec and docs: the email behavior, entities, and decisions D-51 to D-53;
  `README.md` and `HANDOFF.md`
- Verification: 197 unit and 404 integration tests, whitespace format, and
  Markdown lint passed; invitations, reminders, and the monthly count checked in
  Chrome
- Follow-up: confirm D-51 to D-53; co-producers (H-4)

## feature/messaging: message opt-out and message log

- Written: 2026-11-29T22:06:46Z
- Branch and base: `feature/messaging` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Made restoring an archived production unlimited, by owner decision
  - Added an opt-out link to optional messages, a confirmation page that needs no
    cookies, and a block list holding only keyed hashes
  - Let administrators remove a block, with an audit entry
  - Made the email queue the message log, with company and withheld state
  - Kept cancelled deletion warnings in the log instead of removing them
- Spec and docs: requirements REQ-ADM-4, REQ-SEC-4, and REQ-SEC-8, the message
  behavior, routes, entities, and decisions D-45 to D-50; `README.md` and
  `HANDOFF.md`
- Verification: 190 unit and 389 integration tests, whitespace format, and
  Markdown lint passed; opt-out and administrator pages checked in Chrome
- Follow-up: step 4 of H-3

## feature/plans: plans, payments, and limits

- Written: 2026-11-28T22:50:09Z
- Branch and base: `feature/plans` from `feature/admin-companies`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added plan limits, company overrides, recorded payments and revocation, and the plan and usage section for members
  - Added enforcement of active production, performer, member, and storage limits
  - Fixed, before merging, the plan limit and override forms, which ignored what was entered
- Spec and docs: new routes and entities, REQ-PLAN-9 (applies once the limit is reached, and what it blocks), the plan limit behavior section, `README.md` status, `HANDOFF.md`
- Verification: 179 unit and 381 integration tests passed; whitespace formatting passed; the plan pages were tried in Chrome on a desktop in dark mode with made-up data. Not run: phone width, light mode, the monthly email limit, which nothing counts yet
- Notes: adds the `AddCompanyPlans` migration

## feature/admin-companies: company search and suspension

- Written: 2026-11-28T20:10:40Z
- Branch and base: `feature/admin-companies` from `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added the administrator company list with search by name or owner address, and 25 rows per page there and on the production list
  - Added suspension with a reason shown and emailed to owners, and restoring
  - Stopped suspended companies creating productions, inviting, issuing links, or requesting resubmission, and made their unused links stop working
- Spec and docs: recorded the owner's rules for plans, messaging, and administration (REQ-PLAN-8 to 10, REQ-MSG-8 to 10, REQ-ADM-3 and 4, D-41 to D-44), including a 999.99 US dollar payment maximum
- Verification: 126 unit and 358 integration tests passed; whitespace formatting and Markdown lint passed; the new pages were tried in Chrome on a desktop with made-up data
- Notes: adds the `AddCompanySuspension` migration

## feature/company-closing: close and restore a company

- Written: 2026-11-28T18:52:06Z
- Branch: `feature/company-closing`, base `feature/account-deletion`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let an owner mark a company for closure, making it read-only, with cancellation
  - Wrote an encrypted ZIP and restore SQL, and removed the records only after a download and a typed code
  - Added `--list-closures` and `--restore-company`, deletion of closure files on expiry, and closure folders in backups
  - Migration `AddCompanyClosures`
- Spec and docs: company closing behavior, command line, layout, entity, routes; `README.md`, `HANDOFF.md`
- Verification: 121 unit and 343 integration tests passed, including restore and damaged-file cases; the two commands ran against an empty data folder; whitespace formatting and Markdown lint passed. Not run: a browser check, a restore in a container, a large company
- Notes: completes the retention and deletion work
- Later on this branch (2026-11-28T19:27:59Z):
  - Kept closure files at least 30 days after confirmation, and spaced the links and buttons in table cells
  - Added REQ-PERF-14 and a test: accounts join no company by performing
  - Checked the retention, deletion, account, closing, and restore features in Chrome on a desktop
  - 121 unit and 345 integration tests passed

## feature/account-deletion: delete an account

- Written: 2026-11-28T18:31:39Z
- Branch: `feature/account-deletion`, base `feature/automatic-deletion`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added account deletion to the security page, confirmed with the password
  - Refused it for the only owner of a company
  - Removed the account's own data and files and kept submitted records
- Spec and docs: account deletion behavior; `HANDOFF.md`
- Verification: 121 unit and 315 integration tests passed; whitespace formatting and Markdown lint passed. Not run: a browser check, passkey removal with a real passkey
- Notes: company closing is not built

## feature/automatic-deletion: warn owners and delete expired productions

- Written: 2026-11-28T18:24:04Z
- Branch: `feature/automatic-deletion`, base `feature/manual-deletion`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Emailed owners 30 and 7 days before a production's deletion date, retrying failures daily
  - Deleted expired productions a week or more after the final warning was delivered
  - Listed undelivered warnings for administrators
  - Migration `AddDeletionWarnings`
- Spec and docs: retention behavior, `DeletionWarning` entity, routes; `HANDOFF.md`
- Verification: 121 unit and 311 integration tests passed, including the retention example on a controlled clock; whitespace formatting and Markdown lint passed. Not run: a real SMTP server, a browser check
- Notes: starting the application now deletes data once its warnings have been delivered

## feature/manual-deletion: delete records on request

- Written: 2026-11-28T18:17:19Z
- Branch: `feature/manual-deletion`, base `feature/records-zip`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Let primary owners and administrators delete a performer's records or an archived production
  - Confirmed each deletion with a random 6-character code
  - Added administrator pages that list productions without performer data
  - Recorded the owner's company closing decisions
- Spec and docs: REQ-DATA-7, D-37 to D-39, routes, the confirmation code, retention behavior; `HANDOFF.md`
- Verification: 121 unit and 302 integration tests passed; whitespace formatting and Markdown lint passed. Not run: a browser check
- Notes: automatic deletion, account deletion, and company closing are not built

## feature/records-zip: download a production's records

- Written: 2026-11-28T18:10:49Z
- Branch: `feature/records-zip`, base `docs/after-merge`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added a ZIP download with an index page and every version's PDF
  - Linked it from the production page, with a storage warning
  - Recorded the owner's decisions on deletion, warnings, company closing, and account deletion
- Spec and docs: REQ-DATA-4 to REQ-DATA-8, D-34 to D-36, routes, retention behavior; `HANDOFF.md` steps and open questions
- Verification: 111 unit and 293 integration tests passed; whitespace formatting and Markdown lint passed. Not run: a browser check, opening the index from an unpacked ZIP, a large production
- Notes: only the download is built; deletion, warnings, closing, and account deletion are specified or open

## feature/review-before-signing: keep files and the database consistent

- Written: 2026-11-28T17:49:26Z
- Branch: `feature/review-before-signing`, base `feature/profile-delete-confirm`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Deleted saved images, expired uploads, and old separate images only after the database change is saved
  - Held file deletions while the daily backup copies
  - Added an hourly sweep of files that no database row refers to
- Spec and docs: sections 5 and 6, D-33, restore instructions in `README.md`, `HANDOFF.md`
- Verification: 111 unit and 287 integration tests passed; the four tests of the corrected behavior failed against the earlier code. Not run: a restore drill
- Notes: raised by automated review of the pull request

## feature/review-before-signing: review the record before signing

- Written: 2026-11-28T14:10:25Z
- Branch: `feature/review-before-signing`, base `feature/profile-delete-confirm`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Split signing into a details step and a review step that shows the whole record
  - Added an optional performer addendum, printed above the signature and shown to the producer
  - Drew the review page and the PDF from the same content
  - Kept unsigned details encrypted, per browser, for up to 24 hours
  - Migration `AddStagedDetails`
- Spec and docs: REQ-PERF-8, REQ-PERF-13, REQ-SIG-4, REQ-SIG-5, REQ-PDF-3, D-31, D-32, routes, entities, validation, submission behavior; `HANDOFF.md` H-18 and its decisions removed
- Verification: 111 unit and 279 integration tests passed; whitespace formatting, Markdown lint, and a script syntax check passed. Chrome desktop in a window about 400 pixels wide, light mode: both steps, going back, and submission. Not run: a visual check of a PDF with an addendum, a phone, other browsers, screen reader
- Notes: the storage request now says the browser key also links entered details. The statement wording is unchanged

## feature/profile-delete-confirm: specify review before signing

- Written: 2026-11-28T13:59:07Z
- Branch: `feature/profile-delete-confirm`, base `feature/profile-grid`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did: recorded the owner's request to show the document, with an optional addendum, before signing, and that the repository was found to be public. No code changed
- Spec and docs: REQ-PERF-12, REQ-PERF-13, D-30; `HANDOFF.md` H-18 and three decisions
- Verification: Markdown lint
- Notes: the requirements are not built

## feature/profile-delete-confirm: confirm profile deletions

- Written: 2026-11-27T22:55:34Z
- Branch: `feature/profile-delete-confirm`, base `feature/profile-grid`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Asked for confirmation, naming the entry, before deleting it
  - Added a test that every kind of entry allows several records per account
- Spec and docs: REQ-PROFILE-2, REQ-PROFILE-5, D-27 to D-29; `HANDOFF.md` decisions closed, H-17 added, H-16 unblocked
- Verification: 104 unit and 267 integration tests passed twice; whitespace formatting and Markdown lint passed. Chrome desktop in a window about 400 pixels wide, dark mode: ask, cancel, and confirm. Not run: a phone, other browsers, screen reader
- Notes: none

## feature/profile-grid: profile entries in a grid

- Written: 2026-11-27T22:47:59Z
- Branch: `feature/profile-grid`, base `feature/user-profile`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Replaced the repeated fields on the contact page with a grid per kind, with `Edit` and `Delete` on each row
  - Left one form per kind, which adds an entry or changes the one chosen with `Edit`
  - Redirected after a successful change, and stacked grid rows in narrow spaces
- Spec and docs: REQ-PROFILE-5
- Verification: 104 unit and 266 integration tests passed; whitespace formatting and Markdown lint passed. Chrome desktop in dark mode: add list, edit, save, delete, and the stacked layout with the page narrowed to 360 pixels. Not run: a phone, other browsers, screen reader
- Notes: none

## feature/user-profile: profile with contact details and security

- Written: 2026-11-27T22:37:08Z
- Branch: `feature/user-profile`, base `feature/performer-accounts`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added `/profile` with email addresses, phone numbers, stage names, and social links, each added, changed, and deleted separately
  - Moved saved photos and details to `/profile/saved` and security to `/profile/security`; the old security address redirects
  - Filled performer forms, on request, with profile stage names and social links
  - Migration `AddProfileEntries`
- Spec and docs: REQ-PROFILE-1 to REQ-PROFILE-4, D-25, D-26, routes, entities, validation
- Verification: 104 unit and 265 integration tests passed twice; whitespace formatting and Markdown lint passed. Chrome desktop in dark mode: list, refusal, add, delete, and the security redirect. Not run: phone, other browsers, passkeys at the new address
- Notes: commas are refused in platform and account names, because the performer form separates them with commas. `HANDOFF.md` H-15 and its decisions removed

## feature/performer-accounts: saved photos, details, and own records

- Written: 2026-11-27T22:15:14Z
- Branch: `feature/performer-accounts`, base `feature/signing-readiness`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added `/me` with the performer's own records, saved ID and face photos, and saved details
  - Added the choice to use a saved photo on a form, which stages a copy
  - Added opt-in saving of details at submission and filling a later form on request
  - Migration `AddPerformerAccounts`
- Spec and docs: routes, entities, "Performer accounts" (REQ-PERF-4, 6, 10, 11, REQ-PDF-7)
- Verification: 73 unit and 253 integration tests passed. Upgrade of a test database kept its 6 submissions, 22 documents, and 6 PDFs with no foreign key violations. Chrome desktop: save, apply, submit, record list, and PDF download. Not run: phone, other browsers
- Notes: account deletion is not built and moved to `HANDOFF.md` H-2

## feature/signing-readiness: local form checks before signing

- Written: 2026-11-27T22:10:48Z
- Branch: `feature/signing-readiness`, base `feature/photo-upload-clarity`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Checked the performer form in the browser as fields change, with the problem shown under each field
  - Locked the signature box until nothing is unfinished, listing the remaining items with links
  - Added the JavaScript and HTML guidance copies to `agents/` and `AGENTS.md`
- Spec and docs: REQ-SIG-5, `AGENTS.md`
- Verification: 73 unit and 243 integration tests passed; script syntax checked. Chrome desktop: empty form, locked box, under-age date, completion, signing, and submission. Not run: phone, other browsers, Prettier, ESLint
- Notes: some server rules are repeated in the script, by the owner's choice of local checks. `HANDOFF.md` H-13 removed and H-16 added

## feature/photo-upload-clarity: clearer photo upload

- Written: 2026-11-27T22:07:29Z
- Branch: `feature/photo-upload-clarity`, base `feature/storage-consent`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Named the upload buttons for what they do and explained them
  - Added a confirmation, with an offer to return to the photo list, when upload is used with nothing chosen
  - Added a warning before unsaved adjustments are left behind
  - Fixed a test that failed when SQLite removed its journal during a file scan
- Spec and docs: REQ-IMG-10
- Verification: 73 unit and 242 integration tests passed four times in a row. Chrome desktop: both messages and both choices. Not run: phone, a browser without script
- Notes: the warning covers the page's own link, not the browser's back button. `HANDOFF.md` H-14 removed

## feature/storage-consent: acceptance before browser storage

- Written: 2026-11-27T21:43:38Z
- Branch: `feature/storage-consent`, base `feature/pdf-image-grid`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added the cookies and storage request, shown until the visitor accepts, and blocked forms and cookies before then
  - Added declining: sign-out, removal of cookies, and a closing page without forms
  - Added a footer link to change the answer
- Spec and docs: REQ-SEC-8, routes, section 5, README
- Verification: 73 unit and 240 integration tests passed three times in a row; whitespace formatting and Markdown lint passed. Chrome desktop: first visit, accept, decline. Not run: other browsers, phone
- Notes: existing visitors, including signed-in ones, are asked once. `HANDOFF.md` H-11 removed

## feature/pdf-image-grid: images on one PDF page

- Written: 2026-11-27T21:40:06Z
- Branch: `feature/pdf-image-grid`, base `feature/review`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Placed the ID front, ID back, and face images on one new page, in a grid of quarter-page blocks with a header above each
- Spec and docs: REQ-PDF-2, PDF order
- Verification: 73 unit and 215 integration tests passed; a rendered record was inspected. Not run: printing on paper
- Notes: records generated earlier keep the old layout. `HANDOFF.md` H-12 removed

## feature/review: review, rejection, and resubmission

- Written: 2026-11-27T21:31:07Z
- Branch: `feature/review`, base `feature/record-qr`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added `Mark reviewed`, recording the member and time, and review status on the performers and record pages
  - Added `Request resubmission` with an encrypted reason shown to the performer, a new invitation, and record versions
  - Flagged records that differ from current production or producer details, or fail age or ID expiry against a changed date
  - Rate limited review actions with other invitation actions
  - Added a database migration (`AddReview`)
  - Added `HANDOFF.md` items H-10 (message opt-out), H-11 (storage acceptance), and H-12 (PDF image grid)
  - Recorded the official domain, `signmy2257.com` (decision D-22)
  - Specified message opt-out, a full ZIP download, and storage acceptance (REQ-MSG-7, REQ-DATA-5, REQ-DATA-7, REQ-SEC-8, decisions D-23 and D-24); none is built yet
- Spec and docs: REQ-PROD-5, REQ-PERF-7, section 5, routes, README
- Verification: 73 unit and 211 integration tests passed five times in a row; whitespace formatting and Markdown lint passed. Not run: any browser check of the new pages
- Notes: H-2 step 1 removed from `HANDOFF.md`

## feature/record-qr: QR code on PDF records

- Written: 2026-11-27T18:30:08Z
- Branch: `feature/record-qr`, base `feature/images`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added a QR code and printed link to the first page of each new PDF record
  - Added `/record/{submissionId}`: the signed production title, date, and primary producer for anyone without access; producer members are sent to the production page
  - Referenced QRCoder from the infrastructure project
- Spec and docs: REQ-PDF-8, decision D-21, routes, PDF layout, README
- Verification: 69 unit and 200 integration tests passed three times in a row; whitespace formatting and Markdown lint passed. macOS Vision read the code from a rendered record. Not run: phone camera, printed copy, the record page in a browser
- Notes: records generated earlier have no code, since records are never regenerated. `HANDOFF.md` H-9 removed

## feature/images: signing, submission, and PDF records

- Written: 2026-11-27T18:15:32Z
- Branch: `feature/images`, base `feature/invitations`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added the drawn signature, draft data handling statement and attestation, and one-time submission with an encrypted snapshot
  - Generated PDF records with KillerPdf.Engine 1.9.6 and Liberation Sans, with page numbers and embedded images
  - Added the performer's 30-minute download, the producer's record view, image and PDF downloads, and audit entries
  - Added `OriginalImageDays` and removal of separate images
  - Refused text the record font cannot print
  - Processed images one at a time with a 1 GiB limit after parallel runs exhausted 512 MiB
  - Added a database migration (`AddSubmissions`)
- Spec and docs: sections 3, 4, 5, and 9, decision D-20, README
- Verification: 69 unit and 194 integration tests passed; 20 consecutive runs of the suite before the final layout change passed. Chrome desktop submission and visual inspection of a PDF. Not run: touch devices, Linux containers, producer page in a browser
- Notes: legal review of the statements is outstanding

## feature/images: photo preview and adjustments

- Written: 2026-11-27T18:01:13Z
- Branch: `feature/images`, base `feature/invitations`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Split the performer pages into photos, a page per photo, and details
  - Added previews, brightness, contrast, zoom, rectangle crop, and four-corner straightening, applied by the server from the processed upload
  - Limited previews and changes to the browser that uploaded the image
  - Added a database migration (`AddImageEditing`)
- Spec and docs: REQ-IMG-8, REQ-IMG-9, routes, entities, submission behavior
- Verification: 69 unit and 160 integration tests passed. In Chrome on a desktop, uploaded a drawn sample card, dragged four corners, zoomed, brightened, and saved. Not run: touch devices, keyboard-only use, other browsers
- Notes: images uploaded before this change are no longer shown and expire within 24 hours

## feature/images: performer image uploads

- Written: 2026-11-27T17:44:52Z
- Branch: `feature/images`, base `feature/invitations`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added ID front, ID back, and face uploads: content detection, size and pixel limits, orientation, metadata removal, JPEG conversion, and encrypted storage
  - Kept uploads for the invitation for 24 hours, deleting them on replacement, reissue, revocation, or expiry
  - Added Magick.NET-Q8-AnyCPU 15.1.0 and a database migration (`AddStagedImages`)
- Spec and docs: section 5 submission behavior, sections 4 and 9
- Verification: 58 unit and 145 integration tests passed; whitespace format passed. Not run: browser upload, phone photos, Linux containers
- Notes: the vulnerability listing command hung in the sandbox; the restore audit passed

## feature/invitations: performer invitations and field checks

- Written: 2026-11-27T17:14:11Z
- Branch: `feature/invitations`, base `feature/productions`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, direction); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Added performer invitations: create, copy once, reissue, revoke, expiry, hashed tokens, encrypted producer reference, and rate limiting
  - Added the invitation page naming the producers and production, and the performer fields with validation; it saves nothing yet
  - Required performers to be 18 both on the production date and on the day of submission
  - Added a database migration (`AddInvitations`)
- Spec and docs: REQ-PERF-1, REQ-PERF-2, section 4
- Verification: 58 unit and 115 integration tests passed. Not run: browser check of the new pages
- Notes: invitation email is left to H-3

## feature/productions: productions and performer records

- Written: 2026-11-27T16:46:20Z
- Branch: `feature/productions`, base `feature/foundation`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, decisions); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Specified saved performer images, review status, naming co-producers at signing, removal of original images, and a configurable retention period
  - Added productions: create, edit, archive, restore, company authorization, encrypted location, deletion date, and `SignMy2257__RetentionDays`
  - Added a database migration (`AddProductions`)
- Spec and docs: REQ-PROD-1, REQ-PROD-5, REQ-PERF-4, REQ-PERF-8, REQ-PERF-10, REQ-PERF-11, REQ-IMG-5 to REQ-IMG-7, REQ-DATA-1, REQ-DATA-2, REQ-DATA-8, D-15 to D-19
- Verification: 35 unit and 74 integration tests passed; whitespace format and Markdown lint passed. Not run: browser check of the new pages
- Update 2026-11-27T16:54:39Z: dates are entered as `YYYY-MM-DD` (REQ-UI-1); specified a visual theme (REQ-UI-2 to REQ-UI-5, not built); the owner confirmed the production form in a browser; 35 unit and 77 integration tests passed
- Update 2026-11-27T16:59:40Z: built the theme and the `Sign My 2257` logo with a light, dark, or system choice (REQ-UI-2 to REQ-UI-5). 35 unit and 104 integration tests passed, including contrast checks; pages were viewed in Chrome in light, dark, and 406 pixel widths
- Update 2026-11-27T17:08:26Z: replaced the drawn placeholder logo with the pen and `2257` mark cropped from the owner's artwork; removed `logo-mark.svg` and `logo.svg`
- Notes: deletion itself is not built; the date is only displayed

## feature/foundation: rebuild the foundation

- Written: 2026-11-27T16:17:34Z
- Branch: `feature/foundation`, base `docs/engineering-spec`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, decisions); Claude Sonnet 5.5, via Claude Code (author)
- What it did:
  - Removed the prototype application (breaking change; its data is not migrated)
  - Added accounts with passkeys and second factor, producer companies and members, encrypted storage, migrations with backups, an email queue, the command line, startup and health checks, container, Compose, and CI
  - Replaced `.markdownlintrc` with `.markdownlint.jsonc` and rewrote `README.md`
- Spec and docs: REQ-AUTH-4, REQ-ORG-1, REQ-SEC-1, REQ-SEC-7, sections 3, 4, 9, and 10
- Verification: 19 unit and 57 integration tests passed; whitespace format and Markdown lint passed. Not run: full `dotnet format`, container build, Compose, CI, browser passkeys, real SMTP
- Update 2026-11-27T16:27:30Z: the owner ran full `dotnet format`, an arm64 image build, and a local start; cache headers now match what antiforgery sets
- Update 2026-11-27T16:27:48Z: accounts skip email confirmation when no SMTP server is configured (REQ-AUTH-1); 19 unit and 59 integration tests passed
- Update 2026-11-27T16:34:40Z: passkeys failed in real browsers because `Referrer-Policy: no-referrer` made forms post `Origin: null`; the policy is now `same-origin`. Authenticator setup shows a QR code (QRCoder 1.6.0, MIT). Software authenticator tests cover passkey registration and sign-in
- Update 2026-11-27T16:39:10Z: the owner confirmed that passkey and authenticator code setup work in a real browser
- Notes: configuration file watching and parallel MSBuild hang or fail in the macOS command sandbox; remaining checks are H-7 in `HANDOFF.md`

## docs/engineering-spec: specification for the hosted multi-producer service

- Written: 2026-11-27T15:07:02Z
- Branch: `docs/engineering-spec`, base `main`
- Worked on by: Byron Scott Jones, @ByronScottJones (owner, decisions); Claude Sonnet 5.5, via Claude Code (author)
- What it did: added `ENGINEERING.md`, `HANDOFF.md`, `AGENTS.md`, and project guidance copies; linked them from `README.md`
- Update 2026-11-27T15:14:13Z: recorded owner decisions on limits, drawn signature, 365-day retention, generation on submission, and removal of old code (REQ-SIG, REQ-DATA, REQ-PDF, D-9 to D-12)
- Update 2026-11-27T15:20:06Z: recorded retention responsibility and performer-only signature (D-13, D-14)
- Spec and docs: all sections of `ENGINEERING.md` are new
- Verification: Markdown lint on the new files; no code changed or exercised
- Notes: remaining questions are in `HANDOFF.md`; earlier history is not yet backfilled in this format

## [1.0.0] - 2026-04-24

### Added

- Initial release of FBI Form 2257 Compliance System
- Producer form creation with company and production information
- Performer form completion with personal information and identity documents
- Image upload support for ID photos (front, back, face)
  - JPG and PNG format support
  - 2MB per file size limit
  - Optional image cropping capability
- PDF generation with QuestPDF
  - Complete form fields
  - Producer and performer information
  - Legal attestation statements
  - Metadata with generation timestamps
  - Space for manual annotation if needed
- Local file-based storage with UUID organization
- Rate limiting middleware (configurable)
- Health check endpoint at `/health`
- Status page with usage statistics at `/api/status`
- Comprehensive logging with Serilog
  - Console output
  - File output with daily rotation
  - Request/response tracking
  - Error logging
- Docker containerization
  - Multi-stage build for optimized image size
  - Health check integration
  - Volume mounting for persistent storage
  - Docker Compose configuration
- Full API documentation with Swagger
- Minimal API design for performance
- Razor-based SPA frontend
- Bootstrap 5 responsive UI
- Comprehensive README and documentation
- Contributing guidelines
- MIT License

### Technical Specifications

- Built on .NET 9 with Minimal APIs
- Async/await throughout for scalability
- Dependency injection for testability
- Structured logging for operational insights
- Production-ready error handling
- Input validation for all form fields
- Age verification (18+ requirement) for performers

### Security Features

- Rate limiting to prevent abuse
- File size validation
- File format validation
- Age verification in form submission
- Secure UUID generation for form IDs
- Input sanitization
- HTTPS ready (configurable)

---

## Future Roadmap

### Planned for v1.1.0

- Image cropping UI in web application
- Email notifications for form completion
- S3/Azure Blob Storage backend support
- Database persistence option (SQL Server/PostgreSQL)
- Multi-language support
- Accessibility improvements (WCAG 2.1 AA)

### Planned for v1.2.0

- Digital signatures on PDFs
- Form templates and customization
- Batch operations
- Advanced reporting and analytics
- 2FA authentication for accounts (optional)

### Long-term Considerations

- Mobile app support
- Blockchain-based verification audit trail
- Integration with identity verification services
- API key management for enterprise use
- White-label deployment options

---

## Version History

| Version | Date       | Status      | Notes                    |
|:--------|:-----------|:------------|:-------------------------|
| 1.0.0   | 2026-04-24 | Released    | Initial release          |
