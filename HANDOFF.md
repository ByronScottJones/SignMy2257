# Handoff

## Status

- Updated: 2026-11-27T15:14:13Z
- In flight: none. `ENGINEERING.md` records the owner's decisions. No new code
  exists.
- Verified 2026-11-27: the existing code builds with warnings, including a high
  severity advisory for `Microsoft.OpenApi` 2.4.1. There are no tests. CI and the
  Dockerfile use .NET 9.
- Not verified: runtime behavior. macOS AirPlay occupies port 5000.

## Resume here

Read [ENGINEERING.md](ENGINEERING.md), then start H-1:

```bash
git status
dotnet build
```

## In progress

Uncommitted work that predates the specification is in the working tree: changes
to `App.razor`, `Pages/Form.razor`, `Pages/Index.razor`, `Program.cs`,
`SignMy2257.csproj`, and `wwwroot/index.html`, plus untracked
`ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`, and `assets/`.
The owner has approved removing old code as
the rebuild needs; keep `assets/` unless the owner says otherwise.

## Outstanding work

Owner of every item: Byron Scott Jones. Last updated: 2026-11-27T15:14:13Z.

| ID | Work | Reason | Done when | Blocked by |
| --- | --- | --- | --- | --- |
| H-1 | Foundation: remove old code, projects, database, encrypted storage, accounts, tenant isolation, command line, container, CI, tests | Everything depends on it | REQ-AUTH, REQ-ORG, REQ-SEC, REQ-COMP verified | Nothing |
| H-2 | Core workflow: productions, invitations, submission, images, signature, PDF, retention | Main product | REQ-PROD-1, REQ-PROD-2, REQ-PERF, REQ-SIG, REQ-IMG, REQ-PDF, REQ-DATA verified | H-1 |
| H-3 | Plans, email, and administration | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 |
| H-5 | Launch: restore drill, privacy policy, terms, accessibility and load checks | Real data | Section 11 passes | H-3, H-4 |
| H-6 | Replace outdated documents | Documents describe features that do not work | Only accurate documents remain | H-2 |

## Decisions needed

| ID | Question | Recommendation |
| --- | --- | --- |
| Q-7 | 28 CFR 75.4 sets seven-year retention, longer than REQ-DATA-1. Is relying on producer downloads acceptable? | Confirm with counsel; require clear notice in the terms |
| Q-8 | Must the producer also draw a signature on the form? | Only if counsel requires it |

## Known issues and risks

- The current code has no authentication, allows path traversal through upload
  parameters (found by reading the code), and publishes `Data/*.json` into build
  output. Do not deploy it with real data.
- Legal review is needed for the retention period, the drawn signature, the
  form content, privacy obligations, and the effect of court rulings on 2257.
- Confirm QuestPDF license eligibility and test library license terms.
- HEIC support on amd64 and arm64 is unproven.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.

## Environment and access notes

- The owner may self-host the SMTP server.
- Repository visibility was not checked. If public, review the commit email
  setting and untracked files before pushing.

## Cleanup debt

- `Data/` and `logs/` hold local test output and are ignored by Git.
