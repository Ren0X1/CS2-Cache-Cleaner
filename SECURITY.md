# Security Policy

## Supported versions

Only the [latest release](https://github.com/Ren0X1/CS2-Cache-Cleaner/releases/latest) receives fixes. RNX updates itself, so please update before reporting.

## Reporting a vulnerability

Please **do not** open a public issue. Report it privately through [GitHub Security Advisories](https://github.com/Ren0X1/CS2-Cache-Cleaner/security/advisories/new) with:

- The affected version and what an attacker could do.
- Steps to reproduce or a proof of concept.

You will get an answer as soon as possible, and a fix will be released before the details are made public.

## Verifying downloads

Every release includes `SHA256SUMS.txt` with the SHA256 fingerprint of the installer and the portable `.exe`. Check a download in PowerShell with:

```powershell
Get-FileHash .\RNX_Cache_Cleaner.exe -Algorithm SHA256
```
