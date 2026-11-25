import ky from 'ky';

import { AccountApi, AccountApiError, AddressNotFoundError } from './accountApi';
import type { ApiClient } from './apiClient';

function createAccountApi(status: number, body: string, contentType = 'application/json'): AccountApi {
    const request = ky.create({
        retry: 0,
        fetch: () => Promise.resolve(new Response(body, { status, headers: { 'content-type': contentType } })),
    });
    const apiClient = {
        baseUrlWithProtocol: 'https://account.example.com/api',
        unauthenticatedRequest: request,
        authenticatedRequest: request,
    } as unknown as ApiClient;
    return new AccountApi(apiClient);
}

describe('AccountApi errors', () => {
    it.each([33_102, 33_103])('raise AddressNotFoundError for API code %d', async (code) => {
        const api = createAccountApi(422, JSON.stringify({ Code: code, Error: 'Address missing' }));

        const error = await api.sessionForksInit().catch((e: unknown) => e);

        expect(error).toBeInstanceOf(AddressNotFoundError);
        expect(error).toMatchObject({ httpCode: 422, code, debug: { Code: code, Error: 'Address missing' } });
    });

    it('keep the API code and payload of other errors', async () => {
        const api = createAccountApi(422, JSON.stringify({ Code: 2001, Error: 'Invalid input' }));

        const error = await api.sessionForksInit().catch((e: unknown) => e);

        expect(error).toBeInstanceOf(AccountApiError);
        expect(error).not.toBeInstanceOf(AddressNotFoundError);
        expect(error).toMatchObject({ httpCode: 422, code: 2001, debug: { Code: 2001, Error: 'Invalid input' } });
    });

    it('use code 0 when the error body is not JSON', async () => {
        const api = createAccountApi(502, 'Bad gateway', 'text/plain');

        const error = await api.sessionForksInit().catch((e: unknown) => e);

        expect(error).toBeInstanceOf(AccountApiError);
        expect(error).toMatchObject({ httpCode: 502, code: 0, debug: undefined });
    });
});
