# Deploying Everest ERP

Everything runs with Docker Compose on one Linux server (e.g. a Hostinger VPS):

| Container | What it does | Reachable from the internet |
|---|---|---|
| `web` | Caddy: serves the React app, forwards `/api` to the API, gets and renews HTTPS certificates (Let's Encrypt) automatically | Yes, ports 80 and 443 |
| `api` | ASP.NET Core API (runs as a non-root user) | No |
| `db` | PostgreSQL 17 | No |
| `backup` | Daily database + uploaded-files backup to `deploy/backups/`, keeps 14 days; restore-tests each one; sends an encrypted copy off the server | No |

Data lives in Docker volumes: `everest_db-data` (database), `everest_files` (uploaded receipts and documents), `everest_keys` (sign-in cookie keys), `everest_caddy-data` (certificates).

## What you need

- A VPS with **Ubuntu 22.04 or 24.04**, at least **2 vCPU / 4 GB RAM** (the first build needs ~2 GB) and 40 GB disk. Hostinger "KVM 2" fits.
- A domain or subdomain for the system, e.g. `erp.everest-edu.com`.
- SSH access as root.

## First install

**1. Point the domain at the server.** In your DNS provider, add an `A` record for the subdomain with the VPS IP address. Wait until `ping erp.everest-edu.com` shows the VPS IP. HTTPS will not work before that.

**2. Connect to the server** and install git:

```bash
ssh root@YOUR_SERVER_IP
```

```bash
apt-get update && apt-get install -y git
```

**3. Get the code.** The repository is private, so give the server read-only access with a *deploy key*:

```bash
ssh-keygen -t ed25519 -N "" -f ~/.ssh/everest_deploy -C everest-server
```

```bash
cat ~/.ssh/everest_deploy.pub
```

Copy the output into GitHub → repository → **Settings → Deploy keys → Add deploy key** (leave "Allow write access" off). Then:

```bash
printf 'Host github.com\n  IdentityFile ~/.ssh/everest_deploy\n' >> ~/.ssh/config
```

```bash
git clone git@github.com:mohammedyasinalali/erp-everest.git /opt/everest
```

Prepare the server (Docker, a firewall allowing only SSH/80/443, automatic security updates):

```bash
sh /opt/everest/deploy/setup-vps.sh
```

**4. Configure.**

```bash
cd /opt/everest/deploy && cp .env.example .env && chmod 600 .env && nano .env
```

Fill in every value; the `OFFSITE_…` ones wait for step 7. For the database password:

```bash
openssl rand -base64 32
```

**5. Start.** The first build takes a few minutes.

```bash
./deploy.sh
```

**6. Sign in** at `https://your-domain` with `ADMIN_EMAIL` / `ADMIN_PASSWORD` from `.env`. You'll be asked to choose a new password right away; the one in `.env` stops working after that. Then create the other accounts from **Users**.

**7. Set up the copy off the server** ([below](#a-copy-off-the-server)). Until then the backups exist only on this server, and **Settings → Backups** warns about it.

## Updating

After changes are merged into `main`:

```bash
cd /opt/everest/deploy && ./deploy.sh
```

It pulls the code, **backs up first**, rebuilds, and restarts. Database migrations run automatically on start. Users may see the site unavailable for a few seconds while the API restarts; they stay signed in.

## Backups

- Every day at `BACKUP_TIME_UTC` (default 23:30 UTC = 02:30 Istanbul) into `/opt/everest/deploy/backups/`:
  - `db-YYYYMMDD-HHMMSS.dump`, the database (checked to be readable before it's kept)
  - `files-YYYYMMDD-HHMMSS.tar.gz`, the uploaded receipts and documents
- Older than `BACKUP_KEEP_DAYS` (default 14) are deleted. Files are readable by root only.
- Back up now:

  ```bash
  docker compose run --rm backup now
  ```

Backups on the same server don't help if the server is lost: set up the copy off the server, below. Hostinger's automatic VPS snapshots (hPanel → VPS → Snapshots & Backups) are worth turning on as well, but they sit with the same provider.

## A copy off the server

After each daily backup and its restore test, the same job encrypts the two files and sends them to S3-compatible storage at **another provider**. It then checks that what is stored there is what it sent, and removes copies older than `OFFSITE_KEEP_DAYS` (default 30).

The files are encrypted on the server, with a **public key**, before they leave. The storage provider can't read them, and neither can someone who gets hold of the server's settings: only the **private key** opens them, and it is never put on the server.

**Settings → Backups** in the app shows when a copy last reached the storage, and warns after 36 hours without one. Until this is set up it warns that there is no copy off the server.

**1. Storage.** Any S3-compatible storage works, as long as it isn't the server's own provider. With Backblaze B2, for example: create a **private** bucket, then an **application key** that is allowed that bucket only, with read and write. The page gives the key's id and secret once, and the bucket's page gives its S3 endpoint.

**2. The key pair.** Make it on the server; it is only printed, never saved there:

```bash
docker compose run --rm --no-deps --entrypoint age-keygen backup
```

It prints three lines: when it was made, the public key (`age1…`), and the private key (`AGE-SECRET-KEY-1…`). Save all three in a file **away from the server**: in the company's password manager, and printed in the safe. **Whoever loses the private key loses every copy off the server; nobody can open them without it.** Then clear the terminal.

Keep a copy of `deploy/.env` in the same place once step 3 is done: a new server needs the same settings to reach the storage.

**3. Settings.** In `deploy/.env`:

```bash
# The bucket's S3 endpoint, and its region: the part of the endpoint after "s3."
OFFSITE_S3_ENDPOINT=https://s3.eu-central-003.backblazeb2.com
OFFSITE_S3_REGION=eu-central-003
OFFSITE_S3_BUCKET=everest-backups
# The application key's id and its secret
OFFSITE_S3_ACCESS_KEY=...
OFFSITE_S3_SECRET_KEY=...
# The PUBLIC key from step 2
OFFSITE_AGE_RECIPIENT=age1...
```

**4. Start it and send the first copy:**

```bash
docker compose up -d --build backup
```

```bash
docker compose run --rm backup offsite
```

The last line says what was sent. **Settings → Backups** now shows the copy.

**The key that can't delete.** For more safety, give the server a key that may write and read but not delete, set `OFFSITE_KEEP_DAYS=0`, and let a lifecycle rule on the bucket remove old copies. Then even someone who takes over the server can't wipe the copies.

### Proving the copy restores

Do this once after setting it up, and again every few months. It needs the private key, so it isn't part of the nightly run. Put the key file on the server for the test, at `/root/everest-backup.key`, and delete it after:

```bash
docker compose run --rm -v /root/everest-backup.key:/run/offsite.key:ro backup fetch
```

It brings the newest copy back into `backups/from-offsite/`, opens it with the key, and prints the dump's path inside the container (`/backups/from-offsite/db-….dump`). Restore-test that one, in the separate database as always:

```bash
docker compose run --rm backup verify /backups/from-offsite/db-20261118-233000.dump
```

```bash
rm /root/everest-backup.key
```

### When the server is lost

On the new server: do the first install with the same `deploy/.env` values, put the private key at `/root/everest-backup.key`, bring the newest copy back with `fetch` as above (or a given one: `backup fetch 20261118-233000`), and restore it:

```bash
./restore.sh backups/from-offsite/db-20261118-233000.dump backups/from-offsite/files-20261118-233000.tar.gz
```

Then delete the key file from the server again.

Without the settings, the copies can still be reached by hand: download the two `.age` files of one backup from the provider's website, and open each on any computer that has [age](https://github.com/FiloSottile/age) and the key file:

```bash
age -d -i everest-backup.key -o db-20261118-233000.dump db-20261118-233000.dump.age
```

## Restore test

A backup is only worth what a restore of it gives back. After each daily backup the same job restores it into a separate database (`everest_restore_test`), checks it there, and drops that database. The live database and files are never touched.

It checks that:

- the accounts and their positions (permissions) are there,
- the treasury's locations, movements and closings load, and the balances can be worked out from them,
- every uploaded file the data points to is in the files archive, and the newest document is read back whole.

Both the backup and the restore test are recorded, and **Settings → Backups** in the app shows when each last succeeded, with a warning after 36 hours without one.

Test a backup by hand, the newest one or a given one (for example yesterday's):

```bash
docker compose run --rm backup verify
docker compose run --rm backup verify /backups/db-20261118-233000.dump
```

## Restoring

From `/opt/everest/deploy`, with the two files from the same backup (the files archive is optional):

```bash
./restore.sh backups/db-20261118-233000.dump backups/files-20261118-233000.tar.gz
```

It asks for confirmation, stops the app, replaces the database (and the uploaded files), and starts it again. This was tested end to end: data changed after the backup was gone, and deleted files were back.

## Day-to-day

| Task | Command (in `/opt/everest/deploy`) |
|---|---|
| Status | `docker compose ps` |
| API logs | `docker compose logs -f --tail 200 api` |
| Web/HTTPS logs | `docker compose logs -f --tail 200 web` |
| Restart everything | `docker compose restart` |
| Disk usage | `df -h && docker system df` |

**HTTPS doesn't work:** check the DNS record points to the server, that ports 80 and 443 are open (`ufw status`), and read `docker compose logs web`. Let's Encrypt limits retries, so fix DNS before restarting many times.

## Security notes

- Only Caddy is reachable from outside. The API and the database are on Docker's internal network.
- `.env` holds the secrets: keep it `chmod 600`, never commit it (it's git-ignored).
- The firewall (`ufw`) allows only SSH, HTTP and HTTPS. Docker publishes only ports 80 and 443.
- HTTPS everywhere (HTTP redirects), HSTS, a strict Content-Security-Policy, and no framing. Uploads above 12 MB are refused at the proxy.
- The first admin must replace the password from `.env` on first sign-in.
- The cookie encryption keys on the `everest_keys` volume are stored unencrypted (the API logs a warning about it at start). Anyone who can read the server's Docker volumes could forge sign-in cookies, so keep root access to the server restricted.

## Tested

The CI job `production-stack` builds these images from the real Dockerfiles, starts the full stack with `DOMAIN=localhost` on ports 8080 and 8443 (`HTTP_PORT`, `HTTPS_PORT`; the runner uses 443 itself), and runs `smoke-test.sh`. That covers the HTTPS redirect and security headers, the app and API health, admin sign-in with a Secure cookie, the forced password change, no demo data, a restorable backup, and the copy off the server: sent encrypted to a stand-in storage, brought back with the private key, and restore-tested.
