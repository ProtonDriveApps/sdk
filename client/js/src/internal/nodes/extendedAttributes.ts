import { c } from 'ttag';

import { ValidationError } from '../../errors';
import { Logger } from '../../interface';

interface FolderExtendedAttributesSchema {
    Common?: {
        ModificationTime?: string;
    };
}

interface FileExtendedAttributesSchema {
    Common?: {
        ModificationTime?: string;
        Size?: number;
        BlockSizes?: number[];
        Digests?: {
            SHA1: string;
        };
    };
    Location?: {
        Latitude?: number;
        Longitude?: number;
    };
    Camera?: {
        CaptureTime?: string;
        Device?: string;
        Orientation?: number;
        SubjectCoordinates?: {
            Top?: number;
            Left?: number;
            Bottom?: number;
            Right?: number;
        };
    };
    Media?: {
        Width?: number;
        Height?: number;
        Duration?: number;
    };
}

export interface FolderExtendedAttributes {
    claimedModificationTime?: Date;
}

export interface FileExtendedAttributesParsed {
    claimedSize?: number;
    claimedModificationTime?: Date;
    claimedDigests?: {
        sha1?: string;
    };
    claimedAdditionalMetadata?: object;
    claimedBlockSizes?: number[];
}

/**
 * ISO 8601 date and time with seconds, an optional fraction of up to seven
 * digits, and a `Z` or `±hh:mm` UTC offset, for example
 * `2026-10-21T09:55:00+08:00`. Same format as accepted by the other SDKs.
 */
const ISO_8601_WITH_UTC_OFFSET =
    /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.\d{1,7})?(?:Z|[+-](\d{2}):(\d{2}))$/;

/** Largest UTC offset accepted by the other SDKs (C# `DateTimeOffset`), in minutes. */
const MAX_UTC_OFFSET_MINUTES = 14 * 60;

/**
 * Validates the modification time provided by the client.
 *
 * `Date` cannot hold a UTC offset, so it is always accepted and stored in UTC.
 * A string is stored as is to keep its offset, so it must be in the ISO 8601
 * format with a UTC offset.
 *
 * @throws {@link ValidationError} If the string is not a valid ISO 8601 date and time with a UTC offset.
 */
export function validateModificationTime(modificationTime?: Date | string): void {
    if (typeof modificationTime !== 'string') {
        return;
    }
    if (!isValidIso8601WithUtcOffset(modificationTime)) {
        throw new ValidationError(
            c('Error').t`Modification time must be an ISO 8601 date and time with seconds and a UTC offset`,
        );
    }
}

/**
 * Checks each component directly instead of relying on `Date.parse`, which
 * is engine-specific for this format and rolls over impossible dates.
 */
function isValidIso8601WithUtcOffset(value: string): boolean {
    const match = ISO_8601_WITH_UTC_OFFSET.exec(value);
    if (!match) {
        return false;
    }
    const [year, month, day, hour, minute, second, offsetHours = 0, offsetMinutes = 0] = match
        .slice(1)
        .map((component) => Number(component ?? 0));

    const date = new Date(0);
    date.setUTCFullYear(year, month - 1, day);
    const isDateValid =
        year >= 1 && date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
    const isTimeValid = hour <= 23 && minute <= 59 && second <= 59;
    const isOffsetValid = offsetMinutes <= 59 && offsetHours * 60 + offsetMinutes <= MAX_UTC_OFFSET_MINUTES;

    return isDateValid && isTimeValid && isOffsetValid;
}

/**
 * Converts the modification time to `Date`, for places where only the point
 * in time matters and the UTC offset can be dropped.
 */
export function modificationTimeToDate(modificationTime?: Date | string): Date | undefined {
    return typeof modificationTime === 'string' ? new Date(modificationTime) : modificationTime;
}

export function generateFolderExtendedAttributes(claimedModificationTime?: Date | string): string | undefined {
    if (claimedModificationTime === undefined) {
        return undefined;
    }
    return JSON.stringify({
        Common: {
            ModificationTime: modificationTimeToString(claimedModificationTime),
        },
    });
}

function modificationTimeToString(modificationTime: Date | string): string | undefined {
    if (typeof modificationTime === 'string') {
        validateModificationTime(modificationTime);
        return modificationTime;
    }
    const isDateValid = !Number.isNaN(modificationTime.getTime());
    return isDateValid ? modificationTime.toISOString() : undefined;
}

export function parseFolderExtendedAttributes(logger: Logger, extendedAttributes?: string): FolderExtendedAttributes {
    if (!extendedAttributes) {
        return {};
    }

    try {
        const parsed = JSON.parse(extendedAttributes) as FolderExtendedAttributesSchema;
        return {
            claimedModificationTime: parseModificationTime(logger, parsed),
        };
    } catch (error: unknown) {
        logger.error(`Failed to parse extended attributes`, error);
        return {};
    }
}

export function generateFileExtendedAttributes(
    common: {
        modificationTime?: Date | string;
        size: number;
        blockSizes: number[];
        digests: {
            sha1: string;
        };
    },
    additionalMetadata?: object,
): string {
    if (additionalMetadata && 'Common' in additionalMetadata) {
        throw new Error('Common attributes are not allowed in additional metadata');
    }

    const commonAttributes: FileExtendedAttributesSchema['Common'] = {};
    if (common.modificationTime) {
        commonAttributes.ModificationTime = modificationTimeToString(common.modificationTime);
    }
    commonAttributes.Size = common.size;
    commonAttributes.BlockSizes = common.blockSizes;
    commonAttributes.Digests = {
        SHA1: common.digests.sha1,
    };
    return JSON.stringify({
        ...(Object.keys(commonAttributes).length ? { Common: commonAttributes } : {}),
        ...(additionalMetadata ? { ...additionalMetadata } : {}),
    });
}

export function parseFileExtendedAttributes(
    logger: Logger,
    creationTime: Date,
    extendedAttributes?: string,
): FileExtendedAttributesParsed {
    if (!extendedAttributes) {
        return {};
    }

    try {
        const parsed = JSON.parse(extendedAttributes) as FolderExtendedAttributesSchema;

        const claimedAdditionalMetadata = { ...parsed };
        delete claimedAdditionalMetadata.Common;

        return {
            claimedSize: parseSize(logger, parsed),
            claimedModificationTime: parseModificationTime(logger, parsed),
            claimedDigests: parseDigests(logger, parsed),
            claimedAdditionalMetadata: Object.keys(claimedAdditionalMetadata).length
                ? claimedAdditionalMetadata
                : undefined,
            claimedBlockSizes: parseBlockSizes(logger, creationTime, parsed),
        };
    } catch (error: unknown) {
        logger.error(`Failed to parse extended attributes`, error);
        return {};
    }
}

function parseSize(logger: Logger, xattr?: FileExtendedAttributesSchema): number | undefined {
    const size = xattr?.Common?.Size;
    if (size === undefined) {
        return undefined;
    }
    if (typeof size !== 'number') {
        logger.warn(`XAttr file size "${size}" is not valid`);
        return undefined;
    }
    return size;
}

function parseModificationTime(
    logger: Logger,
    xattr?: FolderExtendedAttributesSchema | FolderExtendedAttributesSchema,
): Date | undefined {
    const modificationTime = xattr?.Common?.ModificationTime;
    if (modificationTime === undefined) {
        return undefined;
    }
    const modificationDate = new Date(modificationTime);
    // This is the best way to check if date is "Invalid Date". :shrug:
    if (JSON.stringify(modificationDate) === 'null') {
        logger.warn(`XAttr modification time "${modificationTime}" is not valid`);
        return undefined;
    }
    return modificationDate;
}

function parseDigests(logger: Logger, xattr?: FileExtendedAttributesSchema): { sha1: string } | undefined {
    const digests = xattr?.Common?.Digests;
    if (digests === undefined || digests.SHA1 === undefined) {
        return undefined;
    }

    const sha1 = digests.SHA1;
    if (typeof sha1 !== 'string') {
        logger.warn(`XAttr digest SHA1 "${sha1}" is not valid`);
        return undefined;
    }

    return {
        sha1,
    };
}

function parseBlockSizes(
    logger: Logger,
    creationTime: Date,
    xattr?: FileExtendedAttributesSchema,
): number[] | undefined {
    const blockSizes = xattr?.Common?.BlockSizes;
    if (blockSizes === undefined) {
        return undefined;
    }
    if (!Array.isArray(blockSizes)) {
        logger.warn(`XAttr block sizes "${JSON.stringify(blockSizes)}" is not valid`);
        return undefined;
    }
    if (blockSizes.some((size) => typeof size !== 'number' || size <= 0)) {
        logger.warn(`XAttr block sizes "${JSON.stringify(blockSizes)}" is not valid`);
        return undefined;
    }
    if (blockSizes.length === 0) {
        return undefined;
    }
    // Before 2025, there was a bug on the Windows client that didn't sort
    // the block sizes in correct order. Because the sizes were all the same
    // except the last one, which was always smaller, the block sizes must be
    // sorted in descending order.
    if (creationTime < new Date('2025-01-01')) {
        return blockSizes.sort((a, b) => b - a);
    }
    return blockSizes;
}
