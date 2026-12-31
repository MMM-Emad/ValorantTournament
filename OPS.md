# Clutched — Operations

Running the deployed site: health checks, backups, restore, error tracking,
required configuration, and the deploy checklist. This is deliberately short;
it covers only what an operator needs, not how the code works.

> **⚠ Run exactly ONE API instance.** OTP codes and their send budgets
> (`OTPService`, in-memory cache), the tournament-admin cache
> (`TournamentAdminCache`, 60-second entries invalidated on admin
> add/remove), the feedback rate limiter
> (`FeedbackRateLimiter`), the background email queue
> (`EmailQueue`, bounded in-process; queued mail is dropped on restart),
> the progressive login delay and refresh gates
> (`AuthService`), the per-IP rate-limit partitions, the SignalR groups
> (no backplane) and the public-read cache (`PublicReadCache`, 15-second
> entries for tournament/bracket/team/map reads) all live in process
> memory. A second instance breaks them silently: a reset code issued by
> instance A is unknown to instance B, login guessing splits its delay
> across instances, chat/veto pushes only reach clients connected to the
> instance that sent them, and the cache's invalidation version stamp is
> per-process, so instance B keeps serving public reads up to 15 seconds
> stale after a write on instance A, and keeps honouring (or refusing)
> a tournament admin for up to 60 seconds after they were removed (or
> added) on instance A. Do not
> scale out (no multiple App Service instances / replicas) until those
> move to shared storage (database/Redis) and SignalR gets a backplane.

## Health endpoint and uptime monitoring

`GET /health` on the API, no authentication:

```json
200  { "status": "ok",       "database": "ok",          "utc": "2026-12-24T19:00:00Z" }
503  { "status": "degraded", "database": "unreachable", "utc": "2026-12-24T19:00:00Z" }
```

It checks that the API process is up **and** that the database answers
(`CanConnectAsync`, 3-second timeout). It returns no detail beyond that, and
it is exempt from rate limiting, so polling it cannot throttle itself. The
verdict is cached for 10 seconds (5 when degraded) and concurrent polls share
one database probe, so hammering the endpoint cannot drain the connection
pool; the trade-off is that an outage or recovery can take up to ~10 seconds
to show up here, which is nothing against a 1-minute poll interval.

Point an uptime monitor (UptimeRobot, Better Stack, Azure availability test,
…) at it:

- **URL:** `https://<api-host>/health` — HTTPS, not HTTP. Outside Development
  the API redirects HTTP to HTTPS, and a monitor following that redirect can
  report "up" for the wrong reason.
- **Interval:** 1–5 minutes.
- **Expect:** HTTP 200, and if the monitor supports a keyword check, the body
  containing `"status":"ok"` (the degraded body never contains it).
- **Timeout:** 10 seconds (the endpoint itself answers within ~3s).
- **Alert after 2 consecutive failures**, so one blip during a deploy or an
  app-pool recycle does not page anyone.

A 503 with the process up means the database is unreachable — check the
connection string and the database server first, not the API.

## Database backups

`scripts/backup-database.ps1` takes a timestamped full backup
(`<Database>-yyyyMMdd-HHmmss.bak`, compressed with checksum), verifies it
with `RESTORE VERIFYONLY`, and only then prunes that database's backups older
than the retention (default 14 days). Run `Get-Help .\scripts\backup-database.ps1 -Examples`
for usage. Notes:

- The backup path is written by the **SQL Server service account**, so the
  directory must be writable by that account, on the SQL Server machine or a
  UNC share it can reach.
- SQL Server **Express** does not support backup compression: pass
  `-NoCompression`.
- Prefer Windows authentication (omit `-SqlUser`) with the scheduled task
  running as an account that has `BACKUP DATABASE` permission. If a SQL login
  is used, its password comes from the `SQLCMDPASSWORD` environment variable
  only — never put it in the script or the task command line.
- **Azure SQL Database (PaaS)** does not support `BACKUP TO DISK`, so this
  script cannot back it up. There, rely on Azure SQL automated backups /
  point-in-time restore, and export a `.bacpac` periodically if you want a
  copy outside Azure.
- A backup on the same disk as the database is not a backup. Copy the `.bak`
  files somewhere else (another machine, object storage) on a schedule.

### Scheduling (Windows Task Scheduler)

Daily at 04:00, from an elevated prompt (adjust paths/instance):

```bat
schtasks /Create /TN "Clutched DB backup" /SC DAILY /ST 04:00 ^
  /TR "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\Clutched\scripts\backup-database.ps1 -Server .\SQLEXPRESS -Database ValorantTournamentDb -BackupDirectory D:\Backups\Clutched -NoCompression" ^
  /RU "<account with backup permission>"
```

Check it afterwards: Task Scheduler → the task → Last Run Result must be `0`.
Non-zero means no verified backup was taken (1 = backup/verify failed,
2 = sqlcmd missing or `SQLCMDPASSWORD` unset). Alert on that — a silently
failing backup job is discovered at restore time, which is too late.

### Restore

> **Warning:** `WITH REPLACE` overwrites the existing database. Everything
> written after the backup was taken is lost. Take a fresh backup of the
> current state first if there is anything in it worth keeping.

1. Stop the API (stop the App Service / app pool / process), so nothing
   writes during the restore and no connections block it.
2. Restore:

   ```sql
   USE master;
   -- SINGLE_USER forcibly disconnects everyone (ROLLBACK IMMEDIATE rolls
   -- back their open transactions): only run this in the maintenance
   -- window, with the API stopped as above.
   ALTER DATABASE [ValorantTournamentDb] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [ValorantTournamentDb]
       FROM DISK = N'D:\Backups\Clutched\ValorantTournamentDb-20261224-040000.bak'
       WITH REPLACE, RECOVERY;
   ALTER DATABASE [ValorantTournamentDb] SET MULTI_USER;
   ```

   (Skip the `SINGLE_USER`/`MULTI_USER` pair if the database does not exist
   yet on this server; if the data/log file paths differ from the original
   server, add `WITH MOVE` clauses — `RESTORE FILELISTONLY FROM DISK = N'...'`
   shows the logical names.)
3. If the backup predates a schema change, apply migrations (see deploy
   checklist) before starting the API.
4. Start the API and confirm `GET /health` returns 200.

Test a restore onto a scratch database occasionally; an untested backup is a
hope, not a backup.

## Errors and correlation ids

Every API response carries an `X-Correlation-Id` header. A caller may send
its own (plain token, max 64 chars) and it is echoed; otherwise the API
generates one. A 500 response quotes it — `An unexpected error occurred.
Reference: <id>` — and the server log line for that failure contains the same
id with method and path:

```
Unhandled exception POST /api/match/12/result CorrelationId=<id>
```

So a bug report with a reference id is one log search. 403s are logged at
Warning (permission bug or probing); other 4xx domain answers at Debug.
Logs go to the console by default — on Azure App Service that is the Log
stream / App Service logs; enable "Application Logging (Filesystem)" or send
them to Log Analytics if they need to survive restarts.

Frontend crashes: an `ErrorBoundary` around the routes shows a themed
fallback instead of a blank page, and render crashes plus
`window.error`/`unhandledrejection` are logged to the browser console with
`[ErrorBoundary]` / `[window.error]` / `[unhandledrejection]` prefixes.
Nothing is reported to a server yet.

### Adding real error tracking later (not installed)

Either option is a small, contained change; neither is wired up now.

- **Sentry** (covers API + React in one place): add the `Sentry.AspNetCore`
  package, initialise it first thing in `Program.cs` (`builder.WebHost.UseSentry(...)`
  with the DSN from configuration/environment, never committed), and on the
  client add `@sentry/react`, `Sentry.init(...)` in `main.tsx`, and a
  `Sentry.captureException(error, { extra: { componentStack } })` call inside
  `ErrorBoundary.componentDidCatch` — that component is the single hook.
  Tag releases with the deployed commit so errors map to code.
- **Application Insights** (if staying all-Azure): add
  `Microsoft.ApplicationInsights.AspNetCore`, call
  `builder.Services.AddApplicationInsightsTelemetry()`, and set the
  `APPLICATIONINSIGHTS_CONNECTION_STRING` environment variable on the App
  Service. Correlation ids above line up with its request telemetry.

## Required configuration

Names only — values live in user secrets locally and environment variables /
App Service settings in production, never in the repo. In environment
variables, `:` becomes `__` (e.g. `JWT__Key`, `Cors__AllowedOrigins__0`).

| Key | Purpose |
| --- | --- |
| `ConnectionStrings:ValorantTournamentDb` | SQL Server connection string |
| `JWT:Key` | Token signing key (long random secret) |
| `JWT:Issuer` | Token issuer, validated on every request |
| `JWT:Audience` | Token audience, validated on every request |
| `JWT:DurationInMinutes` | Access-token lifetime; must be a positive number. `appsettings.json` defaults it to 30 (the security-stamp cache revokes changed/reset passwords near-instantly, so a longer life is safe and cuts refresh traffic behind shared cafe/CGNAT IPs); an environment value overrides the default, so remove or update any old `JWT__DurationInMinutes=10` |
| `Cors:AllowedOrigins` | Array of exact client origins (scheme + host, no trailing slash). Unset falls back to localhost:5173 — wrong in production |
| `Client:BaseUrl` | Public site origin (e.g. `https://clutched.example.com`), the base of guest support-ticket links emailed to guests. Optional: unset falls back to the first `Cors:AllowedOrigins` entry. If set it must be an absolute http(s) URL or startup refuses |
| `ForwardedHeaders:ForwardLimit` | **Required outside Development** (startup refuses to guess). Proxy hops in front of the API: `1` for a single proxy (App Service alone, nginx, IIS), `2` for Cloudflare in front of App Service. Too high lets any caller forge `X-Forwarded-For` and bypass every per-IP limit; too low leaves a proxy address as the client IP. With `2`, also restrict the App Service origin to Cloudflare IPs (see deploy checklist) |
| `Auth:CookieSameSite` | `None` (default, cross-site client/API) or `Lax`. Set `Lax` once client and API share one registrable domain — see the deploy checklist |
| `BrevoSettings:ApiKey` | Brevo transactional email (OTP codes) |
| `BrevoSettings:SenderEmail` | From address for OTP email |
| `BrevoSettings:SenderName` | From name for OTP email |
| `CloudinarySettings:CloudName` | Image uploads (match screenshots) |
| `CloudinarySettings:ApiKey` | Cloudinary API key |
| `CloudinarySettings:ApiSecret` | Cloudinary API secret |
| `SupportTickets:MaxOpenGuestTickets` | Optional guest-ticket cap, default 50. Raise to 150-200 for a large tournament day (with the mail plan below) |
| `ChatImages:RetentionDays` | Optional match-chat screenshot retention, default 30 days. A background cleanup (every 6 hours, bounded batches) bulk-deletes screenshots of **finished** tournaments once the message and the tournament's last result activity are both older than this; text messages stay, image-only messages are removed, and result-log screenshot links to deleted assets are cleared. Legacy screenshots with no stored Cloudinary public id are left untouched (still viewable; see the migration note below) |
| `SupportTickets:MaxGuestEmailsPerDay` | Optional guest-email ceiling, default 35/day, the guest share of the EmailQuotaGuard daily budget (285 total: 210 password reset / 35 email change / 35 guest, `EmailQuota:*` to raise together). Raise only with a paid plan whose daily quota covers OTP + guest mail together |
| `AllowedHosts` | Host names the API answers for (e.g. `api.example.com`). `appsettings.json` ships `*`; set the real API host in production settings so a spoofed `Host` header is rejected |
| `ASPNETCORE_ENVIRONMENT` | `Production` when deployed (enables HTTPS redirect, disables Swagger) |

The API refuses to start if the `JWT:*` keys are missing or the duration is
not positive, and names the missing keys in the startup error.

### Tournament-day quotas (300 teams / ~1,000 spectators)

Free tiers do not survive a tournament day. Brevo free is 300 emails/day
shared by OTP, email change, and guest tickets — 1,500 players exhaust it
in hours, so move to a paid Brevo plan (or SES/Resend) before the event
and raise `SupportTickets:MaxGuestEmailsPerDay` and
`SupportTickets:MaxOpenGuestTickets` (150-200) to match. Cloudinary free
is 25 credits/month; screenshots are compressed in the browser before
upload (~250 KB WebP instead of 2-5 MB PNG, banners to 1280px), the
server refuses images over 2 MB, captains cap at 15 screenshots per
room (30 per room, admin exempt), ticket screenshots cap at 5 per
ticket and 5 per account per day, and all image uploads together
cap at 40/hour per IP -- so normal tournament use is ~5-9 credits
and one address cannot drain the tier with throwaway accounts. A
paid Cloudinary plan (or Azure Blob + Cloudflare) is still the safe
call for ~1,000 matches of screenshots plus banner bandwidth. Cloudflare
Turnstile on guest-ticket creation is deferred: it needs a site key and
secret from the Cloudflare dashboard, and the per-IP guest limits plus
the caps above bound the abuse meanwhile. Same deferral for Register
and ForgotPassword: add Turnstile there too once keys exist; meanwhile
the daily mail budget above, the 200/day per-IP register cap, and the
email-change age/cooldown limits bound quota burning.

## Database migrations and legacy data

Editing a migration that a database has already applied does nothing on
that database — EF only runs migrations missing from
`__EFMigrationsHistory`. The cleanups inside the migrations below help
databases that have **not** run them yet (a fresh production database, a
restore from an old backup); they are not a retroactive fix.

Some migrations create unique indexes over data that older versions of
the app could have duplicated. Run these checks against the target
database **before** `dotnet ef database update`; every query must return
no rows. If one returns rows, resolve them by hand first (merge or
rename accounts — there is no safe automatic deduplication of user
accounts), or the migration fails partway with SQL error 1505.

```sql
-- UniqueUserIdentityIndexes: duplicate emails / Discord / Riot ids.
-- DiscordId and RiotId are required columns, so legacy empty strings
-- count as duplicates too.
SELECT NormalizedEmail, COUNT(*) AS n FROM AspNetUsers
WHERE NormalizedEmail IS NOT NULL
GROUP BY NormalizedEmail HAVING COUNT(*) > 1;

SELECT DiscordId, COUNT(*) AS n FROM AspNetUsers
GROUP BY DiscordId HAVING COUNT(*) > 1;

SELECT RiotId, COUNT(*) AS n FROM AspNetUsers
GROUP BY RiotId HAVING COUNT(*) > 1;

-- RefreshTokenIndex: duplicate token hashes, or legacy tokens longer
-- than the new nvarchar(64) column.
SELECT Token, COUNT(*) AS n FROM RefreshTokenModel
GROUP BY Token HAVING COUNT(*) > 1;

SELECT COUNT(*) AS too_long FROM RefreshTokenModel WHERE LEN(Token) > 64;

-- UniqueGuestTokenHashIndex: duplicate guest token hashes
-- (practically impossible — 32 random bytes — but cheap to confirm).
SELECT GuestTokenHash, COUNT(*) AS n FROM SupportTickets
WHERE GuestTokenHash IS NOT NULL
GROUP BY GuestTokenHash HAVING COUNT(*) > 1;
```

`TournamentAndInviteRowVersion` needs no manual check: its `Up` first
expires lapsed pending invites and cancels older duplicate pending
invites (keeping the newest per team/player), so the filtered unique
index cannot trip over legacy rows. For reference, the duplicates it
would clean are:

```sql
SELECT TeamId, InvitedUserId, COUNT(*) AS n FROM TeamInvites
WHERE Status = 0 AND InvitedUserId IS NOT NULL
GROUP BY TeamId, InvitedUserId HAVING COUNT(*) > 1;
```

Rolling back (`dotnet ef database update <earlier-migration>`) is
destructive for feature migrations in general — dropping a column or
table drops its data. Two rollbacks delete rows explicitly so they can
complete at all, and neither can be undone:

- `MatchRoomPrivateChannels` Down deletes every private admin–captain
  room and its messages (the old schema allows one room per match).
- `GuestSupportTickets` Down deletes every guest ticket and its
  messages (guest tickets have no account for the restored non-null
  `UserId`).

Screenshot assets belonging to deleted messages stay orphaned in
Cloudinary after either rollback. Take a backup before rolling back,
same as before migrating.

`MatchMessageImagePublicId` adds the Cloudinary id column chat
screenshots were missing, so revert cleanup and tournament delete can
delete the asset with the row. It needs no preflight, but it cannot
backfill: messages sent before it have a null public id, and their
screenshots leak in Cloudinary when their room is torn down. Those
orphans are bounded by the pre-migration chat volume; clean them up by
hand in Cloudinary if the account matters. Captain screenshots cap at
15 per captain per room and 30 per room (admin exempt, so a result
screenshot can always be posted by staff); older rooms may already
exceed that — captains there refuse further screenshots and keep
their history, text is uncapped.

## Deploy checklist

1. **Back up the database** before deploying anything that migrates it.
2. Run the migration preflight queries above (duplicate emails, Discord
   and Riot ids, refresh tokens) and resolve anything they return.
3. Confirm the production database login can execute `sp_getapplock`
   (registration freezes, decisive bracket writes, guest-ticket
   creation, and match-chat sends/teardown use it). `public` has
   EXECUTE by default, but a restricted login may not — and a missing
   permission throws an exception on those paths instead of returning the
   "busy, try again" response. Player registration waits up to 10s for a
   shared lock and freeze operations up to 15s for the exclusive one, so a
   player only sees "busy" while a freeze (close/draw/publish) is running.
   Exclusive locks wait at most 15s; every applock command's timeout
   outlives its lock wait, so contention answers "busy", never a 500.
4. Apply EF migrations against the production database:
   `dotnet ef database update --project ValorantTournament.Infrastructure --startup-project ValorantTournament.API`
   (with the production connection string in the environment).
5. Set/verify the configuration above on the host, especially
   `Cors:AllowedOrigins` (the real client origin),
   `ASPNETCORE_ENVIRONMENT=Production`, and `AllowedHosts` to the real API
   host name (the repo default is `*`, which accepts any `Host` header).
   Confirm the host runs a single API instance (see the warning at the top).
   Set `ForwardedHeaders:ForwardLimit` to the actual proxy-hop count — it
   is required outside Development and the API will not start without it:
   `1` for App Service (or nginx/IIS) alone, `2` only for Cloudflare in
   front of App Service.
6. HTTPS: the API redirects HTTP→HTTPS outside Development and trusts
   `X-Forwarded-For`/`X-Forwarded-Proto` from the proxy (Cloudflare / App
   Service front end). That trust is only safe while the API cannot be called
   directly — keep the App Service access restrictions on. With Cloudflare
   in front (`ForwardedHeaders:ForwardLimit=2`) that means Azure IP Access
   Restrictions allowing **Cloudflare's IP ranges only**: if the App
   Service origin answers direct calls, anyone can forge the forwarded
   headers and every per-IP limit (rate limiting, login delay, feedback)
   is bypassable, whatever the limit is set to.
7. Deploy API and client; confirm the client was built with `VITE_API_URL`
   set to the production API URL (it is baked in at build time, and the
   build now refuses to run without it or with a localhost value).
   Host them under one registrable domain if at all possible
   (`clutched.gg` + `api.clutched.gg`, or a reverse proxy for `/api` and
   `/hubs`): on unrelated domains the refresh cookie needs `SameSite=None`,
   which Safari (every iOS browser) and Brave treat as a third-party cookie
   and drop, signing those players out on every reload. Same-site hosting
   plus `Auth:CookieSameSite=Lax` removes that whole class of logout.
8. Smoke-test: `GET https://<api-host>/health` returns 200, the site loads,
   login works, and a response header shows `X-Correlation-Id`. Then open a
   deep link directly (e.g. `https://<client-host>/tournaments/<slug>`) and
   refresh it: the client is a `BrowserRouter` SPA, so the host must rewrite
   unknown paths to `index.html` or every shared link and refresh is a 404.
   The repo carries the rewrite for the common hosts — `client/public/_redirects`
   (Netlify / Cloudflare Pages), `client/vercel.json` (Vercel),
   `client/public/staticwebapp.config.json` (Azure Static Web Apps) and
   `client/public/web.config` (IIS / Azure App Service); each platform reads
   only its own file, so they can all stay. On any other host, configure the
   equivalent fallback before announcing the link. Every fallback excludes
   `/api/*`, `/hubs/*` and `/assets/*`: if the client host also proxies the
   API same-origin, those paths must reach the API, and a missing asset
   must 404 instead of returning `index.html` with a 200.
   IIS note: `web.config` puts `<remove fileExtension=".webmanifest" />`
   before its mimeMap. A remove for a mapping the host does not have is
   a no-op, while a duplicate mimeMap (host already maps it) is a
   500.19 for the whole site — remove-then-add is safe either way. The
   one case it cannot fix is a host that locks
   `system.webServer/staticContent` at server level (500.19
   0x80070021); that needs the host to unlock the section.
   Before announcing the link, also make the social preview images
   absolute in `client/index.html`: `og:image` and `twitter:image` ship as
   the relative `/og-image.png`, which Discord/WhatsApp will not resolve.
   Replace them with `https://<client-host>/og-image.png` (and add
   `og:url`) once the production domain exists.
9. Confirm the uptime monitor and the backup task are still green after the
   deploy.
