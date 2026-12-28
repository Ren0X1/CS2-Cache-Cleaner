# Online service (Supabase)

SQL of the server side of RNX Cache Cleaner. To run your own:

1. Create a Supabase project and run the files in `migrations/` in order (SQL Editor, or `supabase db push`).
2. Put your project URL and **publishable** key in `src/RnxCleaner/Core/Cloud.cs`. Never ship the secret / `service_role` key.

| Function | What it does |
| --- | --- |
| `rnx_register(p_token, p_name)` | Registers or changes a username. Only the SHA-256 of the PC's random key is stored. |
| `p2p_create` / `p2p_join` / `p2p_leave` | Creates, joins and leaves a room. They receive a key derived from the password, never the password. |
| `p2p_sync` | Heartbeat every 20 s: keeps the place and returns the members and how to reach them. |
| `p2p_rooms` | Lists the open rooms. |
| `rnx_activate(p_token, p_code, p_machine, p_version, p_pc)` | Activates a PC with the general code, the admin code or an invitation (each person counts once). Codes are checked on the server (TOTP, secrets in Vault). 10 attempts per 10 minutes and IP. |
| `rnx_status(p_token, p_machine, p_version, p_pc, p_proof)` | Is this PC still active? Returns admin rights, beta channel, P2P ban, notice, minimum version and days allowed offline. PCs activated before 5.8.0 register here with a proof derived from the old code (for 120 days). |
| `rnx_admin_login` / `rnx_admin_session` | Opens the admin session with the admin code, or opens/closes it on a PC that is already admin. |
| `rnx_admin_overview` | Users (and accounts not migrated yet), invitations, notice, rooms, logs, history and settings for the admin panel. |
| `rnx_admin_user` | Deactivates/reactivates a user, grants or removes admin, beta channel and P2P. Deactivating also removes them from P2P. |
| `rnx_admin_invite` / `rnx_admin_invite_revoke` | Creates (1, 7 or 30 days, for 1 to 100 people) and cancels invitations while they have uses left. |
| `rnx_admin_notice` | Publishes or removes the in-app notice. Optional `p_until`: only versions older than it see the notice. |
| `rnx_admin_log_delete` | Discards a support log. |
| `rnx_admin_room_close` / `rnx_admin_log` / `rnx_admin_config` / `rnx_admin_rotate` | Closes a P2P room, reads a support log, sets the minimum version or days offline (1 to 365), and creates a new general code (returns its otpauth URI once). |
| `rnx_send_log(p_token, p_message, p_body)` | Sends the user's log to the admins: up to 1 MB, 5 per day, deleted after 30 days. |
| `rnx_ping()` | Reads one value. The app calls it every 3 hours so a free project is not paused for inactivity. |

Rooms expire after 24 hours and are deleted by a `pg_cron` job, which also deletes expired or cancelled invitations 24 hours later (fully used ones stay as a record). To use your own EasyTier node as a fallback, add its address to `rnx.relays`.

**Secrets (Vault).** Activation needs three secrets in Supabase Vault (Dashboard → Project Settings → Vault, or `select vault.create_secret('<base32>', '<name>')`): `rnx_code` (general code), `rnx_admin` (admin code) and `rnx_migrate` (the code used before 5.8.0, to let old installs register). Until they exist, activation answers `not_configured` and nobody is deactivated. Every admin function checks on the server that the caller is an active admin with the session open; every action goes to `rnx.audit`.

Tables are never readable from outside. Registration is limited to 20 attempts per hour and IP; those records are deleted after one day.

You must credit the original project: see [NOTICE](../NOTICE).
