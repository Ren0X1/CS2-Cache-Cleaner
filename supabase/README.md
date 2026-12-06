# Online service (Supabase)

SQL of the server side of RNX Cache Cleaner. To run your own:

1. Create a Supabase project and run the files in `migrations/` in order (SQL Editor, or `supabase db push`).
2. Put your project URL and **publishable** key in `src/RnxCleaner/Core/Cloud.cs`. Never ship the secret / `service_role` key.

| Function | What it does |
| --- | --- |
| `rnx_register(p_token, p_name)` | Registers or changes a username. Only the SHA-256 of the PC's random key is stored. |
| `rnx_ping()` | Reads one value. The app calls it every 3 hours so a free project is not paused for inactivity. |

Tables are never readable from outside. Registration is limited to 20 attempts per hour and IP; those records are deleted after one day.

You must credit the original project: see [NOTICE](../NOTICE).
