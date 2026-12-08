# winget manifest (draft)

The three files in `manifest/` are not submitted. For when Windows releases exist and Boris decides to list Sozvon in winget.

Per release:

1. Replace `0.0.0` with the version in the three files in `manifest/` (`PackageVersion`, the URLs).
2. Set `InstallerSha256` to the SHA-256 of that release's `SozvonApp-win-Setup.exe`: `(Get-FileHash SozvonApp-win-Setup.exe).Hash`.
3. Check: `winget validate --manifest packaging\winget\manifest` and `winget install --manifest packaging\winget\manifest` on a test machine (not the owner's).
4. Submit: copy the three files to `manifests/a/Able1991/Sozvon/<version>/` in a fork of `microsoft/winget-pkgs` and open a pull request, or use `wingetcreate update Able1991.Sozvon --version <v> --urls <Setup.exe URL> --submit`.

Notes:

- Velopack's Setup.exe installs per user, without administrator rights, and takes `--silent`.
- After the first install the app updates itself (Velopack). `UpgradeBehavior: install` lets `winget upgrade` run the newer Setup.exe over it.
- Unsigned installers are accepted by winget but may be flagged by its SmartScreen and antivirus checks. A signed one passes more easily.
