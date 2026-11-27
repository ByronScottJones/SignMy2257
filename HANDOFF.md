# Handoff

## Status

- Updated: 2026-11-27T15:07:02Z
- In flight: none. `ENGINEERING.md` is a proposed specification awaiting the
  owner's answers under "Decisions needed". No new code exists.
- Verified 2026-11-27: the existing code builds with warnings, including a high
  severity advisory for `Microsoft.OpenApi` 2.4.1. There are no tests. CI and the
  Dockerfile use .NET 9.
- Not verified: runtime behavior. macOS AirPlay occupies port 5000.

## Resume here

Read [ENGINEERING.md](ENGINEERING.md), confirm the decisions below, then start
H-1:

```bash
git status
dotnet build
```

## In progress

Uncommitted work that predates the specification is in the working tree: changes
to `App.razor`, `Pages/Form.razor`, `Pages/Index.razor`, `Program.cs`,
`SignMy2257.csproj`, and `wwwroot/index.html`, plus untracked
`ENGINEERING_PROMPT.md`, `Full_Chat_History.md`, `TODO_LIST.md`, and `assets/`.
The owner decides whether to keep it.

## Outstanding work

Owner of every item: Byron Scott Jones. Last updated: 2026-11-27T15:07:02Z.

| ID | Work | Reason | Done when | Blocked by |
| --- | --- | --- | --- | --- |
| H-1 | Foundation: projects, database, encrypted storage, accounts, tenant isolation, command line, container, CI, tests | Everything depends on it | REQ-AUTH, REQ-ORG, REQ-SEC, REQ-COMP verified | Q-1 to Q-4 |
| H-2 | Core workflow: productions, invitations, submission, images, PDF | Main product | REQ-PROD-1, REQ-PROD-2, REQ-PERF, REQ-IMG, REQ-PDF, REQ-DATA verified | H-1 |
| H-3 | Plans, email, and administration | Paid access | REQ-PLAN, REQ-MSG, REQ-ADM verified | H-2 |
| H-4 | Co-producers | Shared productions | REQ-PROD-3, REQ-PROD-4 verified | H-2 |
| H-5 | Launch: restore drill, privacy policy, terms, accessibility and load checks | Real data | Section 11 passes | H-3, H-4 |
| H-6 | Replace outdated documents and remove the old code | Documents describe features that do not work | Only accurate documents remain | H-2 |

## Decisions needed

| ID | Question | Recommendation |
| --- | --- | --- |
| Q-1 | Is the face image in REQ-IMG-1 (face with ID front visible) the only face image, or is a separate portrait also needed? | One image |
| Q-2 | Accept the default limits, including no producer email on the free tier? | Accept; they are editable |
| Q-3 | Accept field lengths and rules in section 4, and the attestation in REQ-PERF-8 with no drawn signature? | Accept |
| Q-4 | Accept the new PDF title and removal of the sex offender certification? | Accept, after legal review |
| Q-5 | Accept keeping records until deleted (REQ-DATA-1 to REQ-DATA-5)? | Accept |
| Q-6 | Should old code stay in the repository during the rebuild? | Remove it in H-1; history keeps it |

## Known issues and risks

- The current code has no authentication, allows path traversal through upload
  parameters (found by reading the code), and publishes `Data/*.json` into build
  output. Do not deploy it with real data.
- Legal review is needed for the form content, privacy obligations, and the
  effect of court rulings on 2257.
- Confirm QuestPDF license eligibility and test library license terms.
- HEIC support on amd64 and arm64 is unproven.
- Hosting and SMTP delivery terms for adult-industry use are unchecked.

## Environment and access notes

- The owner may self-host the SMTP server.
- Repository visibility was not checked. If public, review the commit email
  setting and untracked files before pushing.

## Cleanup debt

- `Data/` and `logs/` hold local test output and are ignored by Git.
