# Security policy

## Reporting a vulnerability

Report it privately through GitHub:
<https://github.com/ByronScottJones/SignMy2257/security/advisories/new>

Do not open a public issue or pull request for a vulnerability, and do not post
it anywhere public until it is fixed.

Please include:

1. What the problem is and which part of the application or deployment files it
   affects.
2. Steps to reproduce it.
3. What an attacker could do with it.
4. A suggested fix, if you have one.

Never include real identity documents or other real personal data in a report.
Use made-up data, and test only against an installation of your own, never
against someone else's.

## Supported versions

The application is under development and has no releases. Only the current
`main` branch is looked after, and it must not be used with real data yet.

## What this project does about security

[ENGINEERING.md](ENGINEERING.md) section 7 lists the threats considered and how
each is met, and the security requirements (REQ-SEC) are in section 2. In short:
files and sensitive fields are encrypted with a master key kept outside the data
volume, access is checked per company, the container runs without privileges, and
logs hold no personal data.

## For operators

You are responsible for the host and its data. In particular:

- Keep `secrets/master.key` private, and back it up somewhere separate from the
  data. Anyone holding it and the data can read everything, and losing it makes
  the data unreadable.
- Serve the site only over HTTPS, which the Compose setup does through Caddy.
- Copy the daily backups off the host.
- Keep the host, Docker, and the images up to date, and rebuild the image to pick
  up fixes.
- If Cloudflare is in front, keep `cloudflare-ips.caddy` current.

[DEPLOYMENT.md](DEPLOYMENT.md) describes each of these.
