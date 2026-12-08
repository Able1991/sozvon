# Windows releases: updater, CI, signing

Status: prepared on the `windows-app` branch, nothing published. Each step below that publishes or merges waits for Boris's «да».

Decided: unsigned for now. Windows warns on the first install only (the browser, then SmartScreen: «Подробнее» → «Выполнить в любом случае»); Velopack's updates do not go through SmartScreen. The install folder stays `SozvonApp`. The Azure signing below stays dormant until a certificate exists. Users' instructions: README, README.ru and docs.html, «Windows (предварительная версия)». A winget manifest draft is in `packaging/winget`.

## How updates work on Windows

- **Packaging:** [Velopack](https://velopack.io) 1.2.161 (`windows/pack.ps1`, the `vpk` tool of the same version).
  - Package id `SozvonApp`, channel `win`.
  - The app installs per user into `%LOCALAPPDATA%\SozvonApp`, with no administrator rights. This is deliberately not `%LOCALAPPDATA%\Sozvon`: that folder is the engine's data (models, voices, settings), and an uninstall removes the install folder whole.
- **Feed:** `releases.win.json` in the latest GitHub release of `Able1991/sozvon`, next to the Mac's `appcast.xml`. The app reads it through Velopack's `GithubSource`.
- **In the app** (`Shell/AppUpdater.cs`, rules in `Sozvon.Core/Updates/AppUpdates.cs`, as the Mac's Sparkle setup):
  - «Обновлять автоматически» is on by default (`AutoUpdate` in settings.json). Once a day the app checks the feed, downloads in the background, and installs only in a quiet moment: no recording, transcription, engine update, call holding the microphone, open window or setup wizard. Then it restarts in a few seconds.
  - With the switch off, it checks once a day and only says «Доступна версия …» in About and the tray menu; the user installs.
  - «Проверить обновления» in About checks now. It installs at once unless a recording or transcription is running.
  - After an update, the notification «Sozvon обновлён до …» is shown once.
  - A build Velopack did not install (from the repository, `install-local.ps1`) says «В этой сборке обновления выключены».
  - `SOZVON_UPDATE_FEED=<folder or URL>` points a test install at a feed of its own.
  - The uninstall hook removes «Открывать при входе», so the Run key does not point at a deleted exe.
- **Engine:** at every launch the engine shipped next to the app goes into the data folder when its version differs (EngineSync). A changed `uv.lock` then updates the venv in the background, with the queue held. See the checklist, «Engine updates after an app update».

### Checked locally

- The portable package (no shortcuts, no registry), with a local feed:
  - 0.1.98 found 0.1.99, downloaded and installed it by itself, and was running 0.1.99 six seconds later.
  - With the switch off, 0.1.99 showed «Доступна версия 0.1.100» and installed it on «Проверить».
- Not checked: Setup.exe (it writes Start menu and desktop shortcuts and an Apps entry), and the feed on GitHub itself.

## CI (`.github/workflows/windows.yml`)

- Runs on a push to `windows-app` and by hand, on `windows-latest`.
- Steps: Core tests, `vpk` install, `pack.ps1` with version `<next patch>-ci.<run>` (for example `0.1.10-ci.12`), upload of `build/windows` as a workflow artifact, kept 14 days.
- No release, no tag, no change to `release.yml`.
- Signing runs only when the six Azure secrets below exist. Otherwise the step says so and the packages stay unsigned. The run prints the signature status of Setup.exe either way.

## Plan: how the Windows build joins the release (for Boris to approve)

1. **Merge into main.**
   - `windows-engine` first: the engine's Windows platform code, already merged with main at each release and tested on both systems.
   - Then `windows-app`: `windows/`, the Windows docs and `.github/workflows/windows.yml`.
   - One pull request each. The Mac CI must stay green: the Windows code is not built on the Mac, and the engine's changes run in the Mac engine tests.
   - The app branch's own `WIP` history can be squashed in the merge.
2. **Release job.** In the same PR or the next one, `release.yml` gets a `windows` job.
   - `runs-on: windows-latest` and `needs:` the Mac job, so the GitHub Release already exists.
   - Steps:
     - `vpk download github --repoUrl … --channel win` (so deltas are built from the previous Windows release);
     - `pack.ps1 -Version <tag>` with signing;
     - `vpk upload github --repoUrl … --channel win --tag v<tag> --merge --token $GITHUB_TOKEN`, which adds the Windows assets to the Mac's release.
   - The Mac job, `appcast.xml` and the DMG stay as they are.
3. **First Windows release.** Release notes say "Windows: preview". README and the site link `releases/latest/download/SozvonApp-win-Setup.exe`. About keeps «сборка Windows, предварительная» until Boris decides otherwise.
4. **Before the first tag with Windows**, run once from a branch: the job packs and uploads to a draft release, Boris installs it on a clean Windows user, then the draft is deleted.

## Signing: what Boris does himself

An unsigned Setup.exe gets a SmartScreen warning on every download and looks like an unknown publisher. A signed one builds reputation over time. Azure Trusted Signing (now also called Azure Artifact Signing) is about $10 a month on the Basic plan. It needs no hardware token and works from GitHub Actions.

1. **Check eligibility first.** Public-Trust identity validation is open to organizations, and to individual developers only in some countries. As far as I know that was the USA and Canada when it opened to individuals, but check the current list on the Azure Trusted Signing page.
   - If Boris's country is not covered, the alternative is an OV code-signing certificate with cloud signing, for example SSL.com eSigner or Certum SimplySign. `pack.ps1` would then pass `--signParams` (signtool) instead of the Azure file. Tell me which, and I adapt the workflow.
2. **Azure account and subscription.** Pay-as-you-go, billing by card. Accounts are Boris's to create; I do not create them.
3. **Trusted Signing account.** In the Azure portal: Create resource → Trusted Signing Account. Choose a region and note its endpoint, for example `https://weu.codesigning.azure.net/`, and the account name.
4. **Identity validation.** In the account: Identity validation → New → Public Trust → Individual or Organization, with documents. Wait for approval; it can take days.
5. **Certificate profile.** In the account: Certificate profiles → Create → Public Trust, using the validated identity. Note the profile name.
6. **App registration for CI.** In Microsoft Entra ID: App registrations → New (for example `sozvon-signing`).
   - Create a client secret.
   - On the Trusted Signing account: Access control (IAM) → Add role assignment → «Trusted Signing Certificate Profile Signer» for this app.
7. **GitHub secrets.** In the repository: Settings → Secrets and variables → Actions. Add:

   | Secret | Value |
   |---|---|
   | `AZURE_TENANT_ID` | Directory (tenant) ID of the app registration |
   | `AZURE_CLIENT_ID` | Application (client) ID |
   | `AZURE_CLIENT_SECRET` | the client secret's value |
   | `AZURE_SIGNING_ENDPOINT` | the account's endpoint URL |
   | `AZURE_SIGNING_ACCOUNT` | the Trusted Signing account name |
   | `AZURE_SIGNING_PROFILE` | the certificate profile name |

   The next run of the Windows workflow signs, and «Is it signed» prints `Valid` with the publisher's name.

## Open questions for Boris

- «да» on Windows releases, and on the merge plan above.
- Later: the signing route (Azure Trusted Signing, if eligible, or an OV certificate) and who owns it.
- Whether the first Windows release is marked preview.
