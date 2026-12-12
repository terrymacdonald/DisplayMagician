# Code signing policy

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## Signed releases

Official Windows releases of DisplayMagician are built from the source code in this GitHub repository using GitHub Actions.

Production releases are submitted to SignPath.io for code signing after the build has completed.

Production signing requests require manual approval before SignPath will sign the release.

## Team roles

### Authors / Committers

Terry MacDonald (@terrymacdonald)

Authors are trusted to modify the DisplayMagician source code and build configuration.

### Reviewers

Terry MacDonald (@terrymacdonald)

Changes submitted by contributors through pull requests are reviewed before being merged into the repository.

### Approvers

Terry MacDonald (@terrymacdonald)

Approvers are authorised to approve production code-signing requests in SignPath.

## Privacy

DisplayMagician shares anonymous usage metrics by default. The metrics payload does not contain any personally identifiable information. We do not store your IP address and instead use a randomly generated installation ID to count activity from the same installation over time. The data we track includes the DisplayMagician version, Windows build, update channel, launch count, active minutes, graphics library, and number of connected displays, all of which help us identify new features we need to create. You are able to stop sharing metrics at any time by opening **Settings** and clearing the **Share anonymous usage metrics** checkbox.

## Build and signing process

DisplayMagician release artifacts are built using GitHub Actions from the source code and build scripts contained in this repository.

Unsigned release artifacts produced by GitHub Actions are submitted directly to SignPath.io for signing.

The production signing policy requires manual approval before a release artifact can be signed.

The SignPath integration verifies the relationship between the GitHub source, build workflow and artifact submitted for signing.