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
| `rnx_ping()` | Reads one value. The app calls it every 3 hours so a free project is not paused for inactivity. |

Rooms expire after 24 hours and are deleted by a `pg_cron` job. To use your own EasyTier node as a fallback, add its address to `rnx.relays`.

Tables are never readable from outside. Registration is limited to 20 attempts per hour and IP; those records are deleted after one day.

You must credit the original project: see [NOTICE](../NOTICE).
