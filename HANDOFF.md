# Handoff

## Status

- Updated: 2026-11-27T20:58:16Z
- In flight: H-2. Photos, signing, submission, PDF records, review, rejection,
  and resubmission work. Performer accounts and retention remain. The review work
  on `feature/review` is complete.
- Verified 2026-11-27 on macOS arm64:
  - Build: no errors. A Linux arm64 publish succeeded before the last changes to
    image processing and PDF layout.
  - Tests: 73 unit and 211 integration tests passed.
  - Whitespace formatting and Markdown lint passed.
  - Chrome on a desktop: photo adjustment, drawn signature, and submission.
  - A generated PDF was inspected visually, and macOS Vision read its QR code.
    The signed-out record page was checked over HTTP.
  - Review, rejection, resubmission, and change flags are covered by automated
    tests only.
- CI has not run: no branch has been pushed.
- Confirmed by the owner on earlier branches: passkeys and authenticator codes
  in a real browser, the production form, a full `dotnet format` check, and an
  arm64 image build.

## Resume here

The next step is item 1 under H-2: performer accounts and saved images. H-12 is
small and independent, if a quick change is preferred.

```bash
git switch feature/review
dotnet test SignMy2257.slnx
```

To try the current work, run the application, create a new invitation, open it
in a private window, add photos, enter details, sign, and submit. Then choose
"View record" on the production's performers page. Use made-up details and test
pictures only. Starting the application applies pending database migrations
after copying the database to `Data/backups/`.

```bash
dotnet run --project src/SignMy2257.Web
```

## In progress

Each branch below contains the one before it, and `feature/review` contains
them all. None has an upstream branch.

| Branch | State | Left to do |
| --- | --- | --- |
| `docs/engineering-spec` | Specification and agent guidance, committed | Nothing |
| `feature/foundation` | Accounts, companies, encrypted storage, committed | H-7 checks |
| `feature/productions` | Productions and theme, committed | H-8 checks |
| `feature/invitations` | Performer invitations and field checks, committed | Nothing |
| `feature/images` | Photos, signing, and PDF records, committed | Nothing |
| `feature/record-qr` | QR code and public record summary, committed | H-8 phone scan |

## Outstanding work

In priority order. Owner of every item: Byron Scott Jones.

| ID | Work | Reason | Done when | Blocked by | Updated |
| --- | --- | --- | --- | --- | --- |
| H-2 | Finish the core workflow, in the order listed below this table | Main product | REQ-PERF, REQ-PDF-7, REQ-DATA verified | Nothing | 2026-11-27T20:57:59Z |
| H-7 | Verify the foundation: amd64 container build, Compose deployment, passkeys in the other supported browsers, real SMTP delivery, keyboard and screen reader review, HEIC on Linux and from real phones | Not yet run | CI passes and the manual checks are recorded | Pushing, for CI | 2026-11-27T18:16:19Z |
| H-8 | Finish checking the pages: a real phone at 320 to 400 pixels, touch dragging of crop corners, touch signing, the producer's record and review pages, other browsers, keyboard and screen reader review | Checked only in Chrome on a desktop | REQ-UI-4, REQ-IMG-8, REQ-SIG verified on those devices | Nothing | 2026-11-27T20:57:59Z |
| H-3 | Plans, email, and administration, including emailing invitations | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 | 2026-11-27T18:16:19Z |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 | 2026-11-27T18:16:19Z |
| H-5 | Launch: restore drill, privacy policy, terms, legal review, accessibility and load checks | Real data | Section 11 of `ENGINEERING.md` passes | H-3, H-4 | 2026-11-27T18:16:19Z |
| H-10 | Let recipients opt out of email and SMS messages. REQ-MSG-6 already asks for a way to stop invitations and reminders by email; SMS is not yet in scope | Requested by the owner | Requirements cover both channels in `ENGINEERING.md`; an opted-out address or number receives nothing further of the kinds covered | H-3; the opt-out decision below | 2026-11-27T20:55:48Z |
| H-11 | Ask visitors to accept before the site stores any cookie or secret in their browser: sign-in, anti-forgery, theme, upload and receipt cookies, and passkeys. The anti-forgery cookie is currently set on the first page view | Requested by the owner | The requirement is in `ENGINEERING.md`; a first visit stores nothing before acceptance; each kind of storage is listed to the visitor | The acceptance decision below | 2026-11-27T20:55:48Z |
| H-12 | In the PDF, put the ID front, ID back, and face images together on one page, in a grid with a header above each, every image scaled to fit a quarter-page block. This changes the PDF order in `ENGINEERING.md`; earlier records are not regenerated | Requested by the owner | All images of a record are on one page, uncropped, with proportions kept and still legible (REQ-PDF-2), with or without an ID back | Nothing | 2026-11-27T20:57:59Z |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | H-2 | 2026-11-27T18:16:19Z |

### H-2 remaining steps

1. Performer accounts and saved images (REQ-PERF-4, REQ-PERF-10, REQ-PERF-11,
   REQ-PDF-7 for performers).
2. Retention warnings, deletion, and ZIP download (REQ-DATA). Deletion must
   remove stored files as well as rows.

## Decisions needed

| Question | Options | Recommendation | Updated |
| --- | --- | --- | --- |
| Is the wording of the data handling statement and attestation in `src/SignMy2257.Core/Statements.cs` acceptable? It is an unreviewed draft. | Have a lawyer review it now; review it with the privacy policy and terms before launch; launch without review | Have a lawyer review it before any real data. Then change the statement version and remove the "still being built" notice on the performer pages | 2026-11-27T18:16:19Z |
| Which messages can be opted out of (H-10)? | Invitations and reminders only; also completion and retention notices; every message including account security | Everything except messages the account holder needs for access and security, and retention warnings before records are deleted. Confirm what the law requires for SMS | 2026-11-27T20:55:48Z |
| What happens when a visitor declines storage (H-11)? | Block the whole site; allow reading but no forms; set strictly necessary cookies without asking and ask only for the rest | Allow reading, and explain that forms, sign-in, and uploads need the necessary cookies. Remember the answer itself in one cookie. Offer no optional storage until there is some | 2026-11-27T20:55:48Z |

## Known issues, risks, and unverified areas

Updated: 2026-11-27T20:58:16Z.

- Do not use real data yet: the statements are unreviewed and nothing deletes
  expired productions.
- A new invitation link after a rejection is not emailed; the producer copies it
  (H-3).
- The data handling statement says the record is deleted after the retention
  period. That deletion is not built (H-2 step 2), although pages show the date.
- A performer who misses the 30-minute download cannot get a copy until
  performer accounts exist; the producer can download it.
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
- The 90 percent coverage target for core rules has not been measured.
- `dotnet list package --vulnerable` hangs in the macOS command sandbox; the
  restore audit still fails the build on high severity advisories.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.
- Review status is not part of the PDF, so downloaded copies do not show it.
- The logo is a raster crop of artwork supplied by the owner (550 by 480). A
  vector original would be sharper at large sizes; its usage rights were not
  checked.
- Saved performer images will be held with no expiry; cover this in the privacy
  policy.

## Environment and access notes

Updated: 2026-11-27T20:58:16Z.

- The owner pushes, or asks for a push. Nothing has been pushed, so this work
  exists only in the local repository.
- The GitHub repository is private, and the owner accepts the commit email
  address (confirmed by the owner 2026-11-27).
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
