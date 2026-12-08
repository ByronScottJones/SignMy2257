# SignMy2257 engineering specification

- Status: partly built. Accounts, producer companies, productions, storage,
  security, and deployment exist; see [HANDOFF.md](HANDOFF.md) for what does not.
- Last reviewed against the code: 2026-12-03T22:22:26Z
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
- Drawn performer signatures.
- Saved identity images that a performer account can apply to new forms.
- PDF generation with embedded identity images and the signature.
- Automatic deletion of inactive productions.
- Manually recorded payments that unlock higher limits.
- Email delivery. SMS is a possible later addition.

### Non-goals

- Acting as custodian of records. Each producer is the custodian for their own
  records. The application generates forms.
- Storing depictions. The application stores titles, identifiers, and URLs, and
  MUST NOT accept video or other depiction uploads.
- Compliance indexing, inspection exports, long-term archiving for legal
  retention periods, and generating the disclosure statement placed on works.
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
| REQ-AUTH-1 | Users MUST register with an email address and a password of 12 to 128 characters, and MUST confirm the address before using a producer company. When no SMTP server is configured, which only development allows, accounts are created already confirmed and startup logs a warning. |
| REQ-AUTH-2 | Users MUST be able to add, name, and remove passkeys, and sign in with them. A password remains available. |
| REQ-AUTH-3 | Users MUST be able to reset a password by email. Responses MUST NOT reveal whether an address is registered. |
| REQ-AUTH-4 | Five failed sign-ins, each within 15 minutes of the one before, MUST lock the account for 15 minutes. |
| REQ-AUTH-5 | Administrators MUST use a second factor: an authenticator code or a passkey with user verification. |
| REQ-AUTH-6 | The first administrator MUST be named by configuration. The application MUST NOT ship a default account or password. |
| REQ-AUTH-7 | Account emails (confirmation, reset, security notices) MUST be free to everyone and MUST NOT count against any plan limit. |

### User profile

| ID | Requirement |
| --- | --- |
| REQ-PROFILE-1 | Every account, whether used to produce or to perform, MUST have a profile holding that person's own information: contact details, saved photos and details, and security settings, each reached from the profile. |
| REQ-PROFILE-2 | A person MUST be able to add, view, change, and delete any number of email addresses, phone numbers, stage names, and social media links, up to the limits in section 4, each stored as its own encrypted record belonging to the account. Every kind MUST allow several records per account, including several social accounts on one platform and one account name on several platforms; only an exact repeat, ignoring case, is refused. Only that account may see or change them. |
| REQ-PROFILE-3 | Profile email addresses and phone numbers MUST NOT be used to sign in or to send messages, and MUST NOT be put on records. The sign-in address stays separate. |
| REQ-PROFILE-4 | Profile stage names and social links MAY fill a performer form, only when the performer chooses, for the performer to check before signing. |
| REQ-PROFILE-5 | Saved entries of each kind MUST be shown in a grid with `Edit` and `Delete` for each row. Entry fields MUST NOT be repeated per entry: each kind has one form, which adds an entry, or changes the one chosen with `Edit` (`?edit={id}`) and offers `Cancel`. `Delete` MUST first ask for confirmation, naming the entry and saying it cannot be undone (`?delete={id}`), with `Cancel`; only the confirmation removes it, and sending that again is harmless. A successful change redirects, so reloading does not repeat it; a refused one keeps what was typed. In a narrow space each row MUST stack, keeping its actions visible without sideways scrolling. |

### Producers and productions

| ID | Requirement |
| --- | --- |
| REQ-ORG-1 | A user MUST be able to create a producer company and invite members. Roles are `Owner` and `Member`. Only owners manage members and company details, and a company keeps at least one owner. Member invitations are account emails (REQ-AUTH-7), work once for the invited confirmed address, expire after 14 days, and are limited to 3 per address per 24 hours. |
| REQ-ORG-2 | A company MUST record the fields in section 4, including its custodian of records. |
| REQ-PROD-1 | Any member of a company MUST be able to create, edit, archive, and restore its productions. An archived production cannot be edited until restored. |
| REQ-PROD-2 | The company that creates a production is its primary producer. A production has exactly one primary producer. |
| REQ-PROD-3 | An owner of the primary producer MUST be able to invite co-producer companies by email and remove them. An owner of the invited company, signed in with that address, accepts for it. The invitation email is free, carries an opt-out link, and the link is also shown to the inviter. It works once, for 14 days, and an address receives at most 3 in 24 hours. |
| REQ-PROD-4 | Co-producers have read-only access to that production's details, participations, images, and PDFs. They MUST NOT change data, invite anyone, or see other productions. |
| REQ-PROD-5 | Each submission MUST show `Not yet reviewed` until a member of the primary producer marks it reviewed, recording the member and UTC time. The mark appears in the application, not in the PDF, and is not an approval. |
| REQ-PROD-6 | An owner of a co-producer company MUST be able to withdraw it from a production, and the primary producer's owners are then emailed. |

### Performers

| ID | Requirement |
| --- | --- |
| REQ-PERF-1 | The primary producer MUST be able to create one invitation per performer per production, identified by a reference only that production's producers see. A second unrevoked invitation with the same reference, ignoring case, is refused. |
| REQ-PERF-2 | An invitation link MUST be single-use for submission, expire after 14 days, be revocable and reissuable until submitted, and contain at least 128 bits of randomness. Only a hash of the token is stored, so the link is shown once; reissuing replaces it. Links do not work while the production is archived. |
| REQ-PERF-3 | A performer MUST be able to submit without creating an account. |
| REQ-PERF-4 | A performer MAY create an account to prefill later submissions, save identity images (REQ-PERF-10), and download their own PDFs. They MUST see only their own data. |
| REQ-PERF-5 | Each submission MUST be stored as a snapshot of the producer, custodian, production, and performer data shown at signing. Later edits MUST NOT change it. |
| REQ-PERF-6 | A performer MUST NOT be able to see any other performer's data. |
| REQ-PERF-7 | The primary producer MUST be able to reject a submission with a reason and request resubmission, which issues a new invitation. Producers do not approve submissions. Rejected submissions and their PDFs are kept, marked as rejected, until the production is deleted. |
| REQ-PERF-8 | The signing step MUST name every producer company that can see the submission, state that co-producers added later can also see it, show the production details, and require the performer to accept a data-handling statement and an accuracy attestation and to draw a signature, recorded with a UTC time. |
| REQ-PERF-9 | After submitting, a performer MUST be able to download their PDF from the confirmation page for 30 minutes in the same browser session, without an account. |
| REQ-PERF-10 | A performer with a confirmed account MUST be able to upload, view, replace, and delete one saved ID front, ID back, and face image. |
| REQ-PERF-11 | When filling out a form, a signed-in performer MUST be able to choose to apply saved images. Nothing is applied or shown to a producer without that choice. The submission keeps its own copy, so later changes to saved images do not affect it. The performer still signs each form. |
| REQ-PERF-12 | Signing MUST take two steps. The first collects everything except the signature. The second MUST show the performer a visual representation of the final document, with their details, images, and every statement they are agreeing to, before the signature area. The performer MUST be able to go back and change anything. The final PDF is generated only when the signed second step is submitted, and MUST match what was shown. |
| REQ-PERF-13 | The second step MUST offer an optional text box for an addendum written by the performer. A submitted addendum MUST appear in the PDF, identified as the performer's, and be covered by the signature; changing it after signing clears the signature. An addendum is at most 2,000 characters, may hold line breaks, and only characters the record font can print. |
| REQ-PERF-14 | An account MUST NOT belong to a producer company through performing. One account MAY submit to any number of companies and MAY also own or belong to companies. Performing MUST NOT give access to a producer's pages. |

### Signature

| ID | Requirement |
| --- | --- |
| REQ-SIG-1 | The performer MUST draw a signature with a finger, stylus, or mouse. Typed names and uploaded signature files are not accepted. |
| REQ-SIG-2 | The signature area MUST work on phones, offer a clear button, and state what is being signed. |
| REQ-SIG-3 | The server MUST accept only a PNG of 600 to 2,400 by 200 to 800 pixels, at most 1,048,576 bytes, whose marked pixels span at least 100 pixels horizontally and 20 vertically. It re-encodes the image without metadata. |
| REQ-SIG-4 | Changing the addendum or an agreement after signing MUST clear the signature, and a record whose details, photos, producer, production, or statements changed after the review page was opened MUST NOT be accepted. |
| REQ-SIG-5 | In the browser, the performer forms MUST be checked as each field changes, showing a field's problem beneath it once the performer has changed or left it, with a list that names each unfinished item and links to it: above `Continue to review` for details and photos, and above the signature area for the statements and addendum. The signature area MUST stay disabled while its list has items. The checks cover required values, dates, age, ID expiry, country codes, ID number characters, other names, social media lines, and addendum length. The server MUST still validate everything, including rules the browser does not check, such as whether the record font can print the text. |

### Images

| ID | Requirement |
| --- | --- |
| REQ-IMG-1 | Each submission MUST include an ID front image and a face image showing the performer's face together with the front of the ID. |
| REQ-IMG-2 | An ID back image MUST be required unless the ID type is passport. |
| REQ-IMG-3 | Accepted formats are JPEG, PNG, and HEIC, identified by decoding the content, never by file name or declared type. |
| REQ-IMG-4 | Each file MUST be at most 10,485,760 bytes and at least 1,000 pixels on its longer side. Decoded images MUST NOT exceed 50,000,000 pixels. |
| REQ-IMG-5 | The application MUST apply the orientation tag, remove all metadata, convert to JPEG at quality 90, and limit the longer side to 2,400 pixels. The upload as received is not kept. Saved images are processed the same way. |
| REQ-IMG-6 | The producer MUST be able to view all submitted images and the signature: separately until they are removed under REQ-IMG-7, and in the PDF afterwards. Whether the face and ID are legible is judged by the producer, who can request resubmission. |
| REQ-IMG-7 | A submission's separate image and signature files MUST be deleted a configured number of days after it is submitted, 30 by default. The PDF, which embeds them, is kept. Saved images are not affected. |
| REQ-IMG-8 | The performer MUST see a preview of each upload and be able to change brightness and contrast (each -50 to 50 percent), zoom the editing view, crop to a rectangle, and crop by placing four corners, which straightens the area they enclose. The corners are clockwise from the intended top left, so they can also turn a sideways image upright. The longer side of a crop MUST be at least 600 pixels. Each change starts from the processed upload and can be undone. |
| REQ-IMG-9 | Before submission an image MUST be shown to and changed by only the browser that uploaded it, identified by a cookie holding a random key whose hash is stored. A submission uses only images uploaded by the submitting browser. |
| REQ-IMG-10 | The photo page MUST say what its upload button does. Using it with no file chosen after a successful upload MUST say that the upload succeeded and offer to return to the list of photos, keeping the saved photo. The performer MUST be told before, or when, unsaved adjustments are discarded. |

### PDF

| ID | Requirement |
| --- | --- |
| REQ-PDF-1 | A PDF MUST be generated as soon as the performer submits valid fields, images, and a signature. No producer approval is required. |
| REQ-PDF-2 | It MUST embed the ID front image, the face image, the ID back image when present, and the drawn signature, each legible at Letter size. The ID and face images MUST be together on one page, in a grid of quarter-page blocks with a header above each image. |
| REQ-PDF-3 | It MUST contain every producer, custodian, production, and performer field in section 4, the data handling statement, the attestation, any addendum above the signature, the performer name and signing time beside the signature, the generation time in UTC, and page numbers as `Page N of M`. |
| REQ-PDF-4 | The title MUST be `18 U.S.C. § 2257 Performer Record`. It MUST NOT present itself as a government-issued form or mention the FBI. |
| REQ-PDF-5 | PDFs are immutable, with one per submission, and the SHA-256 of each is stored. They are never regenerated; a correction needs a new signed submission. |
| REQ-PDF-6 | The file name MUST be `{participationId}_{yyyyMMddTHHmmssfffZ}.pdf` and MUST NOT contain personal data. |
| REQ-PDF-7 | The producer, co-producers, and the performer's account MAY download it, subject to access rules. |
| REQ-PDF-8 | Each PDF MUST carry a QR code holding the link `{PublicBaseUrl}/record/{submissionId}`. Without signing in, that page MUST show only the production title, the date of original production, and the primary producer's legal name, as signed. A signed-in member of a producer company on the production MUST be sent to the production page; any other signed-in visitor sees the same three values. A record that does not exist or has been deleted is not found. |

### Plans, payments, and messaging

| ID | Requirement |
| --- | --- |
| REQ-PLAN-1 | Plan limits MUST be editable by an administrator without a redeploy, for a free tier and a paid tier. |
| REQ-PLAN-2 | An administrator MUST be able to override any limit for one company. |
| REQ-PLAN-3 | An administrator marks a company paid by setting a paid-through date, with optional amount, method, and reference (section 4). Revoking ends paid status at once. Each change is a new history entry naming the administrator. |
| REQ-PLAN-4 | A company is paid through 23:59:59 UTC of that date and free afterwards. |
| REQ-PLAN-5 | Expiry or a lowered limit MUST NOT delete or hide existing data or block viewing and downloading it. It blocks only new actions over the limit. Retention in REQ-DATA applies to every plan. |
| REQ-PLAN-6 | Limits MUST be enforced on the server at the time of the action. |
| REQ-PLAN-7 | A refused action MUST say which limit was reached, for example `Monthly email limit reached (20 of 20). You can still copy the invitation link.` |
| REQ-PLAN-8 | Limits count non-archived productions; performers who are not revoked, per production; members plus unused, unexpired member invitations; and the stored files of a company's records, charged to the primary producer. |
| REQ-PLAN-9 | A company that has reached its storage limit MUST NOT create productions, invite performers, issue or reissue links, or request resubmission. Member invitations store no records and are still allowed. A submission through a link already issued is still accepted. |
| REQ-PLAN-10 | Members MUST see their company's plan, paid-through date, and usage. The application shows no prices or payment instructions. |
| REQ-MSG-1 | Producer-initiated messages (invitations, reminders, completion notices) MUST count against the company's monthly email limit, reset at 00:00 UTC on the first day of the month. |
| REQ-MSG-2 | Producers MUST always be able to copy an invitation link, whatever the plan. |
| REQ-MSG-3 | Email MUST be sent through a configurable SMTP server behind a provider interface, with TLS required. |
| REQ-MSG-4 | Messages MUST NOT contain performer data or images. A message to a performer holds only the company name, the link, its expiry, and the opt-out link: no production title, performer reference, or text written by the producer. |
| REQ-MSG-5 | Each message MUST be logged with company, kind, time, and delivery status. Failures are retried up to 5 times with exponential backoff and count once. |
| REQ-MSG-6 | Invitations and reminders to one address, counted across all companies, MUST be limited to 3 in 24 hours, or the number from 0 to 10 that the holder of the account with that confirmed address chooses in their profile, and MUST include a way to stop further messages. Administrators MUST be warned of refusals for this limit. |
| REQ-MSG-7 | Every recipient MUST be able to opt out of messages by email, and by SMS if SMS is added. Account access and security messages (REQ-AUTH-7, including member invitations) and deletion warnings (REQ-DATA-3) are always sent. Every other message MUST include a way to opt out, and an opted-out address or number receives no further such message from any company. A producer whose message is withheld is told why and can still copy the link (REQ-MSG-2). The opt-out link opens a confirmation page and applies to all companies. Only a keyed hash of the address is kept. An administrator MAY remove a block at the person's request. |
| REQ-MSG-8 | A performer's address is optional when inviting, stored encrypted, and erased once they submit or are revoked. A producer MAY enter it again when requesting resubmission. |
| REQ-MSG-9 | Reminders are sent only when a producer asks. Because links are not stored, a reminder creates a new link and the old one stops working. |
| REQ-MSG-10 | When a form is submitted through a link the application delivered by email, the member who sent it is told only that a form was submitted. A link the producer copied and sent causes no notice. The message counts against the limit and is skipped when the limit is reached. |
| REQ-MSG-11 | A person with an account MUST be able to choose separate performer emails, the default, or one combined email a day, sent at a time and time zone they select. People without an account get separate emails. |
| REQ-MSG-12 | A combined email holds the performer invitations, reminders, and completion notices waiting for that address, from any number of companies, and one opt-out link. For each invitation or reminder it holds only the company name, the link, and its expiry. Every other message is sent immediately. |
| REQ-MSG-13 | Each invitation, reminder, and completion notice in a combined email counts against its company's monthly limit, and each invitation and reminder against the recipient's daily limit. The combined email itself is not counted again. |
| REQ-ADM-1 | Administrators MUST be able to search companies, view plan, expiry, and usage, mark paid, extend, revoke, override limits, and suspend or restore a company. |
| REQ-ADM-3 | Companies are found by part of the legal name or of an owner's email address, ignoring case. Administrator company and production lists show 25 rows per page. Search text MUST NOT be put in a web address. |
| REQ-ADM-4 | Suspending requires a reason, shown on the company page to its owners and emailed to them unless they have opted out (REQ-MSG-7). While suspended, a company cannot create productions, invite performers or members, issue or reissue links, request resubmission, or send producer messages; its unused performer links and member invitations do not work. Editing, reviewing, revoking, viewing, downloading, deleting, and closing still work, retention continues, and deletion warnings are sent. Restoring ends this, and unexpired links work again. |
| REQ-ADM-2 | Administrator pages MUST NOT show performer data, images, or PDFs. The one exception is the list of refused emails (REQ-MSG-6), which names a recipient's account address. |

#### Limits

An empty value means unlimited. All values are editable.

| Limit | Free default | Paid default |
| --- | --- | --- |
| Producer-initiated emails per month | 20 | 500 |
| Active productions | unlimited | unlimited |
| Performer participations per production | unlimited | unlimited |
| Members per company | unlimited | unlimited |
| Stored data per company, in MiB | 250 | 10240 |

REQ-ADM-4 describes what a suspended company cannot do.

#### Worked example

On 2026-12-01 an administrator marks a company paid through 2026-12-31 and
leaves the default limits. On 2026-12-20 the company sends its 21st invitation
email of the month, which is allowed because 21 is at most 500. On 2027-01-01 at
00:00:00 UTC the company is free and the monthly count is 0. After 20 emails in
January, the next is refused with the message in REQ-PLAN-7. The producer copies
the link instead, and existing PDFs still download.

### Retention and deletion

| ID | Requirement |
| --- | --- |
| REQ-DATA-1 | A production and all its invitations, submissions, images, signatures, and PDFs MUST be deleted a configured number of days after its last update, 365 by default. |
| REQ-DATA-2 | An update is a change to production details or co-producers, or an invitation, submission, review, rejection, or revocation. Viewing, downloading, archiving, restoring, and automatic actions are not updates. An update restarts the retention period. |
| REQ-DATA-3 | Owners of the primary and co-producer companies MUST be emailed 30 days and 7 days before deletion, with a link to download the records. These emails are free and do not count against limits. |
| REQ-DATA-4 | Deletion MUST NOT happen until at least 7 days after the final warning was accepted by the mail server for at least one owner of the primary producer. A failed warning is retried daily and shown to administrators. |
| REQ-DATA-5 | The production page MUST show the deletion date, state that legal retention periods can be longer and are the producer's duty, and offer every producer a ZIP download of its records: an `index.html` with the production details and a table of every completed form, linking each version's PDF, including rejected ones. The ZIP holds no separate image or signature files; the PDFs embed them. File names MUST NOT contain personal data. The link in a deletion warning leads to this download. |
| REQ-DATA-6 | An owner of the primary producer, or an administrator, MUST be able to delete a participation or an archived production earlier, after the same statement and after typing or pasting a random 6-character alphanumeric code shown for that deletion. Other members MUST NOT. REQ-ADM-2 still applies to administrators. Archiving does not stop the retention period. |
| REQ-DATA-7 | An owner, and no one else, MUST be able to mark a company for closure. A ZIP of all its records, as in REQ-DATA-5, and SQL that can reload the company are generated into a folder for that company, encrypted at rest. The company becomes read-only: no new productions, forms, edits, or reviews, and unused invitation links stop working. After downloading, the owner confirms with a code as in REQ-DATA-6; only then are the company's records removed from the database and everything in its folder except the ZIP and SQL deleted. Until then the owner MAY cancel, and retention continues. Afterwards only the server operator has access. A command MUST restore the company from the SQL and re-import the PDFs from the ZIP, checking each against its recorded hash; separate images and signatures are not restored. Both files are deleted on the latest date any of its productions would have been deleted, but no sooner than 30 days after the closure is confirmed. |
| REQ-DATA-8 | A person MUST be able to delete their account from the security page after re-entering their password, refused while they are the only owner of a company. Deleting an account MUST delete its profile and saved images and MUST NOT delete submissions held by producers. Profile and saved images are otherwise kept until their owner deletes them. |
| REQ-DATA-9 | Deletion removes database rows and files and keeps only audit entries holding identifiers. Copies in backups expire with the backup rotation. |

#### Retention example

With the default period, a production last updated on 2027-03-01T10:00:00Z
becomes due on 2028-02-29T10:00:00Z, 365 days later. Warnings are due 30 and 7 days before. The
first daily run after the due time deletes it. If the final warning was first
accepted on 2028-02-27, deletion waits until at least 2028-03-05.

### Security and privacy

| ID | Requirement |
| --- | --- |
| REQ-SEC-1 | Every read and write of company data MUST be authorized on the server against the signed-in user's company and role. Signed-out visitors are redirected to sign in; a signed-in user without access receives 404. |
| REQ-SEC-2 | Images, signatures, PDFs, performer personal data, and session keys MUST be encrypted at rest as described in section 7. |
| REQ-SEC-3 | File paths MUST be built only from server-generated identifiers. |
| REQ-SEC-4 | Production deployments MUST serve HTTPS only, with secure, HTTP-only, same-site cookies and antiforgery protection on every state-changing request. The exceptions are the storage answer in REQ-SEC-8, which is accepted only from the site's own pages, and the opt-out confirmation, which requires the unforgeable link. |
| REQ-SEC-5 | Logs MUST NOT contain names, addresses, dates of birth, ID numbers, email addresses, tokens, or image content. |
| REQ-SEC-6 | Views and downloads of images and PDFs, and all changes, MUST be written to the audit log. |
| REQ-SEC-7 | Sign-in, registration, reset, invitation, and upload actions MUST be rate limited per client address, by default to 20 requests a minute, answering 429 beyond it. Forwarded client addresses are trusted only from configured proxies. |
| REQ-SEC-8 | The site MUST NOT store any cookie or secret in a browser, including sign-in, antiforgery, theme, upload, and receipt cookies and passkeys, until the visitor accepts. Until then it asks, and no form can be completed. Accepting is remembered in a cookie. Declining signs the visitor out, deletes the cookies the site set, stores nothing, and leaves them on a page with no forms that explains that accounts cannot be created and forms cannot be completed. The one exception is confirming a message opt-out, which stores nothing in the browser. |
| REQ-SEC-9 | Decoy paths that scanners probe for MUST refuse every request, by any method, with 404 and the body `Not found.`, before any other work, so that no cookie is set and nothing real is revealed, and MUST add one line to the honeypot log. The line holds the time, the client address, the method, and the path, and no name, query, header, or other data. No page links to them, `robots.txt` MUST NOT list them, and none may be the path of a real route. |
| REQ-SEC-10 | When Pushover is set up, administrators MUST get an instant notice, sent in the background so that no request waits for it, when one address reaches the honeypot threshold within the window (once for each address and window), when a producer account is registered, when a company is created or closed, when a company's paid status is revoked, and when an account is deleted. A notice MUST hold no name, email address, client address, or other personal data and MUST fit 1,024 characters. The token and group key MUST be read from files, never from settings, and MUST NOT be logged. At most the daily limit of notices is sent in a UTC day. A failure to send MUST NOT fail the request. |

### Compatibility, accessibility, and performance

| ID | Requirement |
| --- | --- |
| REQ-COMP-1 | The service MUST run as a Linux container on amd64 and arm64, and for development on macOS, Linux, and Windows. |
| REQ-COMP-2 | The database and all persistent files MUST live outside the container and survive its replacement. |
| REQ-COMP-3 | Pages MUST work in the current versions of Safari, Chrome, Firefox, and Edge, including on phones. |
| REQ-A11Y-1 | Pages MUST meet WCAG 2.2 level AA: keyboard operation, visible focus, labelled controls, and errors tied to their fields. Drawing the signature is the one path-dependent action that needs a pointer; its clear and submit controls work by keyboard. |
| REQ-PERFM-1 | On 2 CPU cores and 4 GiB of memory, pages SHOULD respond within 1 second and a PDF SHOULD generate within 10 seconds, with 20 concurrent users. |

### User interface

| ID | Requirement |
| --- | --- |
| REQ-UI-1 | Dates MUST be entered and shown as ISO 8601 `YYYY-MM-DD`, whatever the browser's locale. Entry fields state the format. |
| REQ-UI-2 | All pages and states, including errors, notices, tables, and forms, MUST share one visual theme. Colors, type, spacing, and shape are defined as named values in one stylesheet, so the theme can be changed there. |
| REQ-UI-3 | The theme MUST provide light and dark variants. The system preference applies by default, and a visitor MAY choose either, remembered on that device. |
| REQ-UI-4 | Both variants MUST meet REQ-A11Y-1, including contrast and visible focus, and MUST work from 320 pixels wide without horizontal page scrolling. |
| REQ-UI-5 | Styles, fonts, and images MUST be served by the application, with no external hosts, within the content security policy. |

The product is shown as `Sign My 2257`. The owner's logo mark is
`wwwroot/logo-mark.png`, shown on a white tile, with a small copy in
`wwwroot/favicon.png`; the name beside it is page text. The logo MUST NOT name or
imitate a government agency (see REQ-PDF-4). The theme lives in
`wwwroot/app.css`. The choice in REQ-UI-3 is a `theme` cookie lasting 365
days; there is no producer branding.

Tables of records sit in a box that stacks each row as labelled lines when the
box is narrower than 32rem, as the contact grid does (REQ-PROFILE-5), so every
column and action stays in view without sideways scrolling. After a wrong
deletion code the page opens on the code field, with its error just above it.

## 3. External interfaces

### Web routes

| Route | Access |
| --- | --- |
| `/` | Public |
| `/account/*` | Public or signed in, as appropriate |
| `/invite/{token}`, `/invite/{token}/details`, `/invite/{token}/review`, `/invite/{token}/photos/{kind}` | Holder of a valid performer invitation |
| `/invite/{token}/photos/{kind}/image` | The browser that uploaded the image, with a valid invitation |
| `/join/{token}` | Signed-in user holding a member invitation |
| `/co-producer/{token}` | Signed-in user holding a co-producer invitation |
| `/receipt/{submissionId}`, `/receipt/{submissionId}/pdf` | The browser that just submitted, for 30 minutes |
| `/record/{submissionId}` | Public summary reached from a PDF's QR code; sends producer members to the production |
| `/me` | The signed-in account's own records |
| `/profile`, `/profile/saved`, `/profile/email`, `/profile/security` | The signed-in account's contact details, saved photos and details, email delivery and daily limit, and security settings; `/account/security` redirects to the last |
| `/me/images/{kind}`, `/me/records/{submissionId}/pdf` | The signed-in owner only; anyone else gets 404, or a sign-in redirect |
| `/companies`, `/companies/new` | Signed in: the user's own companies, and creating one |
| `/companies/{companyId}/*` | Company members; `/members`, `/close`, and `/closure.zip` for owners only |
| `/productions/{productionId}/*` | Primary and co-producers; changes by the primary only, and `delete` pages by its owners only. Includes `records.zip` and `submissions/{participationId}` with its `pdf` and `documents/{kind}`, each accepting `?version={n}`. `producers` lists the companies; its changes are for the primary's owners, and leaving for a co-producer's owners |
| `/admin/*` | Administrators with a second factor. `/admin/companies`, and each company beneath it, search, suspend, and restore companies and manage their payments and limit overrides; `/admin/plans` edits the plan limits; `/admin/opt-outs` removes a message block; `/admin/email-limits` lists emails refused by a daily limit. `/admin/productions`, and each production beneath it, list and delete records without performer data; `/admin/warnings` lists undelivered deletion warnings |
| `/theme` | Form post that stores the theme choice |
| `/opt-out/{token}`, `/opt-out/done` | Public: the opt-out confirmation page reached from a message, and its result |
| `/opt-out/{token}/confirm` | Public form post that blocks the address; needs no cookie |
| `/storage`, `/storage/declined` | Public: the storage request, and the page shown after declining |
| `/storage/answer` | Public form post of `answer` (`accept` or `decline`) and `returnUrl` |
| `/health/live`, `/health/ready` | Public, no detail beyond status |

### Decoy paths

Requests to these paths, and to anything beneath them, in any letter case, are
refused as REQ-SEC-9 states. A real route MUST NOT start with one of them.
Mentioning one here is not a link: no page of the site links to them.

| Path |
| --- |
| `/.aws` |
| `/.env` |
| `/.git` |
| `/.ssh` |
| `/actuator` |
| `/admin.php` |
| `/api` |
| `/backup.sql` |
| `/cgi-bin` |
| `/config.php` |
| `/phpmyadmin` |
| `/server-status` |
| `/vendor` |
| `/wp-admin` |
| `/wp-content` |
| `/wp-includes` |
| `/wp-login.php` |
| `/xmlrpc.php` |

### Honeypot log

Each request to a decoy path adds one line to `logs/honeypot.log` in the data
directory, so that a tool on the host, such as fail2ban, can read it. A line is
the time in UTC, the word `honeypot`, the client address, the method, and the
path, separated by single spaces. The client address is the one the trusted proxy
setting yields, with an IPv4 address inside an IPv6 one written as IPv4, or
`unknown` if there is none. The method is one of `GET`, `HEAD`, `POST`, `PUT`,
`DELETE`, `PATCH`, and `OPTIONS`, or `OTHER`. The path has no query, is cut to
100 characters, and shows any character other than a letter, a digit, or one of
`.`, `_`, `~`, `/`, and `-` as `?`, so a visitor cannot add a line of their own.

Worked example: a `GET` of `/wp-login.php?user=a` at noon on 2026-12-03 from
203.0.113.5 adds

```text
2026-12-03T12:00:00Z honeypot 203.0.113.5 GET /wp-login.php
```

The application opens the file for each line and never prunes it. The host
rotates it, and a new file is started when the old one is moved. If a line
cannot be written, the request is still refused and a warning without the line
is logged.

### Administrator notices

With both Pushover files set, an event in REQ-SEC-10 puts a notice in a queue
that a background worker posts to `https://api.pushover.net/1/messages.json`
with the token, the group key, a title, and the text. A 429 or a server error is
tried again twice, after 2 and then 10 seconds; any other refusal is not. A
notice that still fails, or that comes after the daily limit, is dropped and a
warning without its text is logged. A full queue drops the oldest notice, and
the queue is lost when the application stops. Company and account notices are
raised when the change is saved. The hit counter is in memory, so a restart
starts the count again.

The texts are fixed: "A producer account was registered.", "A producer company
was created.", "A producer company was closed.", "A company's paid status was
revoked.", "An account was deleted.", and "N hits on decoy paths from one address
within M minutes. See logs/honeypot.log." Producers keep email until SMS exists.

### Command line

The executable accepts `-h`, `-H`, `--help`, `--HELP`, `-?`, `-V`, `--version`,
`--about`, `--format=<text|yaml|json>`, `-c <path>`, and `--config=<path>`.
`--version` prints `signmy2257 <version>`. The ASP.NET Core options `--urls` and
`--environment`, and `--SignMy2257:<Key>=<value>` overrides, are also accepted. `--about` follows the project copy of
[the CLI guidance](agents/cli.md). Exit codes are 0 for success, 1 for failure,
2 for invalid arguments, and 128 plus the signal number when terminated.

`--list-closures` prints each closed company's identifier, closing date, file
deletion date, and name. `--restore-company=<id>` restores one. Both take the
data directory lock, so the server must be stopped, apply pending migrations, and
exit.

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
| `SignMy2257__TrustedProxies` | empty | Addresses or CIDR ranges, separated by commas |
| `SignMy2257__RateLimitPerMinute` | `20` | A positive integer |
| `SignMy2257__RetentionDays` | `365` | 31 to 36500, so both warnings fit |
| `SignMy2257__OriginalImageDays` | `30` | 1 to 36500; deleting a production removes its images regardless |
| `SignMy2257__Smtp__Host` | none | Required in production |
| `SignMy2257__Smtp__Port` | `587` | 1 to 65535 |
| `SignMy2257__Smtp__Security` | `StartTls` | `StartTls` or `Tls` |
| `SignMy2257__Smtp__Username` | none | Optional |
| `SignMy2257__Smtp__PasswordFile` | none | Required when a username is set |
| `SignMy2257__Smtp__From` | none | Required in production; an email address |
| `SignMy2257__Smtp__CheckCertificateRevocation` | `true` | `true` or `false`; whether the server's certificate is checked for revocation, which refuses one with no CRL or OCSP information |
| `SignMy2257__Pushover__TokenFile` | none | File holding the Pushover application token; set with `GroupKeyFile`, or notices are off |
| `SignMy2257__Pushover__GroupKeyFile` | none | File holding the Pushover group key of the administrators |
| `SignMy2257__Pushover__HoneypotHits` | `10` | 1 to 10000; hits from one address within the window that raise a notice |
| `SignMy2257__Pushover__HoneypotWindowMinutes` | `10` | 1 to 1440 |
| `SignMy2257__Pushover__DailyLimit` | `200` | 1 to 5000; the most notices sent in a UTC day |

Secrets are read from files and MUST NOT be passed as arguments. In development
without an SMTP host, messages are written to `dev-mail/` in the data directory.
The container turns off configuration file reloading.

## 4. Data

### Directory layout

```text
/data
  signmy2257.db            SQLite database
  files/{aa}/{fileId}.bin  encrypted images and PDFs; aa = first two characters of fileId
  keys/                    encrypted ASP.NET Core data protection keys
  backups/                 database copies made before migrations and on schedule
  closures/{orgId}/        encrypted ZIP and restore SQL of a closing or closed company
  logs/honeypot.log        one text line for each request to a decoy path; not in the daily backup
```

Identifiers are random UUIDs in lowercase hyphenated form.

### Entities

| Entity | Contents |
| --- | --- |
| `User`, `Passkey` | Sign-in identity, the chosen daily limit of performer emails, and the time and zone of a combined email |
| `SavedImage` | Account, kind (one of each), file, size, SHA-256, dimensions, upload time |
| `ProducerOrg` | Company and custodian details, suspension time and encrypted reason |
| `OrgMember` | User, company, role |
| `OrgInvitation` | Company, invited address, role, token hash, expiry |
| `OutboxMessage` | Encrypted queued email, cleared when delivery ends; also the message log: company, kind, times, attempts, and whether it was sent, failed, or withheld. For 24 hours, a keyed hash of an invitation's recipient; the account whose combined email it waits for |
| `Production` | Production fields, archive state, last update time |
| `ProductionUrl` | URLs for a production |
| `ProductionProducer` | Production, company, `Primary` or `CoProducer` |
| `CoProducerInvitation` | Production, invited address, token hash, created, expiry, used and withdrawn times, and its email |
| `ProfileEntry` | Account, kind (`Email`, `Phone`, `StageName`, `SocialLink`), encrypted value, creation time |
| `CompanyClosure` | Company identifier, requester, requested, ready, downloaded, confirmed, and file deletion times, record digest |
| `DeletionWarning` | Production, owner, first or final, deletion date, latest email, queued, accepted, and failed times, failure count |
| `StagedDetails` | Participation (one), browser key hash, encrypted unsigned details and addendum, update time |
| `PerformerProfile` | Account, encrypted details the performer chose to keep, update time |
| `Participation` | Production, encrypted producer reference, state, optional encrypted performer address, and the email carrying the current link; later the performer |
| `Submission` | Versioned snapshot, attestation time, review time and member, rejection reason, the performer's account if signed in |
| `PerformerName` | Other names in a submission or profile |
| `Document` | Submission, kind (`IdFront`, `IdBack`, `Face`, `Signature`), file, size, SHA-256 |
| `StagedImage` | Participation, kind, encrypted processed upload and adjusted file, adjustments, size, SHA-256, browser key hash, upload time |
| `GeneratedPdf` | Submission, file, SHA-256, time |
| `Invitation` | Token hash, expiry, state, and the member who issued it |
| `PlanLimit`, `OrgLimitOverride` | Edited tier limits (built-in defaults otherwise) and company limits; an empty value is unlimited |
| `Entitlement` | Paid-through date, payment details, administrator, time |
| `Suppression` | Keyed hash of an opted-out address, and when it opted out |
| `EmailRefusal` | Time, company, member, and the recipient's account if any, of an email refused by a daily limit; deleted after 30 days |
| `AuditEvent` | Actor, action, target identifier, UTC time |

Participation states: `Invited`, `Submitted`, `Rejected`, `Revoked`. Allowed
changes are `Invited` to `Submitted` or `Revoked`, `Submitted` to `Rejected`,
and `Rejected` to `Submitted` through a new invitation, or to `Revoked`. An
expired invitation leaves the state unchanged and can be reissued.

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
| Date of birth | R | After 1900-01-01 and not in the future; age at least 18 both on the date of original production and on the day of submission |
| Performer address | R | Address |
| ID type | R | `Passport`, `DriverLicense`, or `NationalId` |
| ID number | R | 1 to 50 letters, digits, spaces, and hyphens |
| ID issuing country | R | ISO 3166-1 alpha-2 code |
| ID expiry date | R | On or after the date of original production |
| Social media accounts | | Up to 20; platform 1 to 50, account 1 to 100, URL optional |
| Addendum | | 0 to 2,000 characters over any number of lines; line breaks count as one; each line trimmed; printable by the record font |
| Signature | R | Drawn; see REQ-SIG-3 |
| Company search | | 0 to 254 characters |
| Suspension reason | R | 1 to 500 characters |
| Paid-through date | R | From today to 10 years ahead, UTC |
| Payment amount | | US dollars from 0 to 999.99, at most two decimals |
| Payment method and reference | | 0 to 100 characters each |
| Plan limit | | Whole number from 0 to 1,000,000,000; empty means unlimited |
| Performer email address | | A bare valid address of at most 254 characters |
| Deletion confirmation code | R | The 6 characters shown; case and surrounding space are ignored |

Profile entries are trimmed and normalized like other text. An account holds at
most 20 of each kind, and no two of a kind that match ignoring case; social links
match on platform and account name.

| Profile entry | Rule |
| --- | --- |
| Email address | A bare valid address of at most 254 characters |
| Phone number | Spaces and hyphens are removed; then `+` and 8 to 15 digits |
| Stage name | 1 to 100 characters |
| Social media link | Platform 1 to 50 and account name 1 to 100 characters, neither with a comma; web address optional, absolute http or https, at most 2,000 |

An address is: line 1 (R, 1 to 200), line 2 (0 to 200), city (R, 1 to 100),
region (0 to 100, required for `US` and `CA`), postal code (0 to 20, required
for `US` and `CA`), and country (R, ISO 3166-1 alpha-2).

Age is computed on calendar dates. A person born 2008-12-15 is rejected for a
production dated 2026-12-14 and accepted for 2026-12-15. A 29 February birthday
counts from 1 March in a common year. A person under 18 on the day of submission
is rejected even if the production date is later.

Text that appears on a record must be printable in its font. Names, addresses,
and other entries using scripts the font lacks, including Chinese, Japanese,
Korean, and emoji, and right-to-left scripts, are refused with a request for a
Latin, Greek, or Cyrillic spelling.

Social media accounts are entered one per line as platform, account name, and
optional URL, separated by commas.

If the producer changes any producer, custodian, or production detail, existing
submissions keep their signed values. The producer is told which submissions
differ and can request resubmission. Those that fail age or ID expiry against a
new production date are flagged.

## 5. Behavior

### Notices after a change

A page reached after a change shows a notice such as `Saved.`, `Deleted.`, or
`The company was closed.`, named in its address. The notice is shown only when
the page is asked for. A form posted from that address does not repeat it,
whether the form is accepted or refused.

### Plan limits

A limit is the company's override if it has one, otherwise the edited value for
its plan, otherwise the default in section 2. An action is refused when the count
or size already equals or exceeds the limit, and the page shows the message. The
performer, member, and storage limits of a production are those of its primary
producer.

| Action | Limit | Message |
| --- | --- | --- |
| Create a production | Active productions, then storage | `Active production limit reached (1 of 1).` or `Storage limit reached (0.4 of 0 MiB).` |
| Invite a performer | Performers per production, then storage | `Performer limit for this production reached (2 of 2). Nobody can be invited.` or the storage message followed by `Nobody can be invited.` |
| Issue a new link | Storage | The storage message followed by `No new link can be created.` |
| Request resubmission | Storage | The storage message followed by `Resubmission cannot be requested.` |
| Invite a member | Members, counting waiting addresses once and not counting the invited address | `Member limit reached (2 of 2).` |
| Accept a member invitation | Members, not counting waiting invitations | `Member limit reached (1 of 1).` The invitation still works once there is room. |

Revoking, archiving, and restoring an archived production are never limited,
so restoring can leave more active productions than the limit. Storage is the unencrypted size of the
images, signatures, and PDFs of submitted records, shown in MiB with at most one
decimal.

Recording the same payment as the newest entry adds nothing, and so does
revoking a company that is not paid. Saving overrides replaces all of a
company's overrides.

### Messages and opting out

Every message is queued in `OutboxMessage` and sent in the background. A failure
is retried five times, after 1, 2, 4, 8, and 16 minutes, then marked failed. The
row stays as the log after its content is cleared. A warning that no longer
applies is marked withheld.

Account confirmation, password reset, existing-account, account deletion, and
security messages, member invitations, and deletion warnings are always sent.
Every other kind (the suspension notice, performer invitations and reminders,
completion notices, co-producer invitations, and the notice that a co-producer
left) ends with an opt-out link. A blocked address is checked when the message is about to be sent, and the message
is then marked withheld.

Addresses are compared after trimming, Unicode NFC normalization, and
lowercasing. The stored value is an HMAC-SHA-256 under a key derived from the
master key. The link token is that hash followed by a 16-byte tag, so it names an
address without containing it and cannot be made without the key. Opening the
link changes nothing; its button blocks the address. The confirmation carries no
antiforgery token, because the link itself is the proof, and is rate limited. An
administrator removes a block by entering the address, which is audited.

### Combined daily email

On `/profile/email` the person chooses `Separate emails`, the default, or `One
combined email a day` with a time as `HH:mm`, 09:00 until chosen, and a time
zone, UTC until chosen.

1. A performer invitation, reminder, or completion notice to the confirmed
   address of an account that chose combined email is held until the next time
   the clock in that zone shows the chosen time. A time that clocks skip falls
   an hour later; a repeated time counts the first time only.
2. Everything held for the account then goes as one email, subject `Your daily
   SignMy2257 messages`, even if it holds one item. For each invitation or
   reminder it holds the company name, the link, and its expiry. Completion
   notices become one line: `A performer form was submitted.` or `{n} performer
   forms were submitted.` One opt-out link ends it.
3. Each item is checked again when sent: a blocked address, a replaced, used,
   revoked, or archived link, or a suspended or closing company leaves it out.
   An email with no item left is not sent.
4. A failed send is retried as in Messages and opting out. Each item is marked
   sent, failed, or withheld, and counts against limits when it is queued, so
   the combined email adds nothing.
5. Saving a different choice releases what is waiting, which is then held for
   the new time or sent at once. An item whose account was deleted or changed
   its address is sent by itself.

The producer sees an item as waiting to be sent until the combined email goes.

### Emailed invitations, reminders, and notices

A producer may enter a performer's address, a single bare address of at most 254
characters, when inviting or requesting resubmission. It is stored encrypted and
erased when the performer submits or is revoked. The link is always shown, whether
or not it is emailed.

| Message | Sent | Content |
| --- | --- | --- |
| Invitation | When inviting or requesting resubmission with an address | `{company} invites you to complete a form`, the link, and its expiry |
| Reminder | `Send reminder`, offered while an address is held | The same, with the subject `Reminder: {company} asks you to complete a form` |
| Completion notice | On submission through a link delivered by email, to the member who sent it | `A performer form was submitted.` |

`{company}` is the primary producer's legal name. A reminder creates a new link
and the old one stops working, even when nothing can be emailed.

An invitation or reminder is not queued, and the page says why, in this order:

1. `That address has opted out of messages, so nothing was emailed.`
2. `That address has reached its limit of invitations and reminders for 24 hours,
   so nothing was emailed.` The number is not given.
3. `Monthly email limit reached (20 of 20).`

Each is followed by `You can still copy the invitation link.` A completion notice
is skipped silently when the monthly limit is reached, or the member has left the
company. No notice is sent when the link used was not emailed, or its email
failed, was withheld, or had not been sent by the time of submission.

The daily limit counts all companies together. It is 3, unless the account whose
confirmed sign-in address is the recipient chose 0 to 10 on `/profile/email`.
Each refusal for it is recorded for 30 days. The administration page then shows
`Emails refused by a recipient's daily limit in the last 30 days: {n}.` with a
link to the newest 100, giving the time, company, member, and the recipient's
account address, or `No account`.

The monthly count is the primary producer's invitations, reminders, and
completion notices created since 00:00 UTC on the first of the month. A message
counts once however often it is retried, including when it fails. A withheld
message does not count. The company page shows the count.

A waiting message is withheld if its company has since been suspended or marked
for closure, or, for a performer, if the link was replaced, used, revoked,
deleted, or archived. The performers page shows each open performer's current
email as `Email waiting`, `Emailed`, `Email failed`, or `Email not sent`.

### Submission

1. The producer creates an invitation, then copies the link or emails it.
2. The performer opens the link. An invalid, expired, used, or revoked token
   shows `This invitation link is not valid. Ask the producer for a new one.`
3. The performer first uploads or applies saved images, one page each, and
   previews and adjusts them. Uploads are kept for the invitation, one per kind,
   and are deleted after 24 hours, or when the link is reissued or revoked.
4. On the details page the performer enters the fields and clicks
   `Continue to review`. The server keeps them, encrypted and tied to this
   browser, even when something is wrong; reports all errors together; and, when
   there are none, redirects to the review page. Entered details are removed on
   the same terms as uploads.
5. The review page shows the record in the order and wording of the PDF, built
   from the same content (`RecordContent`), with the photos, an addendum box in
   the addendum's place, and a note where the signature goes. A record number, QR
   code, page numbers, and generation time exist only in the PDF. Below it the
   performer accepts the statements, draws a signature, and clicks
   `Submit signed record`. `Change my details` and `Change my photos` go back,
   keeping the addendum. Without details held for this browser the page redirects
   to the details page.
6. The server validates everything again and reports all errors together. If the
   details, photos, producer, production, or statements changed since the review
   page loaded, it shows the new record and asks for a new signature.
7. The server generates the PDF and encrypts and stores all files. In one
   transaction it saves the submission, sets `Submitted`, uses the token, removes
   the held details, and updates the production's last update time. Of two
   concurrent submissions, only the first succeeds.
8. If generation or storage fails, nothing is submitted, no partial file remains,
   and the invitation stays usable.
9. The confirmation page offers the PDF download. The producer's record page
   shows any addendum.

### Performer accounts

Any signed-in account can act as a performer. Nothing here is required to submit.

1. `/me` lists records submitted while signed in to that account, newest first,
   each with its PDF. A record submitted without signing in is not listed later.
2. On `/profile/saved` the owner uploads, replaces, and deletes one image of each kind.
   Uploads are processed as on a form (REQ-IMG-3 to REQ-IMG-5). They are kept
   until deleted and are not removed by the 24-hour cleanup.
3. On a form's photo page, a signed-in owner of a saved image of that kind sees
   it with `Use my saved photo`. Choosing it stages a copy for this browser,
   replacing any upload of that kind; the copy can then be adjusted.
4. The details form offers `Save these details to my account for next time`,
   unchecked. When checked, a successful submission stores every performer field,
   replacing earlier saved details, in the same transaction.
5. When details are saved, or the profile holds stage names or social links, the
   form offers `Fill in my saved details` (`?saved=true`), which fills the
   performer fields only. Statements, signature, and photos are never filled.
   Nothing is filled without this choice.
6. Filling starts from the saved details, if any. The stage name is the saved one,
   else the oldest profile stage name. Every other profile stage name not already
   present, ignoring case, is added to the other names, which clears `I have used
   no other name`. Profile social links, when there are any, replace the saved
   social accounts. Profile emails and phones are never used.
7. Producers cannot see saved images, saved details, or profile entries, or whether a performer has
   an account. Deleting an account clears the link from its records and deletes
   its saved images, details, and profile entry rows.

### Co-producers

`/productions/{productionId}/producers` names the primary producer and the
co-producers to every producer. Owners of the primary also see unused
invitations, and can invite, withdraw, and remove.

1. An invitation takes an email address. It is refused while the production is
   archived or the primary producer is suspended or closing, past 3 to that
   address in 24 hours, or past 10 unused invitations on the production. A new
   one to the same address replaces the earlier one.
2. The email names the primary producer and the production title, and no
   performer. It is free and carries an opt-out link; to a blocked address it is
   not sent: `That address has opted out of messages, so nothing was emailed.`
   The link is shown once either way.
3. `/co-producer/{token}` offers the companies the signed-in user owns that are
   not already on the production, suspended, or closing. With none it says that
   only a company owner can accept. A link that is used, withdrawn, expired, for
   another address, or whose production is archived or whose primary producer is
   suspended or closing shows `This invitation is not valid for your account.`
4. Owners of the primary remove a co-producer; owners of a co-producer leave,
   which emails each owner of the primary `{company} is no longer a co-producer
   of {title}.` Both work while archived or suspended, and are refused while the
   primary producer is closing.
5. Accepting, removing, and leaving restart the retention period (REQ-DATA-2).

Co-producers read the production, performer references, records, images, PDFs,
and the ZIP, and receive deletion warnings. Performers signing afterwards see
each co-producer named. Earlier records are not changed or flagged.

### Account deletion

At the foot of `/profile/security`, the person re-enters their password. A wrong
one counts toward the sign-in lockout (REQ-AUTH-4). It is refused, naming the
companies, while they are the only owner of any. Otherwise one transaction removes
the account with its sign-in methods, memberships, profile entries, saved details,
saved image rows, and company and co-producer invitations to its address, and
unlinks its
submissions; saved image files are deleted afterwards. A message to the address
confirms it, the browser is signed out, and `/account/deleted` is shown. Other
sessions of the account end within 5 minutes. Audit entries remain.

### Company closing

1. At `/companies/{companyId}/close` an owner prepares the closure. The company
   becomes read-only at once: no production, company, member, or invitation
   change, no review, no owner deletion, and its performer links do not open.
   Viewing and downloading still work, and retention continues; an administrator
   can still delete.
2. `closures/{orgId}/` receives `records.zip.bin`, an index page and each primary
   production's records ZIP content under `productions/{productionId}/`, and
   `restore.sql.bin`. Both are encrypted in 1 MiB parts, each bound to its place
   and to whether it is last. If preparation fails, or records change during it,
   nothing is left marked. One unfinished after an hour is cancelled.
3. The owner downloads the ZIP at `/companies/{companyId}/closure.zip`, then
   confirms with a code (REQ-DATA-6). Confirmation is refused until a whole
   download was sent, if either file cannot be read, or if records have changed
   since the files were made; the owner then cancels and starts again.
4. One transaction removes the productions it is primary producer of, its
   co-producer places, and the company; stored files are deleted afterwards.
5. The files are deleted on the latest deletion date among those productions, or
   the retention period after the request when there were none, and never sooner
   than 30 days after confirmation. A closure still unconfirmed on that date,
   counted from the request, is cancelled only if its records have changed.
6. The SQL holds the company, productions, URLs, participations, used or revoked
   invitations, submissions, PDF rows, co-producer rows, and members by email
   address. It holds no separate images, unsigned details, member invitations,
   warnings, or audit entries; audit entries stay in the database.
7. `--restore-company=<id>` runs the SQL and re-imports each PDF under its old
   identifier after checking its hash, in one transaction, then deletes the
   closure folder. Members return when an account with their confirmed address
   exists. The script suits the schema that made it; a later migration that adds
   a required column needs the script handled by hand.

### Browser storage

Acceptance is the cookie `signmy-storage=accepted`: one year, HTTP-only,
same-site `Lax`, and secure in production. Without it:

1. Every request other than `GET`, `HEAD`, the answer, and an opt-out
   confirmation is redirected to
   `/storage` with status 303, and no response carries `Set-Cookie`.
2. Every page shows the request, which lists what is stored. Only the home,
   record summary, opt-out, error, and not-found pages also show their content; other
   pages are not run. The header sign-out form and theme switch are left out.

The answer carries no antiforgery token. It is accepted only when
`Sec-Fetch-Site` is `same-origin`, or, if that header is absent, when `Origin`
matches the site; otherwise it is refused with 400. Accepting returns to a local
`returnUrl` outside `/storage`, else `/`. Declining signs out, expires the cookies
the browser sent and the upload cookie, sends
`Clear-Site-Data: "cookies", "storage"` to remove cookies limited to other paths,
and redirects to `/storage/declined`, which has no forms or account links. The
refusal is not remembered, so a later visit asks again. A passkey stays with the
visitor's device or password manager.

### Review, rejection, and resubmission

Only members of the primary producer act on records, and not while the
production is archived. Actions apply to the newest version of a record while
the performer's state is `Submitted`; a page that shows an older state is refused
with `This record has changed. Reload the page and check it again.`

1. `Mark reviewed` records the member and UTC time. A second request changes
   nothing. The record page shows `Reviewed by {email} on {time}` and says that a
   review is not an approval.
2. `Request resubmission` takes a reason of 1 to 500 characters. The reason is
   stored encrypted, the state becomes `Rejected`, and a new invitation is
   created. The link is shown once, and is emailed if an address is entered.
3. The invitation and details pages show the reason. The reason is never put in
   an email.
4. While `Rejected`, the producer can reissue or revoke the link. Revoking keeps
   the records.
5. The new submission is a new version with its own signature and PDF. Every
   version stays viewable and downloadable; `?version={n}` selects one on the
   record page, its PDF, and its images.

Marking and rejecting count as production updates (REQ-DATA-2).

For the newest version of each `Submitted` record, the performers page and the
record page compare the signed production and primary producer details with the
current ones, ignoring co-producers, and test the performer's age and ID expiry against the current date of
original production. Differences and failures are flagged; the record itself is
never changed.

### Retention

A background task runs at startup and hourly. It sends due warnings and deletes
due productions as required by REQ-DATA-1 to REQ-DATA-4; another removes
separate image files as required by REQ-IMG-7. An interrupted deletion resumes
safely.

1. A warning belongs to one production, one owner, and one deletion date. When an
   update or a changed retention period moves the date, earlier warnings are
   removed, with any email still unsent, and no longer count.
2. The first warning goes to each owner of every producer company from 30 days
   before the date. Within the last 7 days, and after the date, only the final
   warning is sent. An owner added later is warned on the next run.
3. A warning counts as delivered when the mail server accepts it. One whose email
   is given up on is queued again a day after it was last queued, and is listed at
   `/admin/warnings` until delivered.
4. A production is deleted on the first run at which its date has passed and a
   final warning for that date reached a current owner of the primary producer at
   least 7 days earlier. The check and the deletion share a transaction.
5. The email names the production and the earliest deletion date, links to the
   production page, where signing in gives the download, and holds no performer
   data. It cannot be turned off and does not count against a plan.
6. A failure on one production is logged and does not stop the others.

A stored file is deleted only after the database change that stops referring to it
is saved, so a failed save loses no file. An hourly task removes files more than a
day old that no database row refers to, including partly written ones. It removes
no record file when the database refers to none.

`records.zip` holds `index.html` and `records/{participationId}/v{n}.pdf` for
every submission, named `{productionId}_{yyyyMMddTHHmmssfffZ}.zip`. The index
shows the current production and producer details, the deletion date, that the
files are not encrypted, and per record the producer's label, legal name, stage
name, version, status, and signing time. It loads nothing external and runs no
script. It is built and sent one record at a time, is not cached, and is available
for archived productions. A download writes audit entries and is not an update.

Manual deletion is at `/productions/{productionId}/delete` and
`.../performers/{participationId}/delete`, and under `/admin/productions`. A
whole production can be deleted only once archived; a performer can be deleted at
any time, with every version of their record. The page states what will be
removed, that it cannot be undone, the deletion date, and the legal retention
duty, and offers owners the ZIP. The code uses letters and digits that are hard to
confuse, is bound to the user and target for 15 minutes in a sealed ticket, and
stays the same after a wrong entry. Rows are removed in one transaction and files
afterwards; audit entries remain. Deletion is not an update. Administrators see
company names, production titles, identifiers, states, counts, and dates only.

The data handling statement and the attestation are versioned text in the code,
shown on the details page and printed with their version in each record. The
current version is a draft that has not had legal review. The data handling
statement states the configured retention periods.

Images are processed one at a time with a 1 GiB memory limit, so the host needs
about that much memory free.

The QR code is drawn with error correction level M as filled shapes, 90 points
square including its blank border, at the top right of the first page. The same
link is printed under the title. Because the link holds the public base URL,
changing that URL breaks the codes in records already generated.

PDF order: title, QR code, and link; producer and custodian; production; performer; ID details;
attestation and signature; the image page; generation time. The image page starts
a new page and has two columns and two rows of equal blocks inside the margins,
filled left to right, then top to bottom: `ID front`, `ID back` when present, and
`Face with ID`. Each image is scaled to fit its block below its header, keeps its
aspect ratio, and is not cropped. The generation time is below the grid.

## 6. Architecture

One ASP.NET Core application: a Blazor Web App with static server rendering,
adding interactivity only where a page needs it. Pages call application
services directly. The signature area is a small script on a drawing canvas.

| Path | Responsibility |
| --- | --- |
| `src/SignMy2257.Web/` | Host, pages, authentication, command line |
| `src/SignMy2257.Core/` | Domain types, validation, authorization rules, plan limits |
| `src/SignMy2257.Infrastructure/` | Database, encrypted files, images, PDF, email, backups |
| `tests/SignMy2257.UnitTests/` | Rules without external resources |
| `tests/SignMy2257.IntegrationTests/` | HTTP, database, files, email, and checks of the documents |
| `tests/scripts/` | The browser scripts, in a simulated page |
| `tools/` | Commands for maintaining the project |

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

A daily backup of the database, files, keys, and closure folders is written to
`backups/`, keeping 14.
No stored file is deleted while it is copied, so the copy holds every file its
database names.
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
Performer personal fields, ID details, producer addresses, and production
locations are encrypted column values using the same scheme. Account email addresses, company names,
production titles, identifiers, URLs, dates, and states are stored unencrypted.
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
| .NET and ASP.NET Core | 10.0 | Long-term support release; built-in JSON console logging |
| Blazor Web App, ASP.NET Core Identity | 10.0.15 | Pages, accounts, passkeys |
| Entity Framework Core with SQLite | 10.0.15 | Persistence and migrations |
| KillerPdf.Engine | 1.9.6 | PDF generation; MPL-2.0 from 1.9.5, earlier versions GPL-3.0 |
| Liberation Sans (inside the engine package) | 2.1.5 | PDF font; SIL Open Font License 1.1 |
| Microsoft.ML.OnnxRuntime | 1.32.0 | Required by the engine for OCR, which is unused; its native libraries are excluded |
| Magick.NET-Q8-AnyCPU | 15.1.0 | Decodes JPEG, PNG, and HEIC and re-encodes |
| MailKit | 4.18.2 | SMTP client with TLS |
| QRCoder | 1.6.0 | QR codes for authenticator setup and PDF records; this version adds no further dependencies on .NET 10 |
| xunit, FluentAssertions | 2.9.3, 7.2.0 | Tests; FluentAssertions 7 keeps the Apache 2.0 license |
| Microsoft.NET.Test.Sdk, xunit.runner.visualstudio, Microsoft.AspNetCore.Mvc.Testing | 17.14.1, 3.1.4, 10.0.15 | Test running and the in-memory web host |
| markdownlint-cli2 | 0.24.0 | Markdown lint |
| Node.js | 24 in CI | Runs the browser script checks only; the application does not use it |
| Prettier, ESLint, @eslint/js, globals, Vitest, jsdom | 3.10.1, 10.15.0, 10.0.1, 17.14.0, 5.1.0, 31.0.1 | Format, lint, and test the browser scripts |
| Caddy | 2.10 | HTTPS reverse proxy |

HEIC decoding on both container architectures MUST be proven by a test before
release.

## 10. Build, run, test, and release

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
dotnet format SignMy2257.slnx --verify-no-changes \
  --exclude src/SignMy2257.Infrastructure/Persistence/Migrations
npm ci
npm run format:check
npm run lint
npm test
npm audit --audit-level=high
npx --yes markdownlint-cli2@0.24.0 README.md ENGINEERING.md HANDOFF.md \
  AGENTS.md CHANGELOG.md DEPLOYMENT.md SECURITY.md CONTRIBUTING.md "agents/*.md"
```

Development run: `dotnet run --project src/SignMy2257.Web`.

The container image is multi-stage on .NET 10 images, has a `.dockerignore`
excluding data, logs, keys, and local settings, and is deployed behind a reverse
proxy such as Caddy that provides HTTPS. Compose mounts the data directory and
supplies the key and SMTP password as secrets.

Caddy checks `/health/ready` every 2 seconds, with a 2-second timeout, so a
restarted application takes traffic within seconds of becoming ready. With
Caddy's default of 30 seconds, requests after a restart got a 503 for about
that long.

Behind Cloudflare, the `Caddyfile` trusts the address ranges in
`cloudflare-ips.caddy`, and no others, to name the visitor in `CF-Connecting-IP`.
`tools/cloudflare-ranges.sh` rewrites that file from the lists Cloudflare
publishes; `--check` says whether it is out of date. Caddy then sends that one
address as `X-Forwarded-For`, and the application trusts only Caddy:
`SignMy2257__TrustedProxies` is the Compose network. From any other sender Caddy
ignores forwarded addresses, so the setup is harmless where Cloudflare is not
used. Cloudflare's "Pseudo IPv4" MUST NOT be set to overwrite headers, which
replaces the visitor's address.

CI runs build, tests, formatting, Markdown lint, the script format check, lint,
and tests, dependency vulnerability checks that fail on high severity, and an
image build for both architectures. It
runs only when started by hand, so start it for a branch before merging:
`gh workflow run CI --ref <branch>`. Deployment is manual. Warnings are treated
as errors.

Tests read this file and fail when its versions, build commands, default limits,
configuration, web routes, quoted messages, or worked examples drift from the
code. They also fail when `CHANGELOG.md` or `HANDOFF.md` holds a pull request
number, commit id, or merge state. `tools/changelog-status.sh` prints those
facts for each changelog entry from git. Another test fails when C# or Razor
code uses the null-forgiving operator without a comment on its line or the line
above.

`npm run changelog:status` runs the same command. Node.js 22.13 or later is
needed for the script checks only.

## 11. Verification plan

| Requirements | Test |
| --- | --- |
| REQ-AUTH-* | Integration tests for each flow; manual passkey check per browser |
| REQ-ORG-*, REQ-PROD-*, REQ-SEC-1 | Matrix of every route and role, including cross-company attempts |
| REQ-PERF-*, REQ-SIG-* | Token reuse, expiry, concurrency, isolation, blank and undersized signatures, and touch input on phones |
| REQ-IMG-* | Boundary sizes, wrong content with an image extension, orientation, metadata removal, HEIC |
| REQ-IMG-10 | The photo page with its upload button, checked by tests and in a browser |
| REQ-PDF-* | Extract text and images from a generated PDF; verify name, hash, and QR code modules; request the record page with and without access |
| REQ-PLAN-*, REQ-MSG-*, REQ-ADM-* | Controlled clock tests, including the worked example; fake SMTP server |
| REQ-DATA-* | Controlled clock tests including the retention example and mail failure; deletion removes rows and files; account deletion keeps submissions |
| REQ-SEC-2 to REQ-SEC-7 | Search data files and logs for known test values; check headers and limits |
| REQ-SEC-7 behind Cloudflare | Tests check the lines of `Caddyfile`, `compose.yaml`, and `cloudflare-ips.caddy`; the address the application sees is checked on a deployment behind Cloudflare |
| REQ-SEC-10 | Notices are raised for each event and not for a rejected change or an ordinary request; the hit threshold, windows, and separate addresses; the texts hold no personal data; the request posted, its truncation, retries, the daily limit, and the settings checks |
| REQ-SEC-9 | Every decoy and method is refused the same way with no cookie; near misses reach the ordinary page; no real route or page mentions a decoy; the log line, its worked example, a forwarded address from a trusted and an untrusted sender, and control characters in a path |
| REQ-COMP-* | Replace the container and verify data; run on both architectures |
| REQ-A11Y-1 | Automated scan plus keyboard and screen reader review |
| REQ-UI-* | Date format tests; manual review of every page in both variants on a phone and a desktop, with contrast checks |
| REQ-PERFM-1 | Load test on the stated hardware |

Field rules in section 4 have boundary tests. Core rules require at least 90
percent line coverage. Test data is synthetic; real identity documents MUST NOT
be used.

## 12. Decisions

| ID | Decision | Rationale | Rejected | Consequence |
| --- | --- | --- | --- | --- |
| D-1 | Producers are custodians of records | The app only generates forms | Service as custodian | No inspection or long-term archive features |
| D-2 | Performer accounts are optional | Low friction with reuse available | Required, or none | Two submission paths |
| D-3 | Co-producers are read-only | One party controls a record | Shared editing | Only the primary corrects records |
| D-4 | SQLite on an external volume | Low cost and simple operation | Database server | One instance only |
| D-5 | Application-level encryption | Protects stolen volumes and backups | Plain storage; encrypted database engine | No database search on encrypted fields |
| D-6 | Manual payments with a paid-through date and editable limits | No payment processor | Card billing, message credits | Administrator effort |
| D-7 | SMTP email first | A self-hosted server is possible | SMS first, because vendors restrict adult content | Operator manages deliverability |
| D-8 | Rebuild the structure instead of patching | Current design allows one performer per link and has no accounts | Incremental repair | Existing data is not migrated |
| D-9 | Delete productions 365 days after their last update | Limits stored identity data and cost | Keep until deleted | Producers must download records to meet longer legal periods |
| D-10 | Performers sign by drawing | Required by the owner for legal reasons | Typed attestation only | Signing needs a touch screen or pointer |
| D-11 | Generate the PDF on submission; producers can only request resubmission | Immediate result for the performer | Producer approval first | Rejected PDFs exist and are marked |
| D-12 | Remove prototype code during the rebuild | Git history keeps it | Keep both | No incremental compatibility |
| D-13 | Producers are responsible for legal retention beyond 365 days | Each producer is custodian of records | Seven-year storage in the service | The service warns and offers downloads |
| D-14 | Only the performer signs | Owner decision | Producer countersignature | One signature per form |
| D-15 | Keep only the PDF after a configurable period | Roughly halves stored data | Keep originals for the whole retention period | Separate originals are no longer available later |
| D-16 | Mark submissions reviewed without adding approval | Shows which forms nobody has checked | Approval before the PDF exists | A downloaded PDF does not show review status |
| D-17 | Name every company with access when the performer signs | Performers learn who sees their ID | Name only the primary producer | Later co-producers are covered by a general statement |
| D-18 | Performer accounts can save and reuse identity images | Less repeated uploading | Upload on every form | The service holds images outside any production |
| D-19 | The retention period is configuration, 365 days by default | Operators can match their obligations | Fixed period | Shortening it affects existing productions, after warnings |
| D-20 | Generate PDFs with KillerPdf.Engine | Owner decision; permissive for this use | QuestPDF | A young library with a large unused OCR dependency |
| D-21 | A scanned record shows the production title, date, and primary producer to anyone | Owner decision: identifies a document without performer details | Record number and status only; sign-in required | Anyone with the code learns which producer made which production |
| D-22 | The official domain is `signmy2257.com`, so the production public base URL is `https://signmy2257.com` | Owner decision | None | Record QR codes hold this address, so it must keep serving them |
| D-23 | Recipients can opt out of all messages except access, security, and deletion warnings | Owner decision | Opting out of everything | Deletion waits on warnings, so they cannot be refused |
| D-24 | Declining browser storage ends the visit | Owner decision | Setting necessary cookies without asking; partial use | The site cannot be used, only read about, without accepting |
| D-25 | A person's own information, including security settings, is in one user profile | Owner decision, for producers and performers alike | Separate security and performer pages | The security page moved to `/profile/security` |
| D-26 | Profile contacts are stored only; stage names and social links may fill a performer form | Owner decision; addresses and numbers are unverified | Using them to sign in or send messages | The sign-in address is managed separately |
| D-27 | Deleting a profile entry needs confirmation | Owner decision; it cannot be undone | Immediate deletion | One more step to delete |
| D-28 | Social platform and account names cannot contain commas | Owner decision; the performer form separates the parts with commas | Changing the performer form | A name containing a comma cannot be entered |
| D-29 | A lawyer reviews the statement wording before any real data | Owner decision | Review at launch; no review | Real use waits for the review |
| D-30 | Performers review the document before signing it | Owner decision; until now it was first seen as the finished PDF | Signing at the end of the data form | A second step, and unsigned details must be held between the steps |
| D-31 | The review step is a web page built from the same content as the PDF | Owner decision; readable on phones | Showing draft PDF pages | Line and page breaks differ from the PDF |
| D-32 | The repository is public, under the MIT license | Owner decision | A private repository | Documents and history are open to anyone |
| D-33 | Unreferenced files are removed by an age-limited sweep | Files left by an interrupted change would otherwise be kept forever | A table of pending deletions | A restore with a database older than its files loses the newer files after a day |
| D-34 | The records ZIP holds an index page and PDFs only | Owner decision; the PDFs embed the images | Also including the separate image files | Separate originals cannot be downloaded in bulk |
| D-35 | Only primary owners and administrators delete records, confirming with a random code | Owner decision; deletion is permanent | Any member; typing the name | Members must ask an owner |
| D-36 | A final deletion warning counts once one primary owner's mail server accepts it | Owner decision; one bad address cannot block deletion forever | Requiring every owner | Other owners may miss the warning |
| D-37 | A closed company can be restored by a command from retained SQL and the ZIP | Owner decision | Keeping the encrypted files | Separate images are not restored |
| D-38 | Closure files are encrypted at rest and deleted when the last production would have expired | Owner decision; they hold identity documents | Plain files; keeping them forever | No restore after that date |
| D-39 | Records are removed only after the owner confirms the download | Owner decision; the server cannot tell that a file was saved | Removing when the transfer ends | An unconfirmed company stays, read-only |
| D-40 | Closure files are kept at least 30 days after confirmation | Owner decision; an overdue company could otherwise lose them within the hour | Only the productions' deletion dates | A closed company's identity documents may outlive its retention dates by up to 30 days |
| D-41 | Suspension stops creating, inviting, and sending, including resubmission requests and unused links | Owner decision; existing records stay usable | Making the company read-only | A suspended company can still edit and review |
| D-42 | Recorded payments are at most 999.99 US dollars | Owner decision | A higher ceiling | A larger payment cannot be recorded as one entry |
| D-43 | Performer messages carry only the company name, link, expiry, and opt-out | Owner decision; keeps performer and production data out of email | Titles or personal notes | Performers get little context |
| D-44 | Opt-out ships before invitations are emailed | Every optional message needs a way to stop it | Emailing first | Emailed invitations come last |
| D-45 | Restoring an archived production is not limited | Owner decision | Counting a restore against the active production limit | Archiving and restoring can exceed the limit |
| D-46 | The suspension email can be opted out of | Owner decision; it is not an access or security message | Always sending it | An opted-out owner learns of a suspension from the company page |
| D-47 | Full storage does not stop member invitations | Owner decision; they store no records | Blocking them too | A full company can still add members |
| D-48 | Suspension leaves details editable and restoring sends no email | Owner decision | Read-only while suspended; an email on restore | Owners are not told when they are restored |
| D-49 | Opting out needs no cookie acceptance | Owner decision: a recipient must be able to refuse messages without accepting storage (REQ-MSG-7); nothing is stored | Asking for acceptance first | One form works without an antiforgery token |
| D-50 | The message log is the outbox table | One row already holds each message's kind, times, and outcome | A separate log table | The queue and the history are kept together |
| D-51 | The daily email limit counts all companies; account holders choose 0 to 10, 3 by default | Owner decision | A count per company; a fixed limit | Without an account the limit stays 3; a producer learns an address reached its limit |
| D-52 | Only a link delivered by email causes a completion notice | Owner decision | Notifying whoever issued any link | Members who send links themselves are not told |
| D-53 | A reminder replaces the link even when it cannot be emailed | Owner decision; links are not stored, and the producer can copy the new one | Keeping the old link | The performer's old link and uploads are lost |
| D-54 | Administrators see refused emails, naming recipients who have accounts | Owner decision | Naming only the sender; keeping every address | An administrator learns that an account holder was invited by a company |
| D-55 | Only performer invitations, reminders, and completion notices can be combined | Owner decision; access, security, deletion, and suspension messages cannot wait | Combining them too | Those still arrive separately |
| D-56 | Combined email is optional, off by default, and needs an account | Owner decision | Combining by default; combining for every address | People without an account get every message separately |
| D-57 | The daily send follows the person's time zone | Owner decision; it follows daylight saving | An hour in UTC | Time zone data is needed |
| D-58 | Items in a combined email count against limits; the email itself does not | Owner decision | Free combined mail | A company's usage is the same either way |
| D-59 | Only owners of the primary producer invite and remove co-producers | Owner decision; it shares identity documents | Any member | Members ask an owner |
| D-60 | Only an owner of the invited company accepts, for a company they choose | Owner decision | Any member | The address must belong to an owner |
| D-61 | The co-producer invitation is free, can be opted out of, and is shown for copying | Owner decision | Counting it against the limit; always sending it | It is bounded by 3 per address a day and 10 unused per production |
| D-62 | A co-producer company can leave, and the primary's owners are told | Owner decision | Removal by the primary only | Another message kind |
| D-63 | A suspended or closing company cannot accept, and removal works while archived or suspended | Suspension stops taking on work; removal only takes access away | Blocking removal | An archived production's retention restarts on removal |
| D-64 | Co-producer changes do not mark records as changed | Signing covers co-producers added later | Flagging every record | A renamed co-producer is not flagged |
| D-65 | CI runs only when started by hand | Owner decision | Running on every push to `main` and pull request | A change can be merged without being tested in CI |
| D-66 | An item is held when it is first due to be sent, not when queued | A choice made meanwhile applies, and checks run at the time of sending | Deciding when queued | A message waits up to about a day |
| D-67 | Completion notices in a combined email are counted in one line | They say only that forms were submitted | One line each; naming companies | The member cannot tell which production |
| D-68 | Browser scripts are checked with Node.js tools, and tested in jsdom | The project guidance names Prettier, ESLint, and Vitest | No checks; a real browser in CI | Layout, touch, and canvas drawing are not tested automatically |
| D-69 | Document checks are integration tests that read the files | They run with the other tests, with no extra tool | A separate script | Quoted messages are matched by their fixed parts only |
| D-70 | Repeated null-forgiving operators are replaced by shared helpers, and each remaining one is commented and checked by a test | The project's .NET rule, with the owner's choice of method | Comments alone; relaxing the rule | The check reads text, so an exclamation in a string can need a comment |
| D-71 | Decoy paths are refused by a middleware ahead of routing, with a plain 404 for any method | No cookie, redirect, or page work happens for a probe; a plain body keeps the not-found page from replacing it | Registering decoy routes; 403 | A scanner can tell a decoy from a real missing page by its body |
| D-72 | Decoy hits are written to a text file in the data volume, opened for each line, and rotated by the host | A tool on the host can read it without access to the database; a moved file is replaced by a new one without a restart | A database table; the application's JSON log | The file grows until the host rotates it; a flood of hits writes a line for each |
| D-73 | Caddy names the visitor from `CF-Connecting-IP`, trusted only from Cloudflare's ranges, and sends one `X-Forwarded-For` address | The application keeps trusting only Caddy, and a forged header from anyone else is ignored | The application trusting Cloudflare's ranges with a forward limit of two; reading `CF-Connecting-IP` in the application | The ranges are a copy that must be refreshed; untested against a real Cloudflare |
| D-74 | Notices go to Pushover through an in-memory queue and a background worker, and company and account events are taken from the audit log once saved | No request waits for or fails because of Pushover, and one place lists the events | Sending inside each request; a database outbox | Notices are lost on a restart, and a rolled-back save after a flush could announce an event that did not happen |
| D-75 | Caddy checks the application's readiness every 2 seconds | A restarted application took traffic after 31 seconds with the default interval, and after 3 seconds with this one | Leaving the default; retrying requests in Caddy for a while | A probe every 2 seconds is a small request to the database each time |
| D-76 | Checking the SMTP server's certificate for revocation is a setting, on by default | The mail library's check refuses a certificate with no CRL information, which stops all email, and a deployment with such a certificate needs a way out | Always off; always on | Turning it off lets a revoked certificate through |
