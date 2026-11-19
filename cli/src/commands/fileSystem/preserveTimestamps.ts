import { utimes } from 'node:fs/promises';

import { type Logger, type Revision, ValidationError } from '@protontech/drive-sdk';

import type { Options } from '../../cli';

const PRESERVE_TIMESTAMPS = 'timestamps';

export const PRESERVE_OPTION: Options[string] = {
    type: 'string',
    default: '',
    allowedValues: [PRESERVE_TIMESTAMPS],
    help: 'Restore the modification time stored in Proton Drive on downloaded files.',
};

export function shouldPreserveTimestamps(preserveOptionValue: string): boolean {
    if (preserveOptionValue === '') {
        return false;
    }
    if (preserveOptionValue === PRESERVE_TIMESTAMPS) {
        return true;
    }
    throw new ValidationError(
        `Unsupported value for --preserve: ${preserveOptionValue}. Supported: ${PRESERVE_TIMESTAMPS}`,
    );
}

/**
 * Restores modification times of downloaded files on the local file system.
 * Folders are not restored, as Proton clients do not store their modification time.
 *
 * Access time is set to the modification time, as Proton Drive does not store
 * access times. Failing to set a timestamp is logged and does not fail the
 * download, since the content itself was transferred and verified.
 */
export class TimestampPreserver {
    constructor(private readonly logger: Logger) {}

    /**
     * Revisions without a claimed modification time fall back to the time the
     * revision was created on the server, which is when the content last changed.
     */
    async applyToFile(localPath: string, revision: Revision): Promise<void> {
        await this.setModificationTime(localPath, revision.claimedModificationTime ?? revision.creationTime);
    }

    private async setModificationTime(localPath: string, modificationTime: Date): Promise<void> {
        if (Number.isNaN(modificationTime.getTime())) {
            return;
        }
        try {
            await utimes(localPath, modificationTime, modificationTime);
        } catch (error: unknown) {
            this.logger.warn(`Failed to preserve timestamps: ${describeFileSystemError(error)}`);
        }
    }
}

/** Avoids logging the local path included in Node file system error messages. */
function describeFileSystemError(error: unknown): string {
    if (typeof error === 'object' && error !== null && 'code' in error) {
        return String((error as NodeJS.ErrnoException).code);
    }
    return error instanceof Error ? error.name : 'unknown error';
}
