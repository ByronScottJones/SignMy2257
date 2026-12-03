# Deployment

How to run SignMy2257 on a host with Docker Compose. The first deployment steps
are in the [README](README.md#deploy-with-docker-compose); this guide covers what
comes after them. [ENGINEERING.md](ENGINEERING.md) is the source of truth for
behavior and settings.

The application is under development and must not be used with real data yet
(see [HANDOFF.md](HANDOFF.md)).

## What you need

- A host with Docker and Docker Compose, and a domain whose address records point
  at it. Caddy gets a certificate for that domain, so ports 80 and 443 must be
  reachable, unless Cloudflare is in front (see below).
- An SMTP server. Production refuses to start without one, because new accounts
  are confirmed by email.
- About 1 GiB of free memory for image processing.
- A copy of `secrets/master.key` kept somewhere separate from the host. Without it
  the stored records cannot be read.

## What runs

`compose.yaml` starts two services on a private network:

- `app`: the application, from the `Dockerfile`. It runs as user 1654 with a
  read-only file system, no added capabilities, and no new privileges. It writes
  only to the `data` volume and a temporary directory.
- `proxy`: Caddy. It ends HTTPS for `SIGNMY_DOMAIN`, redirects HTTP to HTTPS, and
  passes requests to `app`. It sends the application one `X-Forwarded-For`
  address, and the application trusts only the Compose network
  (`SignMy2257__TrustedProxies`).

All state is in the `data` volume, laid out as described in the directory layout
of ENGINEERING.md: the database, encrypted files, keys, backups, closed company
files, and `logs/honeypot.log`. Caddy's certificates are in the `caddy-data`
volume.

## Settings

Every setting, its default, and its rule are in the Configuration table of
ENGINEERING.md. `compose.yaml` sets the ones a deployment normally needs from
`SIGNMY_*` environment variables, which can go in a `.env` file beside it.
Secrets are read from files and are never passed as arguments.

To change a setting, edit the environment or `.env` and run
`docker compose up -d`, which recreates the container.

## Email

The application always uses TLS to the SMTP server (STARTTLS by default, or
`SIGNMY_SMTP_SECURITY=Tls`) and checks the server's certificate, including
whether it has been revoked. A certificate that carries no revocation
information (no CRL or OCSP address) is refused with "unable to get certificate
CRL", and no email is delivered. If your server's certificate is like that, set
`SIGNMY_SMTP_CHECK_REVOCATION=false`, which stops only the revocation check; the
rest of the certificate is still checked. Leave it at `true` otherwise.

## Health checks

`/health/live` answers while the process runs. `/health/ready` also checks the
database, the data directory, and the key. Both are public and show no detail
beyond the status. Caddy checks `/health/ready` every 2 seconds and sends no
traffic to an application that is not ready, so after a restart the site answers
again within a few seconds of the application becoming ready.

## Upgrading

```bash
git pull
docker compose up -d --build
```

The application applies database migrations when it starts, and first copies the
database to `/data/backups/` as `pre-migration-*.db`. To undo a failed
upgrade, see "Backups and restore" in the README.

## Backups

The application writes a daily copy of the database, files, keys, and closed
company files to `/data/backups/daily/` and keeps 14. These are on the same
volume as the data, so copy them off the host. The master key is not in them.
Restore steps are in the README. Nothing here has been exercised as a full
restore drill yet.

## Logs

Logs are JSON lines on standard output: `docker compose logs app`. They hold no
names, email addresses, tokens, or passwords. Requests to the decoy paths are
also written, one line each, to `logs/honeypot.log` in the data volume. The
application never prunes that file and the host does not rotate it yet, so it
grows with every probe (H-23 in the handoff).

## Behind Cloudflare

If Cloudflare proxies the domain, Caddy must trust Cloudflare's address ranges,
and no others, to name the visitor, or the application sees Cloudflare's
address for every visitor and the per-address rate limit counts them together.
The `Caddyfile` does this with the ranges in `cloudflare-ips.caddy`.

- Keep the ranges current. `tools/cloudflare-ranges.sh --check` says whether the
  file is out of date; `tools/cloudflare-ranges.sh` rewrites it. Restart the
  proxy afterwards.
- Do not set Cloudflare's "Pseudo IPv4" to overwrite headers, which replaces the
  visitor's address.
- Banning a visitor has to happen at Cloudflare. The host firewall sees only
  Cloudflare's addresses.

Without Cloudflare nothing needs changing: Caddy ignores forwarded addresses from
any sender it does not trust.

What has been checked: a Cloudflare tunnel to Caddy showed the visitor's real
address in the honeypot log, and `caddy validate` passes. Cloudflare's published
ranges reaching a Caddy with a public address over HTTPS has not been tried
(H-24 in the handoff).

## Instant notices through Pushover

Administrators can get a Pushover notice for decoy-path hits above a threshold,
and for producer registration, company creation and closing, revoked paid
status, and account deletion. They are off until both of these settings name
files:

- `SignMy2257__Pushover__TokenFile`: the application token.
- `SignMy2257__Pushover__GroupKeyFile`: the group key of the administrators.

`compose.yaml` does not set them. To add them, put each value in a file in
`secrets/` (owned by user 1654, mode 400), declare both in the `secrets` section
of `compose.yaml` as `master_key` is, list them under the `app` service, and set
the two settings to `/run/secrets/<name>`. The threshold and limits
(`HoneypotHits`, `HoneypotWindowMinutes`, `DailyLimit`) are in the Configuration
table. Notices hold no personal data and are lost if the application stops
before they are sent.

## Before real data

Launch needs more than a running deployment: a restore drill, a privacy policy,
terms, legal review, and accessibility and load checks. They are listed in the
handoff.
