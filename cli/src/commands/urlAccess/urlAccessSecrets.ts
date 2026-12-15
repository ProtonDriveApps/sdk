import { readFile, stat } from 'node:fs/promises';

import { ValidationError } from '@protontech/drive-sdk';

import type { Options } from '../../cli';

export const URL_ENV = 'PROTON_DRIVE_URL';
export const PASSWORD_ENV = 'PROTON_DRIVE_URL_PASSWORD';

export const SECRETS_FILE_OPTION: Options[string] = {
    type: 'string',
    short: 's',
    default: '',
    help: 'File with the link on the first line and the custom password on the second. Must be chmod 600.',
};

export type UrlAccessSecrets = {
    url: string;
    password: string;
};

export type ReadUrlAccessSecretsOptions = {
    /** Path to a file with the URL on the first line and the custom password on the second. */
    secretsFile?: string;
    env?: Record<string, string | undefined>;
    /** Whether prompting on the terminal is allowed (false for `--json`). */
    interactive: boolean;
    isTTY?: boolean;
    platform?: NodeJS.Platform;
    prompt?: (message: string) => Promise<string>;
};

/**
 * Reads the URL access link and its custom password.
 *
 * Both are secrets: the part of the URL after `#` is the generated half of
 * the link password. They are therefore never accepted as command-line
 * arguments, which leak through `ps` and shell history.
 *
 * Order: `--secrets-file`, then environment variables, then a hidden prompt
 * when running interactively on a terminal.
 */
export async function readUrlAccessSecrets(options: ReadUrlAccessSecretsOptions): Promise<UrlAccessSecrets> {
    const env = options.env ?? process.env;
    const canPrompt = options.interactive && (options.isTTY ?? Boolean(process.stdin.isTTY)) && !!options.prompt;

    let url: string | undefined;
    let password: string | undefined;

    if (options.secretsFile) {
        ({ url, password } = await readSecretsFile(options.secretsFile, options.platform ?? process.platform));
    } else {
        url = env[URL_ENV]?.trim() || undefined;
        password = env[PASSWORD_ENV];
    }

    if (!url) {
        if (!canPrompt) {
            throw new ValidationError(
                `No URL access link given. Set ${URL_ENV} (and ${PASSWORD_ENV} if the link has a custom password), or pass --secrets-file.`,
            );
        }
        url = (await options.prompt!('URL access link (input hidden): ')).trim();
    }

    if (password === undefined && canPrompt) {
        password = await options.prompt!('Custom password (input hidden, empty if none): ');
    }

    validateUrl(url);

    return { url, password: password ?? '' };
}

async function readSecretsFile(
    filePath: string,
    platform: NodeJS.Platform,
): Promise<{ url: string | undefined; password: string | undefined }> {
    let mode: number;
    try {
        mode = (await stat(filePath)).mode;
    } catch {
        throw new ValidationError(`Cannot read secrets file: ${filePath}`);
    }

    // POSIX permission bits are not meaningful on Windows.
    if (platform !== 'win32' && (mode & 0o077) !== 0) {
        throw new ValidationError(
            `Secrets file ${filePath} must not be accessible by group or others. Run: chmod 600 ${filePath}`,
        );
    }

    const lines = (await readFile(filePath, 'utf8')).split(/\r?\n/);
    return {
        url: lines[0]?.trim() || undefined,
        // The password is taken verbatim: only the line ending is stripped.
        password: lines.length > 1 ? lines[1] : undefined,
    };
}

function validateUrl(url: string): void {
    let parsed: URL;
    try {
        parsed = new URL(url);
    } catch {
        throw new ValidationError('The URL access link is not a valid URL');
    }

    const token = parsed.pathname.split('/').pop();
    if (parsed.protocol !== 'https:' || !parsed.pathname.includes('/urls/') || !token || parsed.hash.length < 2) {
        // Do not echo the URL: it contains the generated part of the password.
        throw new ValidationError(
            'The URL access link must look like https://drive.proton.me/urls/<token>#<password>, including the part after #',
        );
    }
}
