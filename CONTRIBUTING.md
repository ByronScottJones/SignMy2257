# Contributing

SignMy2257 is a .NET 10 application. Start with [AGENTS.md](AGENTS.md), then
[ENGINEERING.md](ENGINEERING.md), which is the source of truth, then
[HANDOFF.md](HANDOFF.md), which lists the work that is open.

## Rules

- Never use real identity documents or personal data in tests, examples, issues,
  or pull requests.
- Do not commit `Data/`, `logs/`, keys, or secrets.
- Make each change on its own branch from `main`, and open a pull request for it.
  Do not push to `main`.
- Change `ENGINEERING.md` with the code when behavior changes. Tests read it and
  fail when the two disagree.

## Before you open a pull request

```bash
dotnet test SignMy2257.slnx
dotnet format SignMy2257.slnx --verify-no-changes --exclude src/SignMy2257.Infrastructure/Persistence/Migrations
npm ci && npm run format:check && npm run lint && npm test
npx --yes markdownlint-cli2@0.24.0 README.md ENGINEERING.md HANDOFF.md AGENTS.md CHANGELOG.md DEPLOYMENT.md SECURITY.md CONTRIBUTING.md "agents/*.md"
```

Warnings are treated as errors. The CI workflow runs only when a maintainer
starts it for a branch.

## Documents

- `CHANGELOG.md` gets one entry for each branch, newest first. A branch that only
  changes `HANDOFF.md` gets none.
- `HANDOFF.md` lists open work only. Remove an item when it is done.
- Neither holds pull request numbers, commit ids, or merge state. A test checks.

## Security problems

Report them privately, as [SECURITY.md](SECURITY.md) describes.
