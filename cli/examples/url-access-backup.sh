#!/usr/bin/env bash
#
# Encrypted backup to a Proton Drive folder shared by URL access (editor link).
#
# Archives the given paths, encrypts the archive with age to a PUBLIC key, and
# uploads it with `proton-drive url-access upload`. The machine never holds a
# Proton account, and it cannot decrypt its own backups: only the holder of the
# age private key can.
#
# Usage:
#   url-access-backup.sh PATH...
#
# Environment:
#   AGE_RECIPIENT         age public key (age1...), or
#   AGE_RECIPIENTS_FILE   file with age public keys, one per line
#   PROTON_DRIVE_URL, PROTON_DRIVE_URL_PASSWORD
#                         the link and its custom password, or
#   SECRETS_FILE          file with the link and password (chmod 600)
#   REMOTE_PATH           folder inside the shared folder (default: /<short hostname>)
#   PROTON_DRIVE_BIN      CLI to run (default: proton-drive)
#   PROTON_DRIVE_CREDENTIALS_STORE
#                         default here: unsafe_file (see below)
#
# Exits non-zero on any failure, so cron or launchd can alert on it.

set -euo pipefail
umask 077

# The CLI's default session store is the OS secret store (libsecret on Linux),
# which headless servers usually lack, and the CLI fails at startup without it.
# `unsafe_file` keeps an account session in a plaintext file, but this job
# never signs in, so no session is ever written. Uploads stay anonymous either way.
export PROTON_DRIVE_CREDENTIALS_STORE="${PROTON_DRIVE_CREDENTIALS_STORE:-unsafe_file}"

if [[ $# -eq 0 ]]; then
    echo "usage: $0 PATH..." >&2
    exit 2
fi

if [[ -n "${AGE_RECIPIENTS_FILE:-}" ]]; then
    age_args=(-R "$AGE_RECIPIENTS_FILE")
elif [[ -n "${AGE_RECIPIENT:-}" ]]; then
    age_args=(-r "$AGE_RECIPIENT")
else
    echo "Set AGE_RECIPIENT or AGE_RECIPIENTS_FILE" >&2
    exit 2
fi

cli="${PROTON_DRIVE_BIN:-proton-drive}"
host="$(hostname -s)"
remote_path="${REMOTE_PATH:-/$host}"
name="$host-$(date -u +%Y%m%dT%H%M%SZ).tar.gz.age"

work_dir="$(mktemp -d)"
trap 'rm -rf -- "$work_dir"' EXIT

# pipefail makes a tar error fail the backup even though age succeeds.
tar -czf - "$@" | age "${age_args[@]}" -o "$work_dir/$name"

upload_args=(url-access upload --json --remote-path "$remote_path")
if [[ -n "${SECRETS_FILE:-}" ]]; then
    upload_args+=(--secrets-file "$SECRETS_FILE")
fi

# --json never prompts, so an unattended run fails instead of hanging.
"$cli" "${upload_args[@]}" "$work_dir/$name"

echo "Uploaded $name to $remote_path"
