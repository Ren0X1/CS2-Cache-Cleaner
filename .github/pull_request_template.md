## What does this change?

<!-- A short description of the fix or feature. Link the issue if there is one (Fixes #123). -->

## How was it tested?

<!-- What you ran or checked. -->

## Checklist

- [ ] `dotnet build -c Release` finishes with 0 errors and 0 warnings
- [ ] New texts are in `Core/Strings.cs` in the 6 languages
- [ ] New user settings are saved in `Settings.cs` and included in the portable backup
- [ ] No private files committed (`google_client.json`, `activation.secret`)
