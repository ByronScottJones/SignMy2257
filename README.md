# SignMy2257

A service that lets producers collect performer information and identity images
and generate performer record forms for 18 U.S.C. § 2257. Each producer is the
custodian of their own records.

## Status

Under development; do not use it with real data. Accounts, passkeys, producer
companies, productions, performer invitations and accounts, photo adjustment,
signing, PDF records with a QR code, review and resubmission, encrypted storage,
retention and deletion, company closing, plan limits, recorded payments, and
administration, message opt-out, emailed invitations, reminders, and
completion notices, combined daily email, and co-producers exist.

## Run for development

Requires the .NET 10 SDK.

```bash
mkdir -p Data
openssl rand -base64 32 > Data/dev-master.key
dotnet run --project src/SignMy2257.Web
```

Open <http://localhost:8080> and accept the cookies and storage request; no form
works until then. Without a mail server, new accounts need no email
confirmation, and messages such as invitations and password resets are written to
`Data/dev-mail/`. Production requires a mail server.

## Appearance

Colors, fonts, spacing, and shape are named values at the top of
`src/SignMy2257.Web/wwwroot/app.css`. The logo is `logo-mark.png` and the page
icon `favicon.png` beside it.

## Test

```bash
dotnet test SignMy2257.slnx
dotnet format SignMy2257.slnx --verify-no-changes --exclude src/SignMy2257.Infrastructure/Persistence/Migrations
npm ci && npm run format:check && npm run lint && npm test   # browser scripts; needs Node.js
npx --yes markdownlint-cli2@0.24.0 README.md ENGINEERING.md HANDOFF.md AGENTS.md CHANGELOG.md DEPLOYMENT.md SECURITY.md CONTRIBUTING.md "agents/*.md"
```

## Deploy with Docker Compose

1. Create the secrets. The container runs as user 1654, which must read them.

   ```bash
   mkdir -p secrets
   openssl rand -base64 32 > secrets/master.key
   touch secrets/smtp_password
   sudo chown 1654 secrets/*
   sudo chmod 400 secrets/*
   ```

2. Set `SIGNMY_DOMAIN`, `SIGNMY_SMTP_HOST`, `SIGNMY_SMTP_FROM`, and
   `SIGNMY_ADMIN_EMAIL`, plus `SIGNMY_SMTP_USERNAME` if the server needs a
   password, which goes in `secrets/smtp_password`.
   The official service uses `SIGNMY_DOMAIN=signmy2257.com`. The domain is
   printed into each record's QR code, so choose it before making real records.
3. Optionally set `SIGNMY_RETENTION_DAYS` (default 365, at least 31), the days
   after its last update that a production is due for deletion, and
   `SIGNMY_ORIGINAL_IMAGE_DAYS` (default 30), the days after submission that
   separate image files are deleted. The PDF keeps them. Image processing needs
   about 1 GiB of free memory.
4. If Cloudflare proxies the domain, run `tools/cloudflare-ranges.sh --check`
   now and then and, when it says the file is out of date, run
   `tools/cloudflare-ranges.sh` and restart the proxy. Caddy trusts only those
   ranges to name the visitor. Do not set Cloudflare's "Pseudo IPv4" to
   overwrite headers.
5. Run `docker compose up -d --build`.

**Back up `secrets/master.key` somewhere separate. Without it the stored records
cannot be read.**

## Closed companies

When an owner closes a company, its records are removed and an encrypted ZIP and
restore script stay in `/data/closures/<company id>/` until the date the last
production would have been deleted. To restore one, stop the application, then
run the image with the same volume, settings, and master key:

```bash
docker compose stop app                                      # the commands need the data directory
docker compose run --rm app --list-closures                  # ids, dates, and names
docker compose run --rm app --restore-company=<company id>   # restore one
docker compose start app
```

The records and PDFs return; separate images, signatures, and unused invitation
links do not. Members return if an account with their confirmed email address
exists, so an owner may need to register again first.

## Backups and restore

The application writes a daily copy of the database, files, keys, and closed
company files to `/data/backups/daily/`, keeping 14. Copy them off the host.

To restore, stop the application, replace `signmy2257.db`, `files/`, `keys/`,
and `closures/` in the data volume with one daily copy, delete `signmy2257.db-wal` and
`signmy2257.db-shm`, keep user 1654 as the owner, and start the application with
the same master key. To undo a failed upgrade, restore the
`pre-migration-*.db` copy as `signmy2257.db` and run the previous image.

The application removes stored files more than a day old that its database does
not name. Before starting it with a database older than its files, copy the data
volume.

## Project documents

- [Engineering specification](ENGINEERING.md)
- [Deployment](DEPLOYMENT.md)
- [Security policy](SECURITY.md)
- [Contributing](CONTRIBUTING.md)
- [Handoff](HANDOFF.md)
- [Changelog](CHANGELOG.md)
- [Agent guidance](AGENTS.md)
- [License](LICENSE)

PDF records are made with
[KillerPdf.Engine](https://github.com/SteveTheKiller/KillerPDF/tree/main/engine)
(Mozilla Public License 2.0) and set in Liberation Sans
(SIL Open Font License 1.1).
