# SignMy2257 engineering specification

- Status: proposed. This describes the system to be built. The current code
  does not implement it; see [HANDOFF.md](HANDOFF.md).
- Last reviewed against the code: 2026-11-27T15:07:02Z
- Base branch: `main`

The key words MUST, MUST NOT, SHOULD, and MAY are used as defined in RFC 2119.

## 1. Overview

### Purpose

SignMy2257 is a free or low-cost hosted service that lets producers collect
performer information and identity images and generate performer record forms
for 18 U.S.C. § 2257.

### Scope

- Many producer companies, each with many productions.
- Each production has one or more producer companies and any number of
  performers.
- Performers submit through an invitation link, with an optional account.
- PDF generation with embedded identity images.
- Manually recorded payments that unlock higher limits.
- Email delivery. SMS is a possible later addition.

### Non-goals

- Acting as custodian of records. Each producer is the custodian for their own
  records. The application generates forms.
- Storing depictions. The application stores titles, identifiers, and URLs, and
  MUST NOT accept video or other depiction uploads.
- Compliance indexing, inspection exports, retention scheduling, and generating
  the disclosure statement placed on works.
- Card payments or any payment processing.
- A public REST API.
- Automated identity or face verification.
- Legal advice or any guarantee of compliance.

### Audience

Engineers and coding agents building or maintaining the service, and the owner.

## 2. Requirements

### Accounts and access

| ID | Requirement |
| --- | --- |
| REQ-AUTH-1 | Users MUST register with an email address and a password of 12 to 128 characters, and MUST confirm the address before using a producer company. |
| REQ-AUTH-2 | Users MUST be able to add, name, and remove passkeys, and sign in with them. A password remains available. |
| REQ-AUTH-3 | Users MUST be able to reset a password by email. Responses MUST NOT reveal whether an address is registered. |
| REQ-AUTH-4 | Five failed sign-ins within 15 minutes MUST lock the account for 15 minutes. |
| REQ-AUTH-5 | Administrators MUST use a second factor: an authenticator code or a passkey with user verification. |
| REQ-AUTH-6 | The first administrator MUST be named by configuration. The application MUST NOT ship a default account or password. |
| REQ-AUTH-7 | Account emails (confirmation, reset, security notices) MUST be free to everyone and MUST NOT count against any plan limit. |

### Producers and productions

| ID | Requirement |
| --- | --- |
| REQ-ORG-1 | A user MUST be able to create a producer company and invite members. Roles are `Owner` and `Member`. Only owners manage members and company details. |
| REQ-ORG-2 | A company MUST record the fields in section 4, including its custodian of records. |
| REQ-PROD-1 | A company MUST be able to create, edit, and archive productions. |
| REQ-PROD-2 | The company that creates a production is its primary producer. A production has exactly one primary producer. |
| REQ-PROD-3 | The primary producer MUST be able to invite co-producer companies by email and remove them. |
| REQ-PROD-4 | Co-producers have read-only access to that production's details, participations, images, and PDFs. They MUST NOT change data, invite anyone, or see other productions. |

### Performers

| ID | Requirement |
| --- | --- |
| REQ-PERF-1 | The primary producer MUST be able to create one invitation per performer per production. |
| REQ-PERF-2 | An invitation link MUST be single-use for submission, expire after 14 days, be revocable and reissuable, and contain at least 128 bits of randomness. Only a hash of the token is stored. |
| REQ-PERF-3 | A performer MUST be able to submit without creating an account. |
| REQ-PERF-4 | A performer MAY create an account to prefill later submissions and to download their own PDFs. They MUST see only their own data. |
| REQ-PERF-5 | A submission MUST be stored as a snapshot for that production. Later profile edits MUST NOT change it. |
| REQ-PERF-6 | A performer MUST NOT be able to see any other performer's data. |
| REQ-PERF-7 | The primary producer MUST be able to reject a submission with a reason, which issues a new invitation. The rejected submission is retained until deleted. |
| REQ-PERF-8 | The submission page MUST name the producer company, show the production details, and require the performer to accept a data-handling statement and an accuracy attestation, recorded with a UTC time. |

### Images

| ID | Requirement |
| --- | --- |
| REQ-IMG-1 | Each submission MUST include an ID front image and a face image showing the performer's face together with the front of the ID. |
| REQ-IMG-2 | An ID back image MUST be required unless the ID type is passport. |
| REQ-IMG-3 | Accepted formats are JPEG, PNG, and HEIC, identified by decoding the content, never by file name or declared type. |
| REQ-IMG-4 | Each file MUST be at most 10,485,760 bytes and at least 1,000 pixels on its longer side. Decoded images MUST NOT exceed 50,000,000 pixels. |
| REQ-IMG-5 | The application MUST apply the orientation tag, remove all metadata, convert to JPEG at quality 90, and limit the longer side to 2,400 pixels. The upload as received is not kept. |
| REQ-IMG-6 | The producer MUST be able to view all three images before accepting a submission. Whether the face and ID are legible is judged by the producer. |

### PDF

| ID | Requirement |
| --- | --- |
| REQ-PDF-1 | A PDF MUST be generated when the producer accepts a submission. |
| REQ-PDF-2 | It MUST embed the ID front image, the face image, and the ID back image when present, each legible at Letter size. |
| REQ-PDF-3 | It MUST contain every producer, custodian, production, and performer field in section 4, the attestation with its time, the generation time in UTC, and page numbers as `Page N of M`. |
| REQ-PDF-4 | The title MUST be `18 U.S.C. § 2257 Performer Record`. It MUST NOT present itself as a government-issued form or mention the FBI. |
| REQ-PDF-5 | PDFs are immutable and versioned. Regeneration creates a new file, and the SHA-256 of each is stored. |
| REQ-PDF-6 | The file name MUST be `{participationId}_{yyyyMMddTHHmmssfffZ}.pdf` and MUST NOT contain personal data. |
| REQ-PDF-7 | The producer, co-producers, and the performer's account MAY download it, subject to access rules. |

### Plans, payments, and messaging

| ID | Requirement |
| --- | --- |
| REQ-PLAN-1 | Plan limits MUST be editable by an administrator without a redeploy, for a free tier and a paid tier. |
| REQ-PLAN-2 | An administrator MUST be able to override any limit for one company. |
| REQ-PLAN-3 | An administrator marks a company paid by setting a paid-through date, with optional amount, method, and reference. Each change is a new history entry naming the administrator. |
| REQ-PLAN-4 | A company is paid through 23:59:59 UTC of that date and free afterwards. |
| REQ-PLAN-5 | Expiry or a lowered limit MUST NOT delete or hide existing data or block viewing and downloading it. It blocks only new actions over the limit. |
| REQ-PLAN-6 | Limits MUST be enforced on the server at the time of the action. |
| REQ-PLAN-7 | A refused action MUST say which limit was reached, for example `Monthly email limit reached (0 of 0). You can still copy the invitation link.` |
| REQ-MSG-1 | Producer-initiated messages (invitations, reminders, completion notices) MUST count against the company's monthly email limit, reset at 00:00 UTC on the first day of the month. |
| REQ-MSG-2 | Producers MUST always be able to copy an invitation link, whatever the plan. |
| REQ-MSG-3 | Email MUST be sent through a configurable SMTP server behind a provider interface, with TLS required. |
| REQ-MSG-4 | Messages MUST NOT contain performer data or images. |
| REQ-MSG-5 | Each message MUST be logged with company, kind, time, and delivery status. Failures are retried up to 5 times with exponential backoff and count once. |
| REQ-MSG-6 | Invitations and reminders MUST be limited to 3 per recipient per 24 hours and include a way to stop further messages. |
| REQ-ADM-1 | Administrators MUST be able to search companies, view plan, expiry, and usage, mark paid, extend, revoke, override limits, and suspend or restore a company. |
| REQ-ADM-2 | Administrator pages MUST NOT show performer data, images, or PDFs. |

#### Limits

An empty value means unlimited. All values are editable.

| Limit | Free default | Paid default |
| --- | --- | --- |
| Producer-initiated emails per month | 0 | 500 |
| Active productions | unlimited | unlimited |
| Performer participations per production | unlimited | unlimited |
| Members per company | unlimited | unlimited |
| Stored data per company, in MiB | 500 | 10240 |

A suspended company cannot create, invite, or send. Its members can still view
and download its records.

#### Worked example

On 2026-12-01 an administrator marks a company paid through 2026-12-31 and
leaves the default limits. On 2026-12-20 the company sends its 12th invitation
email, which is allowed because 12 is at most 500. On 2027-01-01 at 00:00:00 UTC
the company is free. Its next email invitation is refused with the message in
REQ-PLAN-7. The producer copies the link instead, and all earlier PDFs still
download.

### Deletion

| ID | Requirement |
| --- | --- |
| REQ-DATA-1 | Records are kept until the producer deletes them or an account closure removes them. Nothing expires automatically. |
| REQ-DATA-2 | The primary producer MUST be able to delete a participation or an archived production, after a warning that retention is their legal duty and a typed confirmation. |
| REQ-DATA-3 | Before closing a company, the owner MUST be offered a download of all its PDFs. |
| REQ-DATA-4 | Deleting a performer account MUST NOT delete submissions held by producers. |
| REQ-DATA-5 | Deletion removes database rows and files. Copies in backups expire with the backup rotation. |

### Security and privacy

| ID | Requirement |
| --- | --- |
| REQ-SEC-1 | Every read and write of company data MUST be authorized on the server against the signed-in user's company and role. Unauthorized requests return 404. |
| REQ-SEC-2 | Images, PDFs, performer personal data, and session keys MUST be encrypted at rest as described in section 7. |
| REQ-SEC-3 | File paths MUST be built only from server-generated identifiers. |
| REQ-SEC-4 | Production deployments MUST serve HTTPS only, with secure, HTTP-only, same-site cookies and antiforgery protection on every state-changing request. |
| REQ-SEC-5 | Logs MUST NOT contain names, addresses, dates of birth, ID numbers, email addresses, tokens, or image content. |
| REQ-SEC-6 | Views and downloads of images and PDFs, and all changes, MUST be written to the audit log. |
| REQ-SEC-7 | Sign-in, registration, reset, invitation, and upload actions MUST be rate limited. Forwarded client addresses are trusted only from configured proxies. |

### Compatibility, accessibility, and performance

| ID | Requirement |
| --- | --- |
| REQ-COMP-1 | The service MUST run as a Linux container on amd64 and arm64, and for development on macOS, Linux, and Windows. |
| REQ-COMP-2 | The database and all persistent files MUST live outside the container and survive its replacement. |
| REQ-COMP-3 | Pages MUST work in the current versions of Safari, Chrome, Firefox, and Edge, including on phones. |
| REQ-A11Y-1 | Pages MUST meet WCAG 2.2 level AA: keyboard operation, visible focus, labelled controls, and errors tied to their fields. |
| REQ-PERFM-1 | On 2 CPU cores and 4 GiB of memory, pages SHOULD respond within 1 second and a PDF SHOULD generate within 10 seconds, with 20 concurrent users. |

## 3. External interfaces

### Web routes

| Route | Access |
| --- | --- |
| `/` | Public |
| `/account/*` | Public or signed in, as appropriate |
| `/invite/{token}` | Holder of a valid invitation |
| `/me` | Performer account |
| `/companies/{companyId}/*` | Company members |
| `/productions/{productionId}/*` | Primary and co-producers |
| `/admin/*` | Administrators |
| `/health/live`, `/health/ready` | Public, no detail beyond status |

### Command line

The executable accepts `-h`, `-H`, `--help`, `--HELP`, `-?`, `-V`, `--version`,
`--about`, `--format=<text|yaml|json>`, `-c <path>`, and `--config=<path>`.
`--version` prints `signmy2257 <version>`. `--about` follows the project copy of
[the CLI guidance](agents/cli.md). Exit codes are 0 for success, 1 for failure,
2 for invalid arguments, and 128 plus the signal number when terminated.

### Configuration

Sources, lowest priority first: defaults, `appsettings.json`,
`appsettings.{Environment}.json`, the `--config` file in place of both,
environment variables, command-line arguments. Invalid or missing required
values stop startup with exit code 1 and name the key.

| Environment variable | Default | Rule |
| --- | --- | --- |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Listening port behind the proxy |
| `SignMy2257__DataPath` | `/data` | Writable directory; `./Data` in development |
| `SignMy2257__MasterKeyFile` | none | Required. File holding 32 random bytes in Base64 |
| `SignMy2257__PublicBaseUrl` | none | Required. Absolute HTTPS URL used in links; HTTP allowed in development |
| `SignMy2257__AdminEmail` | none | Account granted the administrator role once its email is confirmed |
| `SignMy2257__TrustedProxies` | empty | Addresses or CIDR ranges |
| `SignMy2257__Smtp__Host` | none | Required in production |
| `SignMy2257__Smtp__Port` | `587` | 1 to 65535 |
| `SignMy2257__Smtp__Security` | `StartTls` | `StartTls` or `Tls` |
| `SignMy2257__Smtp__Username` | none | Optional |
| `SignMy2257__Smtp__PasswordFile` | none | Required when a username is set |
| `SignMy2257__Smtp__From` | none | Required in production; an email address |

Secrets are read from files and MUST NOT be passed as arguments.

## 4. Data

### Directory layout

```text
/data
  signmy2257.db            SQLite database
  files/{aa}/{fileId}.bin  encrypted images and PDFs; aa = first two characters of fileId
  keys/                    encrypted ASP.NET Core data protection keys
  backups/                 database copies made before migrations and on schedule
```

Identifiers are random UUIDs in lowercase hyphenated form.

### Entities

| Entity | Contents |
| --- | --- |
| `User`, `Passkey` | Sign-in identity |
| `ProducerOrg` | Company and custodian details, suspension state |
| `OrgMember` | User, company, role |
| `Production` | Production fields, archive state |
| `ProductionUrl` | URLs for a production |
| `ProductionProducer` | Production, company, `Primary` or `CoProducer` |
| `Performer` | Optional account link and reusable profile |
| `Participation` | Performer in a production: state and snapshot |
| `PerformerName` | Other names in a snapshot or profile |
| `Document` | Kind (`IdFront`, `IdBack`, `Face`), file, size, SHA-256 |
| `GeneratedPdf` | Participation, version, file, SHA-256, time |
| `Invitation` | Token hash, expiry, state |
| `PlanLimit`, `OrgLimitOverride` | Tier and company limits |
| `Entitlement` | Paid-through date, payment details, administrator, time |
| `MessageLog`, `Suppression` | Delivery history and opted-out addresses |
| `AuditEvent` | Actor, action, target identifier, UTC time |

Participation states: `Invited`, `Submitted`, `Accepted`, `Rejected`,
`Revoked`. Allowed changes are `Invited` to `Submitted` or `Revoked`, and
`Submitted` to `Accepted` or `Rejected`. An expired invitation stays `Invited`
and can be reissued. An accepted participation changes only by a new submission
through a new invitation.

### Input fields and validation

All text is trimmed, normalized to Unicode NFC, and rejected if it contains
control characters. Lengths are in characters. `R` means required.

| Field | R | Rule |
| --- | --- | --- |
| Company legal name | R | 1 to 200 |
| Producer contact legal name | R | 1 to 200 |
| Company address | R | Address; not a PO box |
| Custodian name | R | 1 to 200 |
| Custodian title | R | 1 to 100 |
| Custodian address | R | Address; not a PO box |
| Production title | R | 1 to 200 |
| Production identifier | | 0 to 100 |
| Date of original production | R | Date from 1990-01-01 to one year ahead |
| Production location | R | 1 to 300 |
| Production URLs | | Up to 50; absolute `http` or `https`; up to 2,000 each |
| Performer first name and last name | R | 1 to 100 each; a performer with one name enters it as last name and marks "no first name" |
| Performer middle name | | 0 to 100 |
| Stage name | R | 1 to 100 |
| Every other name used | R | Up to 50 of 1 to 200 each, or an explicit "none" |
| Date of birth | R | After 1900-01-01; age at least 18 on the date of original production |
| Performer address | R | Address |
| ID type | R | `Passport`, `DriverLicense`, or `NationalId` |
| ID number | R | 1 to 50 letters, digits, spaces, and hyphens |
| ID issuing country | R | ISO 3166-1 alpha-2 code |
| ID expiry date | R | On or after the date of original production |
| Social media accounts | | Up to 20; platform 1 to 50, account 1 to 100, URL optional |

An address is: line 1 (R, 1 to 200), line 2 (0 to 200), city (R, 1 to 100),
region (0 to 100, required for `US` and `CA`), postal code (0 to 20, required
for `US` and `CA`), and country (R, ISO 3166-1 alpha-2).

Age is computed on calendar dates. A person born 2008-12-15 is rejected for a
production dated 2026-12-14 and accepted for 2026-12-15. A 29 February birthday
counts from 1 March in a common year.

If the producer changes the date of original production, every participation in
the production MUST be rechecked. Any that now fail age or ID expiry are flagged
and cannot be accepted or regenerated.

## 5. Behavior

### Submission

1. The producer creates an invitation, then copies the link or emails it.
2. The performer opens the link. An invalid, expired, used, or revoked token
   shows `This invitation link is not valid. Ask the producer for a new one.`
3. The performer enters the fields, uploads the images, and attests.
4. The server validates everything. It stores nothing as submitted unless all
   fields and images pass. All errors are reported together.
5. In one transaction the participation becomes `Submitted` and the token is
   used. Of two concurrent submissions, only the first succeeds.
6. Unsubmitted uploads are deleted after 24 hours.

### Acceptance and PDF

1. The primary producer reviews the fields and images.
2. On acceptance the server rechecks age and ID expiry, generates the PDF,
   encrypts and stores it, and sets `Accepted`.
3. If generation or storage fails, the state stays `Submitted` and no partial
   file remains.

PDF order: title; producer and custodian; production; performer; ID details;
attestation; ID front; ID back; face image; generation time. Each image keeps
its aspect ratio and is not cropped.

## 6. Architecture

One ASP.NET Core application: a Blazor Web App with static server rendering,
adding interactivity only where a page needs it. Pages call application
services directly.

| Path | Responsibility |
| --- | --- |
| `src/SignMy2257.Web/` | Host, pages, authentication, command line |
| `src/SignMy2257.Core/` | Domain types, validation, authorization rules, plan limits |
| `src/SignMy2257.Infrastructure/` | Database, encrypted files, images, PDF, email, backups |
| `tests/SignMy2257.UnitTests/` | Rules without external resources |
| `tests/SignMy2257.IntegrationTests/` | HTTP, database, files, and email |

Data flow: browser, HTTPS reverse proxy, web application, authorization, service,
database and encrypted files. Email is queued in the database and sent by a
background worker, which resumes after restart.

SQLite runs in write-ahead log mode on a local disk, with foreign keys on and a
5 second busy timeout. Exactly one application instance may use a data
directory; a second instance MUST fail to start. Network file systems are not
supported.

Schema changes use migrations applied at startup, after a verified database copy
is written to `backups/`. A failed migration stops startup. Recovery is to
restore that copy and run the previous image. A database newer than the
application stops startup.

A daily backup of the database and files is written to `backups/`, keeping 14.
The operator MUST copy backups off the host. The master key is backed up
separately. Restore MUST be documented and tested.

## 7. Security and privacy

Trust boundaries are the internet to the proxy, the application to the data
volume, and the application to the SMTP server. All form fields, uploads, URLs,
headers, and tokens are untrusted.

| Threat | Mitigation |
| --- | --- |
| One company reads another's data | REQ-SEC-1, tested for every route |
| Leaked invitation link | Single use, expiry, revocation, shows no performer data |
| Stolen volume or backup | Encryption with a key held outside the volume |
| Malicious image | Content decoding, size and pixel limits, re-encoding, updated library |
| Account takeover | Passkeys, lockout, rate limits, second factor for administrators |
| Hostile file path | REQ-SEC-3 |
| Leaks through logs | REQ-SEC-5, tested |

Files use AES-256-GCM with a random data key and nonce per file, the data key
wrapped by the master key, and the file identifier as authenticated data.
Performer personal fields, ID details, and producer addresses are encrypted
column values using the same scheme. Account email addresses, company names,
production titles, identifiers, dates, and states are stored unencrypted.
Encrypted fields cannot be searched in the database.

Losing the master key makes encrypted data permanently unreadable. The running
server and anyone holding the key can read all data.

Permissions: the container runs as a non-root user, writes only to the data
directory and a temporary directory, and needs no added capabilities.

## 8. Errors and logging

| Failure | Result |
| --- | --- |
| Invalid configuration, unreadable key, wrong key, unwritable data directory | Startup fails, exit code 1 |
| Data directory is not a mounted volume in a production container | Startup fails, exit code 1 |
| Failed migration | Startup fails, exit code 1 |
| Authentication tag mismatch on a file or value | Request fails, error logged with the identifier |
| SMTP failure | Retried, then marked failed and shown to the producer |
| Disk full | The action fails with nothing partially saved; readiness fails |
| Unexpected error | Generic message with a correlation identifier |

Logs are structured JSON on standard output. `/health/ready` checks the
database, the data directory, and the key.

## 9. Technology and dependencies

New packages are pinned to exact versions when added, and the versions are
recorded here in the same change.

| Item | Version | Reason |
| --- | --- | --- |
| .NET and ASP.NET Core | 10.0 | Long-term support release |
| Blazor Web App, ASP.NET Core Identity | 10.0 | Pages, accounts, passkeys |
| Entity Framework Core with SQLite | 10.0 | Persistence and migrations |
| QuestPDF | 2026.2.4 | PDF generation; license conditions apply |
| Magick.NET | pinned when added | Decodes JPEG, PNG, and HEIC and re-encodes |
| MailKit | pinned when added | SMTP client with TLS |
| Serilog.AspNetCore | 8.0.2 | Structured logging |
| xUnit, FluentAssertions, NSubstitute | pinned when added | Tests; check license terms |

HEIC decoding on both container architectures MUST be proven by a test before
release.

## 10. Build, run, test, and release

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
dotnet format --verify-no-changes
npx --yes markdownlint-cli2 '**/*.md' '#.git/**'
```

Development run: `dotnet run --project src/SignMy2257.Web`.

The container image is multi-stage on .NET 10 images, has a `.dockerignore`
excluding data, logs, keys, and local settings, and is deployed behind a reverse
proxy such as Caddy that provides HTTPS. Compose mounts the data directory and
supplies the key and SMTP password as secrets.

CI runs build, tests, formatting, Markdown lint, a dependency vulnerability
check that fails on high severity, and an image build for both architectures.
Deployment is manual. Warnings are treated as errors.

## 11. Verification plan

| Requirements | Test |
| --- | --- |
| REQ-AUTH-* | Integration tests for each flow; manual passkey check per browser |
| REQ-ORG-*, REQ-PROD-*, REQ-SEC-1 | Matrix of every route and role, including cross-company attempts |
| REQ-PERF-* | Token reuse, expiry, concurrency, and isolation tests |
| REQ-IMG-* | Boundary sizes, wrong content with an image extension, orientation, metadata removal, HEIC |
| REQ-PDF-* | Extract text and images from a generated PDF; verify name and hash |
| REQ-PLAN-*, REQ-MSG-*, REQ-ADM-* | Controlled clock tests, including the worked example; fake SMTP server |
| REQ-DATA-* | Deletion removes rows and files; account deletion keeps submissions |
| REQ-SEC-2 to REQ-SEC-7 | Search data files and logs for known test values; check headers and limits |
| REQ-COMP-* | Replace the container and verify data; run on both architectures |
| REQ-A11Y-1 | Automated scan plus keyboard and screen reader review |
| REQ-PERFM-1 | Load test on the stated hardware |

Field rules in section 4 have boundary tests. Core rules require at least 90
percent line coverage. Test data is synthetic; real identity documents MUST NOT
be used.

## 12. Decisions

| ID | Decision | Rationale | Rejected | Consequence |
| --- | --- | --- | --- | --- |
| D-1 | Producers are custodians of records | The app only generates forms | Service as custodian | No inspection or retention features |
| D-2 | Performer accounts are optional | Low friction with reuse available | Required, or none | Two submission paths |
| D-3 | Co-producers are read-only | One party controls a record | Shared editing | Only the primary corrects records |
| D-4 | SQLite on an external volume | Low cost and simple operation | Database server | One instance only |
| D-5 | Application-level encryption | Protects stolen volumes and backups | Plain storage; encrypted database engine | No database search on encrypted fields |
| D-6 | Manual payments with a paid-through date and editable limits | No payment processor | Card billing, message credits | Administrator effort |
| D-7 | SMTP email first | A self-hosted server is possible | SMS first, because vendors restrict adult content | Operator manages deliverability |
| D-8 | Rebuild the structure instead of patching | Current design allows one performer per link and has no accounts | Incremental repair | Existing data is not migrated |
