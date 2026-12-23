# Contributing to RNX Cache Cleaner

Thanks for wanting to help! Bug reports, ideas, translations and code are all welcome.

## Reporting a bug

Open a [bug report](https://github.com/Ren0X1/CS2-Cache-Cleaner/issues/new?template=bug_report.yml) and include:

- The RNX version (bottom left of the window) and your Windows version.
- What you did, what you expected and what happened instead.
- The relevant part of the log: `%LOCALAPPDATA%\RNX Cache Cleaner\RNX_Cleaner.log` (also in **Settings → Activity → Log**). Remove personal data such as e-mail addresses or account names first.

Security problems should not be reported in public issues; see [SECURITY.md](SECURITY.md).

## Suggesting a feature

Open a [feature request](https://github.com/Ren0X1/CS2-Cache-Cleaner/issues/new?template=feature_request.yml) and explain the problem it solves. Features that inject into games or touch anti-cheat systems are out of scope.

## Building

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
cd src/RnxCleaner
dotnet build -c Debug
```

Debug builds run without administrator rights (some features, such as restore points or registry tweaks, need them and will report it). Release builds are produced by GitHub Actions; Google Drive backup and activation need private files that are not in the repository (`Assets/google_client.json`, `Assets/activation.secret`). Never commit them.

## Pull requests

1. Fork the repository and create a branch from `main`.
2. Keep the change focused: one fix or feature per pull request.
3. Make sure `dotnet build -c Release` finishes with **0 errors and 0 warnings**.
4. Every text shown in the app lives in `Core/Strings.cs` and must be provided in the 6 languages (English, Spanish, Russian, German, French, Chinese). If you can't translate one, say so in the pull request.
5. User settings belong in `Core/Settings.cs` and must also be included in the portable backup (`Settings.Portable`).
6. Describe what you changed and how you tested it.

By contributing you agree that your work is published under the [GPL-3.0 license](LICENSE).
