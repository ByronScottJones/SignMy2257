# Agent guidance

Read this file, then [ENGINEERING.md](ENGINEERING.md), then
[HANDOFF.md](HANDOFF.md), then the newest [CHANGELOG.md](CHANGELOG.md) entries.

`ENGINEERING.md` is the source of truth. `HANDOFF.md` lists what is not built.

## Commands

```bash
dotnet test SignMy2257.slnx
npm ci && npm run format:check && npm run lint && npm test
npm run changelog:status
```

Create a migration with `dotnet ef migrations add <Name>`, using
`src/SignMy2257.Infrastructure` as both project and startup project, with
`--output-dir Persistence/Migrations`.

## Topic routing

These are project copies of the shared guidance. Load only what the task needs.

| Topic | File |
| --- | --- |
| Source code and project documents | [agents/coding.md](agents/coding.md) |
| Git, branches, commits, pull requests | [agents/git.md](agents/git.md) |
| C# and .NET | [agents/dotnet.md](agents/dotnet.md) |
| JavaScript | [agents/typescript.md](agents/typescript.md) |
| HTML and Razor markup | [agents/html.md](agents/html.md) |
| Markdown | [agents/markdown.md](agents/markdown.md) |
| Security | [agents/security.md](agents/security.md) |
| Command line | [agents/cli.md](agents/cli.md) |
| Database | [agents/database.md](agents/database.md) |
| Configuration | [agents/configuration.md](agents/configuration.md) |
| Accessibility | [agents/accessibility.md](agents/accessibility.md) |
| Testing | [agents/testing.md](agents/testing.md) |
| Containers | [agents/containers.md](agents/containers.md) |

## Project rules

- Never use real identity documents or personal data in tests or examples.
- Do not commit `Data/`, `logs/`, keys, or secrets.
