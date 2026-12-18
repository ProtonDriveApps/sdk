import { ValidationError } from '@protontech/drive-sdk';

import { assertSignedOut, authenticateLink } from './urlAccessSession';

describe('assertSignedOut', () => {
    it('refuses to run while an account is signed in', () => {
        expect(() => assertSignedOut({ isLoggedIn: () => true })).toThrow('auth logout');
    });

    it('accepts a signed-out session', () => {
        expect(() => assertSignedOut({ isLoggedIn: () => false })).not.toThrow();
    });
});

describe('authenticateLink', () => {
    const url = 'https://drive.proton.me/urls/T#p';

    it('returns the URL access client', async () => {
        const client = {};
        const paths = { authPublicLinkSession: jest.fn().mockResolvedValue(client) };

        await expect(authenticateLink(paths as any, url, 'custom')).resolves.toBe(client);
        expect(paths.authPublicLinkSession).toHaveBeenCalledWith(url, 'custom');
    });

    it('explains a rejected link password', async () => {
        const paths = {
            authPublicLinkSession: jest.fn().mockRejectedValue(new ValidationError('Invalid SRP parameter', 2026)),
        };

        const error = await authenticateLink(paths as any, url, 'wrong').catch((e: unknown) => e);

        expect(error).toBeInstanceOf(ValidationError);
        expect((error as Error).message).toContain('The link password was rejected');
        expect((error as Error).message).toContain('Invalid SRP parameter');
    });

    it('passes other sign-in errors through unchanged', async () => {
        const original = new ValidationError('Custom password is required');
        const paths = { authPublicLinkSession: jest.fn().mockRejectedValue(original) };

        await expect(authenticateLink(paths as any, url, '')).rejects.toBe(original);
    });
});
