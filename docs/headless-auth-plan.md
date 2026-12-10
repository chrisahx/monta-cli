# Plan: automatic authentication keys on headless systems

## Goal

Make `monta auth login` work without manually creating keys or exporting environment variables. Keep this CLI-only; `Monta.Core` remains unchanged.

## 1. Key-provider selection

For a new saved login:

1. If `MONTA_ENCRYPTION_KEY` is set, use it. Invalid values fail; never silently ignore the override.
2. Otherwise try the OS credential store.
3. If the OS store cannot supply and persist a usable key, automatically generate a cryptographically random 32-byte file-backed key.

Show a warning when a login first uses file-backed storage: the key is protected by user permissions, not an OS vault; obtaining both the key and database allows decryption. Do not describe a separate directory as a strong security boundary. Do not print the key.

Existing logins always use their recorded provider. A locked vault, missing file, or invalid key must fail with recovery guidance, never trigger fallback, generate a replacement, or overwrite encrypted credentials. Changing providers requires logout/login initially; no automatic migration or rotation.

## 2. File location and protection

On Linux, use a dedicated per-user configuration directory, separate from the database:

```text
~/.local/share/monta-cli/monta.db
~/.config/monta-cli/keys/<store-id>.key
```

Respect absolute XDG configuration paths. Use the platform-equivalent private configuration directory on macOS/Windows. Namespace file keys by a stable identifier derived from the canonical database path so separate `MONTA_DATA_DIR` stores do not share or delete each other's keys. This identifier is not secret.

- Directory permissions: `0700`; key permissions: `0600` on Unix. Restrict Windows ACLs to the current user.
- Create files exclusively with private permissions from the outset; finish writing/flushing before using the key to encrypt tokens.
- Coordinate reads/creation/deletion using the existing database state lock. Do not overwrite an existing key during creation.
- Reject symlink/reparse-point key paths and unsafe dedicated directories; validate file type and exact key length. Do not chmod unrelated parent directories.
- Reuse small helpers in `PrivateFiles` where appropriate, but do not use its current `OpenOrCreate` behavior for loading a required existing key.
- Keep key material out of logs, JSON, exception text, repository files, and temporary files. Clear in-memory buffers where practical.

Keep the key directory automatically determined for the first version; no new configuration framework or key-management commands.

## 3. Persist provider identity compatibly

Replace `Credential.ExternalKey` with a small provider discriminator (`Native`, `External`, `File`) through an EF Core migration:

- Existing `ExternalKey = false` becomes `Native`.
- Existing `ExternalKey = true` becomes `External`.
- Never infer a provider from which key happens to be available.

Implement provider-specific load/create/delete behavior in `TokenKeys`, with a small native-store adapter for testing. Avoid a general-purpose secrets framework or an interface per provider.

## 4. Login, refresh, status, and logout

- Resolve/load the encryption key before requesting new Monta tokens, so a local key-storage failure does not unnecessarily obtain remote credentials.
- For an existing credential, verify the recorded key can decrypt it before replacing tokens; do not generate a key merely because login was requested.
- Persist provider identity with encrypted tokens in the same SQLite transaction. Keep token encryption and existing refresh safeguards unchanged.
- Reuse a valid orphan file key from an interrupted first login; never replace it silently. Invalid orphan files require explicit cleanup guidance.
- `auth status` adds non-secret `keyProvider` information when relevant.
- Human login prints a one-time warning when selecting file storage. JSON login returns a structured warning in its success data, preserving the single-object stdout contract and avoiding prompts.
- Refresh/read commands load only the recorded key and do not repeatedly emit fallback warnings.
- `auth logout` removes local credentials and the recovery pointer, then deletes only the associated CLI-managed key. Never delete an externally supplied key. If key cleanup fails, clearly report that local credentials were removed but key cleanup is incomplete; retrying cleanup must remain possible. Do not claim secure erasure or remote token revocation.
- `MONTA_ACCESS_TOKEN` remains stateless and must not create a key file or access the native store for ordinary API commands.

## 5. Focused tests

Extend the existing auth/storage tests using a fake native store and temporary real SQLite databases:

- New login prefers native storage; unavailable native storage selects a file key and warns.
- Subsequent invocations reuse the file key without environment variables or native-store access.
- Explicit external keys retain precedence; malformed external keys do not fall back.
- Migration preserves native/external provider identities and existing encrypted tokens.
- Missing/corrupt/wrong keys and locked native stores never create replacements for existing credentials.
- Concurrent login/key creation, interrupted creation, and separate data directories do not overwrite or share file keys.
- File permissions, unsafe paths, logout cleanup/retry, and provider-specific deletion.
- JSON warning/status output contains no secrets; stateless calls create no key files.

Keep tests offline and deterministic; native-store availability on CI must not determine results.

## 6. Documentation and verification

Update README authentication/security guidance: headless login is automatic, environment keys are an advanced override, file-backed encryption has weaker protection, and backups/restores must account for both paths. Backing up both artifacts together removes the database-only leakage protection; losing the key requires logout/login.

Run the repository CSharpier/CodeHealth process for changed C#, then tests and packaging smoke checks. Verify on a headless Debian 13 host without Secret Service: login, close the shell, open another shell, read charges, inspect status, and logout without exporting a key. Confirm existing native/external logins still work. Do not perform charging actions during verification.

## Delivery order

1. Provider discriminator migration and backward-compatibility tests.
2. Secure file-key lifecycle and provider-selection tests.
3. Auth lifecycle integration, status, and warnings.
4. README changes, formatting/review, full verification, and an explicitly approved CLI release.
