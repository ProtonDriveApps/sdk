import { ValidationError } from '@protontech/drive-sdk';

import type { Paths } from '../../cli';
import { PASSWORD_ENV } from './urlAccessSecrets';

/**
 * Code the `drive/urls/{token}/auth` endpoint returns (HTTP 422, "Invalid SRP
 * parameter") when the link password check fails. WebClients' public-link
 * session treats it the same way (`ERROR_CODE_INVALID_SRP_PARAMS`).
 */
const LINK_PASSWORD_REJECTED_CODE = 2026;

/**
 * Signed in, the SDK would act as the account (signing uploads with its
 * address key) instead of anonymously. A machine using URL access should hold
 * only the link, never account credentials.
 */
export function assertSignedOut(auth: { isLoggedIn(): boolean }): void {
    if (auth.isLoggedIn()) {
        throw new ValidationError(
            'url-access commands run only while no account is signed in, so access stays anonymous. Sign out with "auth logout" first.',
        );
    }
}

export async function authenticateLink(paths: Pick<Paths, 'authPublicLinkSession'>, url: string, password: string) {
    try {
        return await paths.authPublicLinkSession(url, password);
    } catch (error: unknown) {
        if (error instanceof ValidationError && error.code === LINK_PASSWORD_REJECTED_CODE) {
            throw new ValidationError(
                `The link password was rejected (server: ${error.message}). Check ${PASSWORD_ENV} or the secrets file, and the part of the link after #.`,
                error.code,
                { cause: error },
            );
        }
        throw error;
    }
}
