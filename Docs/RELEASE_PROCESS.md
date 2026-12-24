# DisplayMagician release process

Use this guide when progressing a change build from a local build to the stable update channel and out to the users.

**Release rule.** Record the production candidate's GitHub Actions run ID, source commit, exact four-part version, and installer SHA-256. Once a candidate passes testing, carry the same signed setup EXE through the public tester release, official pre-release, and stable release. When the code changes, build and test a new numbered candidate.

## 1. Develop and package locally

### 1.1 Preparing the development environment
Work in the DisplayMagician repository root on the release branch, e.g. `release-3.0.0`. Install Visual Studio with the .NET desktop development workload. Setup offers to install the Windows 11 SDK via WinGet if no complete x64 packaging toolset is available. On a new machine, open PowerShell as administrator and run:

```powershell
.\prepare_displaymagician.ps1
```

The setup script prepares the local signing and WiX tooling. The scripts resolve the SDK against `global.json` and can offer a compatible installation if needed.


### 1.2 Creating local development builds
For everyday development, run the default Debug/x64 build:

```powershell
.\build_displaymagician.ps1
```

To verify both configurations locally, run the following command. It cleans, restores and builds Debug first, then Release. A failed step stops the script. Both builds use the application rules in [DisplayMagician/.editorconfig](../DisplayMagician/.editorconfig). The x64 solution maps the application to AnyCPU, matching the Release configuration used for production signing.

```powershell
.\build_displaymagician.ps1 -Configuration Both -Platform x64
```

For local installer checks to test the release build, run a Release/x64 build:

```powershell
.\build_displaymagician.ps1 -Configuration Release -Platform x64
```

Look for the versioned `DisplayMagicianSetup_v<version>.exe` printed by the build. Debug and Release bundles land in `DisplayMagicianBundle\bin\x64\Debug\` and `DisplayMagicianBundle\bin\x64\Release\` respectively. The Release MSI is at `DisplayMagicianPackage\bin\x64\Release\en-US\DisplayMagicianPackage.msi`.

### 1.3 Testing local development builds locally
Use a spare PC, VM, or Windows Sandbox where local policy permits installation. 

To use a locally built installer, review the [bundle build guide](../DisplayMagicianBundle/README.md#test-in-windows-sandbox) where it explains using Windows Sandbox locally and `.\Sandbox\Start-DisplayMagicianSandbox.ps1` and `-ManualInstall` to test installation and testing upgrading from an older build.

## 2. Check hosted signing when packaging or CI changes

In this step you can test the build and sign process using a test release after you have made changes to packaging, CI, or signing. This uses the SignPath test-certificate in the build. This build will not work on users PC's as it is only signed using the SignPath test certificate. The user would need to install the SignPath test certificate in their truasted store for the installation to work.

In GitHub Actions, run **Build and sign test release** on `release-3.0.0` after changes to packaging, the runner, or signing. Confirm the MSIX, MSI, and setup steps complete and that the run uploads the versioned test installer. Use a test machine configured to trust the public SignPath test certificate to exercise that installer. For an app-only fix, you can proceed to the production candidate once the hosted pipeline has been proven.

## 3. Build and sign a production candidate

In this step, you will create and sign a production build. This build will then go through a staged testing process that will ensure that the build is reliable on real hardware before it is considered stable.

1. Push the candidate commit to your release branch, for example `release-3.0.0`. In **Actions**, open **Build and sign a production candidate**, select your release branch in **Run workflow**, and confirm the intentional production signing request. Verify that the run shows the expected branch and commit.
2. Sign in to [SignPath](https://app.signpath.io/). Approve the signing requests for the **MSIX**, **MSI**, and **setup EXE** as they appear in the SignPath UI. The build waits for each signed input before packaging the next stage. Click **Approve** within 15 minutes for each request. The active signing step logs the direct request link.
3. Check that the run succeeded and open its summary. Record the **run ID**, **source commit**, **version**, and **installer SHA-256**. The production artifact ZIP contains the signed EXE, `SHA256SUMS.txt`, and `build-info.json`. Save the run ID for promotion. The Actions download requires GitHub sign-in and expires according to artifact retention.
4. If SignPath reports a publisher mismatch, compare the GitHub publisher variable with the certificate subject in SignPath. Correct the repository variable and start a new candidate run so the resulting manifests contain the corrected publisher.

To verify a downloaded EXE, open PowerShell in the folder containing the extracted file. Replace `3.0.0.338` with the actual version:

```powershell
Get-FileHash -LiteralPath '.\DisplayMagicianSetup_v3.0.0.338.exe' -Algorithm SHA256
Get-AuthenticodeSignature -LiteralPath '.\DisplayMagicianSetup_v3.0.0.338.exe'
```

Compare the hash to the candidate's SHA-256 and check that the signature status is `Valid` for the expected publisher.

## 4. Publish a public tester production release candidate

Run the promotion workflows from a branch that contains the current workflow definitions and tester notes. Before publishing a tester release, confirm the catalogue workflow and generator on `develop` both exclude `test-*` tags.

Next, we actually make the created production candidate build available for our testers to test. The idea is that we start weith a small number of testers pickjed from our Github issues, or that we post the release in the Github Discussions so that people are made aware of it, and download it. We want to start small so that we can find issues quickly, and then fix them and release a new public tester build. This cycle continues until we are happy that we have a reliable build.

1. Run **Create public test release**. Leave `build_run_id` blank for the latest successful production candidate on `release-3.0.0`, or enter a specific run ID. Use the exact run ID if more than one candidate is under test.
2. The action verifies the selected artifact and publishes the same signed EXE under a tag such as `test-v3.0.0.338`. It uses `Docs/TESTER_RELEASE_TEMPLATE.md` for the standing testing instructions and adds the build version, SHA-256, changes since the previous tester build when comparable, and a link to compare against the latest stable release. Edit the template on the branch from which you run the workflow to improve future tester notes.
3. Open the published tester pre-release and verify the version, checksum, and download. Test the public link in a signed-out browser. Share the direct asset link in **Release Announcements** or a relevant issue. The tester tag is excluded from the release catalogue and both in-app update channels.
4. Start with targeted testers, then widen testing. Check clean install, first launch, repair and uninstall. Confirm that the app gets sparse package identity, and exercise display and audio profile switching and game shortcuts. On copies of real v2 data, upgrade from both `2.7.2.1` and `2.7.2.26` and check that shortcuts and settings survive. Recreate display profiles and reassign them to the shortcuts that need them.
5. If you fix a defect, build and test a new numbered candidate. Once a candidate passes, record its precise run ID and hash. Keep the artifact available for the official promotion. If it has expired, select another tested candidate or build and test a new version.

## 5. Publish the official pre-release

Once the build has proven reliable with the small tester group, publish the official pre-release on GitHub. This prepares the same installer we built in step 3 for a wider audience. Users who selected Prerelease in DisplayMagician will be offered the update after you deploy to their channel in step 6.

1. Merge the tested candidate's source commit into `main` using a merge that preserves that commit. The exact commit matters for release provenance. For a check from PowerShell, replace the example tag with the tested tag and confirm that the second command exits with code `0`:

   ```powershell
   git fetch origin main --tags
   git merge-base --is-ancestor test-v3.0.0.338 origin/main
   $LASTEXITCODE
   ```

2. Run **Create official pre-release** and enter the run ID of the candidate that passed. This action publishes immediately under the official tag, such as `v3.0.0.338`. The action checks that the candidate commit is in `main` and attaches the exact signed installer from the candidate.
3. Check the release has the pre-release flag, the asset is downloadable, and its SHA-256 equals the one tested. Edit the notes if needed and make sure they link to the **Code signing policy**. Complete these edits before refreshing the catalogue so users get the intended notes.
4. Run **Update DM release catalogue** on GitHub. The promotion uses GitHub Actions? repository token, so run the catalogue workflow manually for this publication. Use the resulting catalogue PR as described below.

Release events can start the catalogue workflow for any tag. For a non-tester tag whose commit is not in `main`, the workflow reports that it skipped the catalogue update rather than failing. The workflow definition must be present on the repository's default branch for automatic release events to use it.

## 6. Import the catalogue and deploy Prerelease

This will make the changes to the DisplayMagicain Admin Server, which will tell the users that a new pre-release build is available for download. This needs to happen so that the DisplayMagician instances know that they need to offer the upgrade.

1. Review the catalogue PR, which updates `.displaymagician/release-catalogue.json`. Check the official version, installer URL, release notes and SHA-256. Check that tester tags and drafts are absent. The generator includes v3 releases and pre-releases only when their tags point to commits in `main`. Merge the PR into `main`.
2. Open **Releases** in the DM admin server and click **Get Release Catalogue from GitHub**. In **Configure Updates**, confirm the imported version and installer match the official release.
3. In the **Prerelease** channel, choose that installer, review the update settings, and click **Save and deploy Prerelease**. Confirm the version in **Active Update Versions** and **Show current client-sync.json**. Deployment publishes the feed and the channel's release announcement from the imported notes.
4. Test the update prompt and upgrade on a v3 client opted into pre-releases. Observe the release long enough to assess regressions. Continue to stable when the tester and pre-release results support it.

## 7. Promote the same release to Stable

After a few weeks of the pre-release being live, and having real users performing automatic updates, we will have a good idea whether the release is stable. If it is stable enough, then we want to promote the pre-reealse to a full stable build. Follow these sterps to do that.

1. Edit the existing official GitHub release. Clear **Set as a pre-release**, set it as the latest release, and save. Keep the version tag and signed asset.
2. Run **Update DM release catalogue** or use the fresh PR that your edit already triggered. Confirm the release is marked stable and the installer SHA-256 stays the same. Review and merge the PR into `main`, then select **Get Release Catalogue from GitHub** again in the admin server.
3. In **Stable**, select the verified installer, review the update settings, and click **Save and deploy Stable**. Confirm both active versions and the generated feed. If **Prerelease** still points to an older build, deploy the same stable installer there as well.
4. Test the stable update path on a v3 client and update the public website's download section and signing-policy link for the v3 launch. A client already running the same version has the same installer version that you just promoted.

## 8. (v2 -> v3 upgrade only) Bring the v2 fleet across after stable is proven

The v2 fleet has a separate updater. Its endpoint is [the legacy update.json](https://displaymagician.littlebitbig.com/update/update.json). The v3 app uses the [combined client sync feed](https://sync.displaymagician.com/sync/client-sync.json). Deploying Stable in the admin server publishes the v3 feed. The legacy feed needs its own explicit update.

1. Wait until the stable v3 release and upgrade behaviour have been validated. Save a recovery copy of the currently served legacy `update.json`.
2. Follow the admin server's `GITHUB_PAGES_AND_LEGACY_UPDATE_CUTOVER.md` and `DMV3_UPDATE_AND_TELEMETRY_SPEC.md` for the legacy feed location and bridge policy. Update the legacy Stable and Prerelease entries to offer the official signed v3 EXE, exact four-part version, official changelog URL, and the verified SHA-256. Keep the existing URL and legacy JSON schema.
3. The agreed bridge plan calls for a mandatory update from `v2.0.1.0` onward. Validate the configured minimum version and the update behaviour on isolated `2.7.2.1` and `2.7.2.26` installations before rolling it out broadly. Include an older-client check of the mandatory version boundary.
4. After publication, check both feeds and repeat an update check from each fleet build. Check that the signed official installer downloads and that the installed v3 client reads the new feed. Track adoption over time using the available reports and update checks. Devices become eligible as they check in, so full fleet installation takes time.

## If a release needs to be pulled back

- Stop sharing the affected tester link and record the version, run ID, and symptoms. Build a fresh candidate for a fix.
- For a live v3 channel, deploy the previous known-good installer to the affected channel in the admin server and verify the published feed. Review the automatic release announcement and retract any stale announcement as appropriate. This changes what the updater offers on future checks.
- For the legacy bridge, restore the saved known-good legacy JSON and verify the result with an actual v2 client.
- Keep the tested hashes and run links available to diagnose the rollout. A corrected release gets its own version and signing run.
