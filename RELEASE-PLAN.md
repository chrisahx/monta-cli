# Standalone `monta` CLI and Core release plan

## Deliverables

- **CLI:** Stop distributing `Monta.Cli` as a NuGet tool. Publish a self-contained, single-file `monta` (`monta.exe` on Windows) for Linux, macOS, and Windows on x64 and ARM64. End users do not need a .NET SDK or runtime. This is not a statically linked binary: .NET still uses OS libraries, and persistent login still needs a supported OS credential store or an externally supplied encryption key.
- **Installer:** Follow [CodeHealth's installer](https://github.com/chrisahx/codehealth/blob/main/install.sh): a user-local Bash installer for Linux/macOS, with a pasteable README command, latest-stable updates, and optional version pinning. As in CodeHealth, Windows users download and extract a ZIP from GitHub Releases; `monta.exe` needs no .NET installation.
- **Core:** Keep `Monta.Core` as an independent NuGet package, with its own tagged GitHub Release. Attach its `.nupkg`. Pushing to NuGet.org is a separate publishing step that requires authorization and configured package ownership/trusted publishing.

## 1. Build the standalone CLI

- Remove `PackAsTool`, `ToolCommandName`, and CLI NuGet metadata. Mark the CLI non-packable, retain the Core project reference, and set the executable name to `monta`.
- Add `src/Monta.Cli/Properties/PublishProfiles/Standalone.pubxml`. Start from [CodeHealth's publish profile](https://github.com/chrisahx/codehealth/blob/main/src/CodeHealth.Cli/Properties/PublishProfiles/Standalone.pubxml): self-contained, single-file, no trimming or Native AOT. Unlike CodeHealth, bundle native libraries for extraction so SQLite and the .NET runtime don't need deployed sidecars. Keep the platform credential-store integration unchanged.
- Derive the binary version from the CLI release tag and expose it via `monta --version`. Ensure archive staging has only the executable and applicable license/notices. Use `monta-v<version>-<rid>.tar.gz` for Linux/macOS and `.zip` for Windows. The initial Linux targets are glibc, not Alpine/musl.

## 2. Add the installer and document it

- Add a root `install.sh` following the CodeHealth download, validate, stage, then switch flow. Detect OS/architecture, default to the latest stable CLI release, and accept `--version vX.Y.Z` and `--install-dir PATH`.
- Verify the selected archive against the release's `SHA256SUMS` and validate its members before extraction. Stage in a private, versioned directory under `~/.local/bin/.monta-bundles/`. Smoke-test the staged executable, then atomically replace `~/.local/bin/monta`. A failed install or update must leave the previous command and authentication data untouched. Do not require sudo or silently edit shell profiles.
- Put one copy/paste command in `README.md`, with a separate download-and-inspect example, PATH guidance, and Windows ZIP instructions. Proposed Linux/macOS command (usable after the first stable CLI release):

  ```sh
  curl -fsSL https://raw.githubusercontent.com/chrisahx/monta-cli/main/install.sh -o install-monta.sh && bash install-monta.sh
  ```

- Document the distinction between no .NET prerequisite and ordinary OS requirements (e.g. libsecret and a working Secret Service session for native Linux credential storage). Retain the headless auth alternatives. Document checksum verification as an integrity check, not a signature.

## 3. Separate the release workflows

- Follow [CodeHealth's release workflow](https://github.com/chrisahx/codehealth/blob/main/.github/workflows/release.yml) for the CLI: validate `vX.Y.Z` or a prerelease tag, build and test, publish a per-RID matrix, assemble archives and checksums, and upload them together with generated notes. Use only a stable CLI release as GitHub's `latest`; prereleases require a pin.
- Add a separate workflow for `core-vX.Y.Z` tags. Validate the tag, pack **only** `Monta.Core` using the tag version, restore that package into an isolated consumer, and attach it and its checksum to a Core GitHub Release marked `--latest=false`. A Core SDK release must not change what the CLI installer downloads. If NuGet.org publication is desired, gate it separately on a protected release environment and configured trusted publishing.
- Update existing CI and `scripts/smoke-pack.sh` to verify Core package consumption and the standalone CLI; remove the CLI `dotnet tool install` check. Give release creation permission only to the jobs that publish release assets. PR and ordinary branch CI do not publish.

## 4. Verify before creating public releases

- Build archives for all six RIDs and smoke-test each on a matching runner or test host. Run the extracted binary outside the source tree, including on a machine/container without .NET installed. Check `--version`, `--help`, `auth status --json` against an isolated local database (exercises SQLite), and refusal of an unconfirmed action. These checks use no live credentials and send no charging requests.
- Test the Bash installer on Linux and macOS with real build artifacts: platform selection, latest and pinned versions, checksum mismatch, unsafe archive members, custom install paths, and an update failure that preserves the working install. Verify a Core-only consumer restores with no CLI artifacts.
- Confirm repository licensing and required notices before public distribution; the repository currently has no declared license. Decide whether to sign/notarize binaries or document OS trust warnings for the initial release. After verification and explicit approval of the versions, push the CLI and Core release tags and check the README installer against the published assets. No tag or public package is created as part of this planning step.
