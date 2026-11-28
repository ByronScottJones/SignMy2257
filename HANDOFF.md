# Handoff

## Status

- Updated: 2026-11-28T13:59:07Z
- In flight: none. H-18 (review the document before signing) is next.
- Verified 2026-11-27 on macOS arm64:
  - Build: no errors. A Linux arm64 publish succeeded before the last changes to
    image processing and PDF layout.
  - Tests: 104 unit and 267 integration tests passed.
  - Whitespace formatting and Markdown lint passed.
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
    redirect to the moved security page.
- CI has not run: no branch has been pushed.
- Confirmed by the owner on earlier branches: passkeys and authenticator codes
  in a real browser, the production form, a full `dotnet format` check, and an
  arm64 image build.

## Resume here

The next step is H-18, once its two decisions are answered. Consider pushing
the branches: that backs up the work and allows review, and a pull request into `main` runs CI. Pushing waits for the owner.

```bash
git switch feature/profile-delete-confirm
dotnet test SignMy2257.slnx
```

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

None. Branches are stacked and unpublished: each contains the ones before it,
from `docs/engineering-spec` to `feature/profile-delete-confirm`. The latter contains
all completed work.

## Outstanding work

In priority order. Owner of every item: Byron Scott Jones.

| ID | Work | Reason | Done when | Blocked by | Updated |
| --- | --- | --- | --- | --- | --- |
| H-18 | Review before signing: collect everything but the signature, show the document with an optional performer addendum and the signature box, and generate the PDF on submit. This replaces signing on the data form, so REQ-PERF-8, REQ-SIG-4, REQ-SIG-5, REQ-PDF-3, and section 5 need updating when built | Requested by the owner: performers cannot read what they sign until it is a PDF | REQ-PERF-12 and REQ-PERF-13 verified | The two H-18 decisions below | 2026-11-28T13:59:07Z |
| H-2 | Finish the core workflow, as described below this table | Main product | REQ-DATA verified | Nothing | 2026-11-27T22:15:14Z |
| H-7 | Verify the foundation: amd64 container build, Compose deployment, passkeys in the other supported browsers, real SMTP delivery, keyboard and screen reader review, HEIC on Linux and from real phones | Not yet run | CI passes and the manual checks are recorded | Pushing, for CI | 2026-11-27T18:16:19Z |
| H-8 | Finish checking the pages: a real phone at 320 to 400 pixels, touch dragging of crop corners, touch signing, the producer's record and review pages, the profile pages, other browsers, keyboard and screen reader review | Checked only in Chrome on a desktop | REQ-UI-4, REQ-IMG-8, REQ-SIG verified on those devices | Nothing | 2026-11-27T22:51:10Z |
| H-17 | Have a lawyer review the statements in `src/SignMy2257.Core/Statements.cs` the storage request, and performer addenda (H-18); then change the statement version and remove the "still being built" notice on the performer pages | Owner decision (D-29): no real data before this | Reviewed wording is in the application | The owner arranging the review | 2026-11-27T22:55:34Z |
| H-3 | Plans, email, and administration, including emailing invitations | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 | 2026-11-27T18:16:19Z |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 | 2026-11-27T18:16:19Z |
| H-5 | Launch: restore drill, privacy policy, terms, legal review, accessibility and load checks | Real data | Section 11 of `ENGINEERING.md` passes | H-3, H-4 | 2026-11-27T18:16:19Z |
| H-10 | Build message opt-out. SMS is not yet in scope | Requested by the owner | REQ-MSG-7 verified | H-3 | 2026-11-27T21:31:07Z |
| H-16 | Close gaps with the project guidance: run Prettier and ESLint on the scripts and add tests for them; add tests that fail when text quoted in `ENGINEERING.md` drifts and when `CHANGELOG.md` holds git facts, with a command that prints those facts; comment or remove null-forgiving operators. The owner approved Prettier reformatting as a separate change | `agents/` rules not met | Each check runs in CI and passes | Nothing | 2026-11-27T22:55:34Z |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | H-2 | 2026-11-27T18:16:19Z |

### H-2 remaining steps

1. Retention warnings, deletion, and ZIP download of all records and files
   (REQ-DATA). Deletion must remove stored files as well as rows, including a
   performer account's saved images when the account is deleted (REQ-DATA-8);
   account deletion is not built.

## Decisions needed

| Question | Options | Recommendation | Updated |
| --- | --- | --- | --- |
| What validation applies to the addendum (H-18)? | A length limit and allowed content | Optional, up to 2,000 characters, line breaks allowed, only characters the record font can print, as for other fields | 2026-11-28T13:59:07Z |
| What does the document shown before signing look like (H-18)? | A page in the browser built from the same content as the PDF; draft PDF pages | A browser page: readable on phones, with the same wording and images in the same order, though line and page breaks differ | 2026-11-28T13:59:07Z |
| Push the branches while the repository is public? | Make it private first; push while public | Make it private first, unless publishing is intended | 2026-11-28T13:59:07Z |

## Known issues, risks, and unverified areas

Updated: 2026-11-27T22:55:34Z.

- Do not use real data yet: the statements are unreviewed and nothing deletes
  expired productions.
- The wording of the storage request has not had legal review. Include it with
  the statements, privacy policy, and terms.
- Declining relies on `Clear-Site-Data` to remove download receipt cookies; a
  browser that ignores it keeps them until the browser closes.
- A new invitation link after a rejection is not emailed; the producer copies it
  (H-3).
- The data handling statement says the record is deleted after the retention
  period. That deletion is not built (H-2 step 2), although pages show the date.
- A performer who submits without signing in and misses the 30-minute download
  cannot get a copy later; the producer can download it.
- If the process stops between writing a submission's files and committing it,
  the encrypted files remain with nothing referring to them.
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
- The Linux container has not been built or run since photo editing and PDF
  generation were added.
- HEIC decoding is tested on macOS arm64 with a generated file only (H-7).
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
- Saved performer images will be held with no expiry; cover this in the privacy
  policy.

## Environment and access notes

Updated: 2026-11-28T13:59:07Z.

- The owner pushes, or asks for a push. Nothing has been pushed, so this work
  exists only in the local repository.
- The GitHub repository was public when checked on 2026-11-28, although the
  owner described it as private on 2026-11-27, when accepting the commit email
  address.
- Development data and the development master key are in `Data/` (ignored by
  Git). Deployment secrets are read from files in `secrets/` (ignored by Git).
- The official domain is `signmy2257.com`; deploy with
  `SIGNMY_DOMAIN=signmy2257.com`.
- The owner may self-host the SMTP server.
- In the macOS command sandbox, build with `-m:1`; set
  `DOTNET_hostBuilder__reloadConfigOnChange=false` to run the application there.
  Full `dotnet format` and Docker do not run in it.

## Cleanup debt

Updated: 2026-11-27T18:16:19Z.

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
