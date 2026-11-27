# Handoff

## Status

- Updated: 2026-11-27T18:01:13Z
- In flight: H-2 on `feature/images`, stacked on `feature/invitations`,
  `feature/productions`, and `feature/foundation`. A performer can upload and
  adjust photos, sign, and submit; the producer can view the record and download
  the PDF.
- Verified 2026-11-27: 69 unit and 194 integration tests passed; whitespace
  formatting and Markdown lint passed. In Chrome on a desktop: photo adjustment,
  drawn signature, and submission. A generated PDF was inspected visually.
- The owner confirmed passkeys and authenticator codes in a real browser, ran the
  full `dotnet format` check, and built the arm64 image on the foundation branch.
- Not verified: see H-7. The owner confirmed
  that the production form works in a browser.

## Resume here

Continue H-2 with review marking, rejection, and resubmission:

```bash
git switch feature/images
dotnet test SignMy2257.slnx
```

## In progress

H-2, in this order. Done: productions, `RetentionDays`, invitations, performer
fields, image uploads and adjustments, signature, statements, submission, PDF
generation, the producer's record view, and removal of separate images
(REQ-PERF-1, 2, 3, 5, 6, 8, 9; REQ-IMG; REQ-SIG; REQ-PDF-1 to 6). Remaining:

1. Review marking, rejection with a new invitation, resubmission, and flagging
   records that differ from changed production details (REQ-PROD-5, REQ-PERF-7).
2. Performer accounts and saved images (REQ-PERF-4, REQ-PERF-10, REQ-PERF-11,
   REQ-PDF-7 for performers).
3. Retention warnings, deletion, and ZIP download (REQ-DATA). Deletion must
   remove stored files as well as rows.

Emailing invitations (REQ-MSG) is part of H-3; producers copy links until then.
Prototype edits made before the rebuild are in the Git stash.
`ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`, and `assets/`
are untracked.

## Outstanding work

Owner of every item: Byron Scott Jones. Last updated: 2026-11-27T18:01:13Z.

| ID | Work | Reason | Done when | Blocked by |
| --- | --- | --- | --- | --- |
| H-7 | Verify the foundation: amd64 container build, Compose deployment, passkeys in the other supported browsers, real SMTP delivery, keyboard and screen reader review | Not yet run | CI passes and the manual checks are recorded | Nothing |
| H-2 | Core workflow: productions, invitations, submission, images, signature, PDF, retention | Main product | REQ-PROD-1, REQ-PROD-2, REQ-PERF, REQ-SIG, REQ-IMG, REQ-PDF, REQ-DATA verified | H-1 |
| H-8 | Finish checking the theme: a real phone at 320 to 400 pixels, other browsers, keyboard and screen reader review | Checked only in Chrome on a desktop, narrowest 406 pixels | REQ-UI-4 recorded as verified | Nothing |
| H-3 | Plans, email, and administration | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 |
| H-5 | Launch: restore drill, privacy policy, terms, accessibility and load checks | Real data | Section 11 passes | H-3, H-4 |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | H-2 |

## Decisions needed

- Have a lawyer review the data handling statement and the attestation drafted in
  `src/SignMy2257.Core/Statements.cs`, then change its version. Remove the
  "still being built" notice on the performer pages only after that.

## Known issues and risks

- Do not use real data yet: the statements are unreviewed, and nothing deletes
  expired productions or rejects a bad submission.
- Signature drawing and corner dragging have not been tried on a touch screen,
  and the producer's record page has not been viewed in a browser.
- KillerPdf.Engine is young and changes often (its license changed from GPL-3.0
  to MPL-2.0 in 1.9.5). Check the license before upgrading. The font is read
  from resources inside the package; a test fails if they move.
- Image processing needs about 1 GiB of free memory.
- Legal review is needed for the retention period, the drawn signature, the
  form content, privacy obligations, and the effect of court rulings on 2257.
- The 90 percent coverage target for core rules has not been measured.
- HEIC decoding is tested on macOS arm64 with a generated file only. It is
  unproven in the Linux containers and with photos from real phones (CI covers
  Linux amd64). Part of H-7.
- `dotnet list package --vulnerable` hangs in the macOS command sandbox; the
  restore audit still fails the build on high severity advisories.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.
- Nothing deletes expired productions yet, although pages show the date.
- Review status is not part of the PDF, so downloaded copies do not show it.
- The logo is a raster crop of artwork supplied by the owner (550 by 480). A
  vector original would be sharper at large sizes; its usage rights were not
  checked.
- Saved performer images will be held with no expiry; cover this in the privacy
  policy.

## Environment and access notes

- The owner may self-host the SMTP server.
- In the macOS command sandbox, build with `-m:1`; set
  `DOTNET_hostBuilder__reloadConfigOnChange=false` to run the application there.
  Full `dotnet format` and Docker do not run in it.
- The GitHub repository is private, and the owner accepts the commit email
  address (confirmed by the owner 2026-11-27). Nothing has been pushed.

## Cleanup debt

- `Data/`, `logs/`, `bin/`, `obj/`, `wwwroot/`, and
  `appsettings.Development.json` in the repository root are ignored prototype
  leftovers.
