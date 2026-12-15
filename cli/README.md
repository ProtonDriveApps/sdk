# Proton Drive CLI

Command-line interface for **Proton Drive**. Use it to script backups, uploads, downloads, and sharing workflows against your cloud Drive, with machine-readable output for automation.

The CLI is built with [Bun](https://bun.sh) and uses the Drive SDK under the hood integrating all required dependencies (such as HTTP client, crypto library, caching, etc.).

## Requirements

- [Bun](https://bun.sh) 1.4.5, the version in `engines.bun` of `package.json` (for development builds from this repository; the build checks it)
- A Proton account and browser access for sign-in
- A secret store provided by your OS:
    - Windows: Windows Credential Manager
    - macOS: Keychain Services
    - Linux: libsecret (e.g., GNOME Keyring, KWallet)

## Download the CLI

Download the latest release from [proton.me/download/drive/cli](https://proton.me/download/drive/cli/index.html).

On Linux x64, use **`linux/x64-baseline`** if the default **`linux/x64`** build crashes at startup with `Illegal instruction` (common on NAS and embedded CPUs without AVX2). The baseline build avoids AVX2 and runs on a broader range of x86-64 hardware.

## Install and build (from source)

From the `cli` directory:

```bash
bun install
bun run build
```

This produces a standalone executable at **`release/proton-drive`** with embedded Bun. Add that directory to your `PATH`, or invoke it with a full path.

### Application identification (`x-pm-appversion`)

Every application using the Proton Drive service must set the `x-pm-appversion` header. See [top-level README](../README.md#operational-requirements) for more details.

Running `bun run build` embeds a value `external-drive-sdkclijs` by default. If you fork the CLI, customize this value by setting the `CLI_APP_VERSION_NAME` environment variable when you build.

Official release builds use `cli-drive`. Unmodified CLI repackaged for a distribution may use `cli-drive-<distro>`. Do not use this identifier for any other purpose.

## Authentication

Sign-in uses the browser (no password on the command line):

```bash
./release/proton-drive auth login
```

After a successful login, the CLI stores the session in the **OS secret store** (see [Where data is stored](#where-data-is-stored)). Log out with `auth logout`.

## Usage

**Interactive shell** (no arguments):

```bash
./release/proton-drive
```

**One-shot commands** (good for scripts):

```bash
./release/proton-drive filesystem list /my-files
./release/proton-drive filesystem upload ./local-folder /my-files/parent
./release/proton-drive sharing status /my-files/shared-folder
```

**Discover commands and their usage:**

```bash
./release/proton-drive help
./release/proton-drive filesystem upload --help
```

**Version:** (to verify the CLI and SDK versions)

```bash
./release/proton-drive version
```

**Automation-friendly output**: pass **`--json`** (`-j`) for structured results.

**Verbose output**: Use **`--verbose`** (`-v`) for logs directly in the console. Log level is configured separately, see [Environment variables](#environment-variables)).

## Uploading through a shared link (URL access)

`url-access upload` uploads into a folder shared by URL access with **editor** rights, without a Proton account on the machine. It suits unattended backups: the machine holds only the link and its password, never account credentials.

```bash
export PROTON_DRIVE_URL='https://drive.proton.me/urls/<token>#<generated-password>'
export PROTON_DRIVE_URL_PASSWORD='<custom password>'   # omit if the link has none
./release/proton-drive url-access upload --remote-path /myhost ./backup.tar.gz.age
```

- **Secrets never go on the command line.** The part of the link after `#` is half of its password, so the whole link is a secret. Give both through `PROTON_DRIVE_URL` and `PROTON_DRIVE_URL_PASSWORD`, or `--secrets-file` (link on the first line, custom password on the second, `chmod 600`). On a terminal, the CLI prompts for whatever is missing, without echoing it. Logs record the link token (the part before `#`), not its password.
- **No sign-in.** The command refuses to run while an account is signed in, so uploads are always anonymous. Anonymous uploads appear to the owner as uploaded by an anonymous user.
- **Headless servers:** the default credentials store needs an OS secret service (libsecret on Linux), and the CLI fails at startup without one. Set `PROTON_DRIVE_CREDENTIALS_STORE=unsafe_file`: this command never signs in, so no session is ever written.
- **`--remote-path`** is a folder inside the shared folder (default: its root). Missing folders are created.
- **Conflicts** default to `rename` for files and `merge` for folders, so unattended runs never prompt. `create-new-revision` is available on request. Trashing the remote copy is not offered: URL access cannot trash, and the server lets it delete only items created in the same session within the last hour.
- **Thumbnails** are off by default; pass `--thumbnails` to generate them.

What the link allows, set by the server, not by this command:

- Anyone with the link and its password can **read** everything in the shared folder. Encrypt backups before uploading.
- Anyone with the link and its password can also **replace the contents of any file** in the folder, including files the owner uploaded, by adding a new revision. Earlier revisions stay in version history. Share a dedicated folder that holds nothing but backups.
- The uploader cannot delete or prune older uploads. Remove them from the owner's account.

Create the link from a signed-in machine with `sharing set-url <path> --role editor --password <password>`. See [`examples/url-access-backup.sh`](examples/url-access-backup.sh) for an encrypted backup script built on this command.

## Thumbnails

On upload, the CLI generates WebP thumbnails for common image types (JPEG, PNG, GIF, BMP, TIFF, WebP) using [Bun's built-in image API](https://bun.com/docs/runtime/image) (requires Bun 1.3.14+). Use **`--skip-thumbnails`** (**`-t`**) on `filesystem upload` when you do not need previews or your system doesn't support Bun's image API.

## Timestamps

On upload, the CLI stores each file's local modification time, encrypted, with the file. Folder modification times are not stored.

On download, files get the current time by default. Pass **`--preserve=timestamps`** to `filesystem download` or `photo download` to restore the stored modification time:

- Files get the stored modification time, or the time the downloaded revision was uploaded if none was stored.
- Folders are not restored, as their modification time is not stored.
- Access time is set to the same value, as it is not stored.

```bash
./release/proton-drive filesystem download --preserve=timestamps /my-files/photos ./restore
```

## Environment variables

| Variable | Purpose | Default |
|----------|---------|---------|
| `PROTON_DRIVE_CACHE_DIR` | If set, **cache**, **app data**, and **logs** all use this single directory (portable installs, explicit data root). | Unset — OS-specific paths below |
| `PROTON_DRIVE_CREDENTIALS_STORE` | Where to persist the authenticated session: `keychain` (OS secret store) or `pass` ([password-store](https://www.passwordstore.org/)). | `keychain` |
| `PROTON_DRIVE_LOG_LEVEL` | Minimum log level written by the telemetry stack: `DEBUG`, `INFO`, `WARNING`, `ERROR`. | `DEBUG` |

## Where data is stored

Unless `PROTON_DRIVE_CACHE_DIR` is set:

| Purpose | macOS | Windows | Linux / Unix |
|---------|--------|---------|----------------|
| **Cache** (`cache-crypto.sqlite`, `cache-entities.sqlite`) | `~/Library/Caches/proton-drive-cli` | `%LOCALAPPDATA%\proton-drive-cli\Cache` | `$XDG_CACHE_HOME/proton-drive-cli` or `~/.cache/proton-drive-cli` |
| **App data** (`clientUid.json`, `config.json`, `events.json`) | `~/Library/Application Support/proton-drive-cli` | `%LOCALAPPDATA%\proton-drive-cli\Data` | `$XDG_DATA_HOME/proton-drive-cli` or `~/.local/share/proton-drive-cli` |
| **Logs** (`proton-drive.log`) | `~/Library/Logs/proton-drive-cli` | `%LOCALAPPDATA%\proton-drive-cli\Logs` | `$XDG_STATE_HOME/proton-drive-cli` or `~/.local/state/proton-drive-cli` |

**Credentials** are stored according to `PROTON_DRIVE_CREDENTIALS_STORE`:

| Value | Location |
|-------|----------|
| `keychain` (default) | OS secret store under service `ch.proton.drive/drive-sdk-cli` |
| `pass` | GPG-encrypted entry `ch.proton.drive/drive-sdk-cli/auth-session` in [pass](https://www.passwordstore.org/) |
| `unsafe_file` | Plaintext `auth-session.json` in the app data folder (do not use, for testing only) |

To reset local state for troubleshooting, stop the CLI, then remove the relevant directories (or the single override directory).
