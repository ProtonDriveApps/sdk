import { mkdtemp, rm, stat, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';

import { type Revision, ValidationError } from '@protontech/drive-sdk';
import { getMockLogger } from '@protontech/drive-sdk/tests/logger';

import { shouldPreserveTimestamps, TimestampPreserver } from './preserveTimestamps';

describe('shouldPreserveTimestamps', () => {
    it('does not preserve timestamps when the option is not set', () => {
        expect(shouldPreserveTimestamps('')).toBe(false);
    });

    it('preserves timestamps for "timestamps"', () => {
        expect(shouldPreserveTimestamps('timestamps')).toBe(true);
    });

    it.each(['all', 'mode', 'Timestamps', ' timestamps', 'timestamps,mode'])('rejects "%s"', (value) => {
        expect(() => shouldPreserveTimestamps(value)).toThrow(ValidationError);
        expect(() => shouldPreserveTimestamps(value)).toThrow(
            `Unsupported value for --preserve: ${value}. Supported: timestamps`,
        );
    });
});

describe('TimestampPreserver', () => {
    const claimedModificationTime = new Date('2024-03-05T06:07:08.000Z');
    const revisionCreationTime = new Date('2025-01-02T03:04:05.000Z');

    let tempDir: string;
    let logger: ReturnType<typeof getMockLogger>;
    let preserver: TimestampPreserver;

    beforeEach(async () => {
        tempDir = await mkdtemp(path.join(os.tmpdir(), 'preserve-attributes-'));
        logger = getMockLogger();
        preserver = new TimestampPreserver(logger);
    });

    afterEach(async () => {
        await rm(tempDir, { recursive: true, force: true });
    });

    async function createFile(name: string): Promise<string> {
        const filePath = path.join(tempDir, name);
        await writeFile(filePath, 'content');
        return filePath;
    }

    function revision(overrides: Partial<Revision> = {}): Revision {
        return { creationTime: revisionCreationTime, ...overrides } as Revision;
    }

    describe('applyToFile', () => {
        it('sets modification and access time to the claimed modification time', async () => {
            const filePath = await createFile('report.txt');

            await preserver.applyToFile(filePath, revision({ claimedModificationTime }));

            const st = await stat(filePath);
            expect(st.mtime).toEqual(claimedModificationTime);
            expect(st.atime).toEqual(claimedModificationTime);
        });

        it('falls back to the revision creation time without a claimed modification time', async () => {
            const filePath = await createFile('report.txt');

            await preserver.applyToFile(filePath, revision());

            expect((await stat(filePath)).mtime).toEqual(revisionCreationTime);
        });

        it('leaves the file untouched when the claimed modification time is invalid', async () => {
            const filePath = await createFile('report.txt');
            const mtimeBefore = (await stat(filePath)).mtime;

            await preserver.applyToFile(filePath, revision({ claimedModificationTime: new Date(NaN) }));

            expect((await stat(filePath)).mtime).toEqual(mtimeBefore);
        });

        it('logs a warning without the local path instead of throwing when the file is missing', async () => {
            const missingPath = path.join(tempDir, 'missing.txt');

            await expect(
                preserver.applyToFile(missingPath, revision({ claimedModificationTime })),
            ).resolves.toBeUndefined();

            expect(logger.warn).toHaveBeenCalledWith('Failed to preserve timestamps: ENOENT');
        });
    });
});
