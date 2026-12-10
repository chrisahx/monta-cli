# Build and release procedures

## Distribution split

- `vX.Y.Z` (or `vX.Y.Z-rc.1`): standalone **CLI** release. Six archives: glibc Linux, macOS and Windows, each on x64 and ARM64. The version is embedded in `monta --version`; CLI packaging never produces a NuGet tool.
- `core-vX.Y.Z` (or `core-vX.Y.Z-rc.1`): **Core SDK** release with `Monta.Core.X.Y.Z.nupkg`. GitHub Releases only; no automatic NuGet.org push.
- The versions are independent. Core releases and prereleases are always marked `latest=false`; only a stable CLI release becomes the installer's latest release. Do not manually mark a Core release as GitHub's latest.

Both workflows validate SemVer before building. Creating releases requires pushing an explicitly approved tag, and the final publishing jobs use the `github-release` environment. Configure required reviewers/tag restrictions for that environment in repository settings. Only publishing jobs get `contents: write`; PR CI cannot publish. No signing keys, NuGet credentials or user tokens are needed for ordinary CI.

## Before the first public release

The repository has no declared license. The workflows deliberately fail before public distribution until:

1. The owner chooses and adds a nonempty root `LICENSE`. Core packs this file as NuGet license metadata and CLI archives include it automatically. Do not choose a license on the owner's behalf.
2. The maintainer reviews dependency redistribution requirements and the generated `THIRD-PARTY-NOTICES.txt`. Packaging collects restored NuGet license metadata, supplied license/copyright/notice files, and the matching .NET runtime license and third-party notices. The index includes development dependencies too. License URLs/expressions alone may not satisfy every obligation; review missing upstream text and supplement the generator if needed.
3. Set repository Actions variable `RELEASE_LICENSE_CONFIRMED=true` to record that review. This is not a legal determination by the build tool.
4. Configure the `github-release` environment and review the unsigned/not-notarized initial distribution policy. README documents possible Gatekeeper/SmartScreen warnings; do not advise disabling OS security globally.

No public tag/release is created by an ordinary branch build or by running the local smoke scripts.

## Verification

```sh
dotnet tool restore
dotnet test -c Release --filter 'Category!=Live'
python3 -B -m unittest discover -s tests -p 'test_*.py' -v
bash scripts/smoke-pack.sh
```

CI builds/extracts archives and smoke-tests each on a matching runner: Ubuntu 24.04 x64/ARM64, macOS 15 Intel/ARM64, and Windows x64/ARM64. Unix jobs run the installer tests with actual generated archives. Linux x64 also runs in a `runtime-deps` container that contains OS prerequisites but **no .NET host, SDK or runtime**, with networking disabled. To repeat that check locally after publishing:

```sh
bash scripts/smoke-no-dotnet.sh artifacts/standalone/monta 0.1.0
```

Smoke checks run outside the checkout with an explicit temporary `MONTA_DATA_DIR`, verify the version/help, migrate/open a real SQLite database via `auth status --json`, and refuse an unconfirmed action. They do not authenticate or send control requests. Installer preflight itself only checks version/help, never a user's authentication state.

To package a local publish (the version must match):

```sh
dotnet publish src/Monta.Cli -c Release -r linux-x64 -p:PublishProfile=Standalone -p:Version=0.1.0 -o artifacts/standalone
python3 scripts/release.py package-cli --tag v0.1.0 --rid linux-x64 --publish artifacts/standalone --output artifacts/release
python3 scripts/release.py checksums artifacts/release
```

The archive is flat and contains only `monta` (or `monta.exe`), generated dependency notices, and `LICENSE` when present. Packaging rejects unexpected runtime sidecars instead of silently dropping them. .NET native components are included for extraction; these are self-contained binaries, not statically linked executables. No trimming/AOT is enabled because EF Core, migrations, command binding and credential integration must remain intact.

## Publishing an approved version

After merging verified changes and obtaining explicit approval of the versions:

```sh
# CLI only; example version, do not push until approved.
git tag v0.1.0
git push origin v0.1.0

# SDK only; may use a different version.
git tag core-v0.1.0
git push origin core-v0.1.0
```

The CLI workflow validates/tests, builds all six archives, generates one `SHA256SUMS`, and publishes a GitHub Release only when every platform succeeds. The Core workflow tests, packs only Core, restores it into an independent app with an isolated cache/source, and attaches its package and checksum to a separate release. A failed publishing job does not overwrite an existing release; fix the issue and review before retrying.

After release, test the README installer against GitHub's assets. For prereleases, use `bash install-monta.sh --version vX.Y.Z-rc.1`; after a stable release, also check the default latest-stable path. Updates keep old bundles to avoid breaking running processes. Never delete the current symlink target.

NuGet.org publication is intentionally not implemented: it requires separate explicit authorization, package ownership, and a protected environment configured for trusted publishing. Downloading Core from its GitHub Release and using a local NuGet feed works without that integration.
