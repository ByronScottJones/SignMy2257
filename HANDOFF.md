# Handoff

## Status

- Updated: 2026-11-27T16:39:10Z
- In flight: none. The foundation (H-1) is on `feature/foundation`.
- Verified 2026-11-27: 19 unit and 64 integration tests passed; whitespace
  formatting and Markdown lint passed.
  The owner ran the full `dotnet format` check, built the arm64 container image
  with Podman, and started the application locally.
  The owner confirmed a passkey and an authenticator code in a real browser.
- Not verified: see H-7.

## Resume here

Complete H-7, then start H-2:

```bash
git switch feature/foundation
dotnet test SignMy2257.slnx
```

## In progress

No other branch is in progress. Prototype edits made before the rebuild are in
the Git stash. `ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`,
and `assets/` are untracked.

## Outstanding work

Owner of every item: Byron Scott Jones. Last updated: 2026-11-27T16:39:10Z.

| ID | Work | Reason | Done when | Blocked by |
| --- | --- | --- | --- | --- |
| H-7 | Verify the foundation: amd64 container build, Compose deployment, passkeys in the other supported browsers, real SMTP delivery, keyboard and screen reader review | Not yet run | CI passes and the manual checks are recorded | Nothing |
| H-2 | Core workflow: productions, invitations, submission, images, signature, PDF, retention | Main product | REQ-PROD-1, REQ-PROD-2, REQ-PERF, REQ-SIG, REQ-IMG, REQ-PDF, REQ-DATA verified | H-1 |
| H-3 | Plans, email, and administration | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 |
| H-5 | Launch: restore drill, privacy policy, terms, accessibility and load checks | Real data | Section 11 passes | H-3, H-4 |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | H-2 |

## Decisions needed

None.

## Known issues and risks

- The service has no performer workflow yet. Do not use it with real data.
- Legal review is needed for the retention period, the drawn signature, the
  form content, privacy obligations, and the effect of court rulings on 2257.
- The audit log covers company and security changes; image and PDF access
  arrives with H-2, as does upload rate limiting.
- The 90 percent coverage target for core rules has not been measured.
- Confirm QuestPDF license eligibility.
- HEIC support on amd64 and arm64 is unproven.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.

## Environment and access notes

- The owner may self-host the SMTP server.
- In the macOS command sandbox, build with `-m:1`; set
  `DOTNET_hostBuilder__reloadConfigOnChange=false` to run the application there.
  Full `dotnet format` and Docker do not run in it.
- Repository visibility was not checked. If public, review the commit email
  setting and untracked files before pushing.

## Cleanup debt

- `Data/`, `logs/`, `bin/`, `obj/`, `wwwroot/`, and
  `appsettings.Development.json` in the repository root are ignored prototype
  leftovers.
