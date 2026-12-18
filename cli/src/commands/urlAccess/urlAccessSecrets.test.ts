import { chmod, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';

import { ValidationError } from '@protontech/drive-sdk';

import { PASSWORD_ENV, readUrlAccessSecrets, URL_ENV } from './urlAccessSecrets';

const URL = 'https://drive.proton.me/urls/ABCDEFGHIJ#generatedPw12';

describe('readUrlAccessSecrets', () => {
    let dir: string;

    beforeEach(async () => {
        dir = await mkdtemp(path.join(tmpdir(), 'url-access-secrets-'));
    });

    afterEach(async () => {
        await rm(dir, { recursive: true, force: true });
    });

    async function writeSecrets(content: string, mode: number) {
        const file = path.join(dir, 'secrets');
        await writeFile(file, content);
        await chmod(file, mode);
        return file;
    }

    describe('environment variables', () => {
        it('reads the link and password', async () => {
            const result = await readUrlAccessSecrets({
                env: { [URL_ENV]: URL, [PASSWORD_ENV]: 'custom pw' },
                interactive: false,
            });
            expect(result).toEqual({ url: URL, password: 'custom pw' });
        });

        it('uses an empty password when none is set and prompting is not possible', async () => {
            const prompt = jest.fn();
            const result = await readUrlAccessSecrets({ env: { [URL_ENV]: URL }, interactive: false, prompt });
            expect(result).toEqual({ url: URL, password: '' });
            expect(prompt).not.toHaveBeenCalled();
        });

        it('prompts only for the password when the link is set and running on a terminal', async () => {
            const prompt = jest.fn().mockResolvedValue('typed pw');
            const result = await readUrlAccessSecrets({
                env: { [URL_ENV]: URL },
                interactive: true,
                isTTY: true,
                prompt,
            });
            expect(result).toEqual({ url: URL, password: 'typed pw' });
            expect(prompt).toHaveBeenCalledTimes(1);
        });
    });

    describe('missing link', () => {
        it('fails without prompting when not interactive', async () => {
            const prompt = jest.fn();
            await expect(readUrlAccessSecrets({ env: {}, interactive: false, prompt })).rejects.toThrow(URL_ENV);
            expect(prompt).not.toHaveBeenCalled();
        });

        it('fails without prompting when stdin is not a terminal', async () => {
            const prompt = jest.fn();
            await expect(readUrlAccessSecrets({ env: {}, interactive: true, isTTY: false, prompt })).rejects.toThrow(
                ValidationError,
            );
            expect(prompt).not.toHaveBeenCalled();
        });

        it('prompts for both on a terminal', async () => {
            const prompt = jest.fn().mockResolvedValueOnce(` ${URL} `).mockResolvedValueOnce('typed pw');
            const result = await readUrlAccessSecrets({ env: {}, interactive: true, isTTY: true, prompt });
            expect(result).toEqual({ url: URL, password: 'typed pw' });
            expect(prompt).toHaveBeenCalledTimes(2);
        });
    });

    describe('secrets file', () => {
        it('reads the link and the password verbatim, stripping only the line ending', async () => {
            const file = await writeSecrets(`${URL}\r\n  pw with spaces \r\n`, 0o600);
            const result = await readUrlAccessSecrets({ secretsFile: file, interactive: false, platform: 'darwin' });
            expect(result).toEqual({ url: URL, password: '  pw with spaces ' });
        });

        it('allows a file with only the link', async () => {
            const file = await writeSecrets(URL, 0o600);
            const result = await readUrlAccessSecrets({ secretsFile: file, interactive: false, platform: 'linux' });
            expect(result).toEqual({ url: URL, password: '' });
        });

        it('takes precedence over environment variables', async () => {
            const file = await writeSecrets(`${URL}\nfile pw\n`, 0o600);
            const result = await readUrlAccessSecrets({
                secretsFile: file,
                env: { [URL_ENV]: 'https://drive.proton.me/urls/OTHER#other', [PASSWORD_ENV]: 'env pw' },
                interactive: false,
                platform: 'darwin',
            });
            expect(result).toEqual({ url: URL, password: 'file pw' });
        });

        it('rejects a file readable by group or others', async () => {
            const file = await writeSecrets(`${URL}\npw\n`, 0o640);
            await expect(
                readUrlAccessSecrets({ secretsFile: file, interactive: false, platform: 'darwin' }),
            ).rejects.toThrow('chmod 600');
        });

        it('does not check POSIX permissions on Windows', async () => {
            const file = await writeSecrets(`${URL}\npw\n`, 0o644);
            const result = await readUrlAccessSecrets({ secretsFile: file, interactive: false, platform: 'win32' });
            expect(result.url).toBe(URL);
        });

        it('fails clearly when the file is missing', async () => {
            await expect(
                readUrlAccessSecrets({ secretsFile: path.join(dir, 'missing'), interactive: false }),
            ).rejects.toThrow('Cannot read secrets file');
        });
    });

    describe('link validation', () => {
        it.each([
            ['without the part after #', 'https://drive.proton.me/urls/ABCDEFGHIJ'],
            ['with an empty part after #', 'https://drive.proton.me/urls/ABCDEFGHIJ#'],
            ['over plain HTTP', 'http://drive.proton.me/urls/ABCDEFGHIJ#generatedPw12'],
            ['that is not a URL access link', 'https://drive.proton.me/folder/ABCDEFGHIJ#generatedPw12'],
        ])('rejects a link %s without echoing it', async (_label, url) => {
            const error = await readUrlAccessSecrets({ env: { [URL_ENV]: url }, interactive: false }).catch(
                (e: unknown) => e,
            );
            expect(error).toBeInstanceOf(ValidationError);
            expect((error as Error).message).not.toContain('ABCDEFGHIJ');
            expect((error as Error).message).not.toContain('generatedPw12');
        });

        it('rejects text that is not a URL', async () => {
            await expect(readUrlAccessSecrets({ env: { [URL_ENV]: 'not a url' }, interactive: false })).rejects.toThrow(
                'not a valid URL',
            );
        });
    });
});
