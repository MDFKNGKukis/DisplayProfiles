# Updates and release numbers

## Installing an update

1. Save your edits and finish any active game rule. Open **Update → Check for updates**. The app checks the [latest stable release](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest) once at launch, including when starting in the tray. Use this button to check again.
2. Check the version and download size. If a compatible package is available, choose **Update and restart** and confirm.
3. For a full release, exit the app from the tray. Extract the entire portable ZIP into a new writable folder. Open `DisplayProfiles.exe` and re-enable **Start with Windows** there if you used it before.

The **Update** button uses your accent color when a newer stable release exists, even if it requires the full portable ZIP. Opening the window again from the tray does not repeat the check. A failed request preserves any release already confirmed in this session. The app never installs an update on its own.

Public installations check GitHub anonymously. Private review machines can use an existing local GitHub CLI session for the embedded repository. This requires a separate per-user opt-in outside the portable folder. The optional directory setting points GitHub CLI at its own configuration. Display Profiles never reads the credentials. To disable private checks, remove the local opt-in file `%LOCALAPPDATA%\DisplayProfiles-Publisher\private-updates.txt` and restart the app. Other private reviewers can download the portable ZIP while signed in to GitHub. Drafts and prereleases are excluded.

**The first public release** uses the tag `v1.0.0` and displays **1.0**. The older `v1.0` and `v1.1` tags refer to private test builds. Switch to the public series using the full ZIP once. The updater rejects downgrades and repeated versions. Use three-component tags for future public releases to keep them distinct from test builds.

### What changes on disk

The compact update contains the app executable, two libraries, a dependency descriptor, the manifest and its signature. The updater checks the version, runtime compatibility, signature and SHA-256 hashes. It backs up the replaced files in a `.previous-…` directory. If replacement fails, it attempts to restore the original files. After a power loss or interrupted installation you may need the full ZIP.

Profiles and rules live separately in `%LOCALAPPDATA%\DisplayProfiles`. Close the app before backing up this folder. Keep your previous installation until you have verified the new one.

## Preparing the next release

`Directory.Build.props` is the version source. The app hides a zero patch number in its interface. GitHub tags, signed manifests and ZIP names use all three components.

| Change from 1.0 | PowerShell command | GitHub tag | Signed version |
| --- | --- | --- | --- |
| Bug fix | `.\scripts\Next-Version.ps1` | `v1.0.1` | `1.0.1` |
| New features | `.\scripts\Next-Version.ps1 -Part Minor` | `v1.1.0` | `1.1.0` |
| Major release | `.\scripts\Next-Version.ps1 -Part Major` | `v2.0.0` | `2.0.0` |

1. Run one version command once. Add `-WhatIf` to preview it. Update `CHANGELOG.md` in English and commit the changes.
2. On the signing computer, run `.\scripts\Build.ps1 -SignUpdate`. The build script runs tests and prepares files in the folder named after the tag under `dist`. The normal build works without a private key.
3. Test the portable app and use `tests/Installer.ps1 -Old <previous-folder> -New dist/portable -Package <signed-zip>` to check signature rejection, rollback, installation and version checks in an isolated folder.
4. Push the tested commit and create a GitHub release draft for that commit using the tag printed by the version script. Attach the full portable ZIP. Attach `DisplayProfiles-Update-win-x64.zip` under that exact name only if the installed runtime, updater and dependencies are compatible. A runtime or helper change can require a full portable release.
5. Check the English notes, version number and downloads before publishing. Publishing a release preserves the repository's visibility.

The signing key is protected by Windows for the original local user in `%LOCALAPPDATA%\DisplayProfiles-Publisher\DisplayProfiles.key`. **Keep the private key off GitHub.** The repository contains only the public verification key in `UpdateKey.txt`. Keep a secure backup of your Windows profile before moving computers. If the signing key is lost, distribute a new full portable build with a new verification key.

See the GitHub documentation on [releases](https://docs.github.com/en/rest/releases/releases), [release assets](https://docs.github.com/en/rest/releases/assets) and [managing releases](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository).
