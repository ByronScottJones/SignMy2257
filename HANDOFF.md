# Handoff

## Status

- Updated: 2026-11-27T17:14:11Z
- In flight: H-2 on `feature/invitations`, stacked on `feature/productions`,
  stacked on `feature/foundation`. Productions, invitations, and performer field
  checks are built.
- Verified 2026-11-27: 58 unit and 115 integration tests passed; whitespace
  formatting and Markdown lint passed.
- The owner confirmed passkeys and authenticator codes in a real browser, ran the
  full `dotnet format` check, and built the arm64 image on the foundation branch.
- Not verified: see H-7. The owner confirmed
  that the production form works in a browser.

## Resume here

Continue H-2 with image uploads (REQ-IMG). The decisions below are needed before
signing and PDF generation:

```bash
git switch feature/invitations
dotnet test SignMy2257.slnx
```

## In progress

H-2, in this order. Done: productions, deletion date display, `RetentionDays`,
performer invitations (REQ-PERF-1, REQ-PERF-2), and the performer fields with
their rules. The performer form checks entries and saves nothing yet. Remaining:

1. Image uploads, `OriginalImageDays`, and image removal (REQ-IMG).
2. Drawn signature, statements, saving the submission, and PDF generation
   (REQ-PERF-5, REQ-PERF-8, REQ-PERF-9, REQ-SIG, REQ-PDF).
3. Review marking, rejection, and resubmission (REQ-PROD-5, REQ-PERF-7).
4. Performer accounts and saved images (REQ-PERF-4, REQ-PERF-10, REQ-PERF-11).
5. Retention warnings, deletion, and ZIP download (REQ-DATA).

Emailing invitations (REQ-MSG) is part of H-3; producers copy links until then.
Prototype edits made before the rebuild are in the Git stash.
`ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`, and `assets/`
are untracked.

## Outstanding work

Owner of every item: Byron Scott Jones. Last updated: 2026-11-27T17:14:11Z.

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

- Confirm that the service qualifies for the QuestPDF Community license, or
  choose a paid license or another PDF library, before PDF generation is built.
- Supply or approve the data-handling statement and accuracy attestation that
  performers accept (REQ-PERF-8). Legal text should be reviewed by a lawyer.

## Known issues and risks

- The service has no performer workflow yet. Do not use it with real data.
- Legal review is needed for the retention period, the drawn signature, the
  form content, privacy obligations, and the effect of court rulings on 2257.
- The audit log covers company and security changes; image and PDF access
  arrives with H-2, as does upload rate limiting.
- The 90 percent coverage target for core rules has not been measured.
- HEIC support on amd64 and arm64 is unproven.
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
