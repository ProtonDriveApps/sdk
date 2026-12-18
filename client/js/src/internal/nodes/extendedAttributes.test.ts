import { getMockLogger } from '../../tests/logger';
import {
    FileExtendedAttributesParsed,
    FolderExtendedAttributes,
    generateFileExtendedAttributes,
    generateFolderExtendedAttributes,
    modificationTimeToDate,
    parseFileExtendedAttributes,
    parseFolderExtendedAttributes,
    validateModificationTime,
} from './extendedAttributes';

describe('extended attrbiutes', () => {
    describe('validateModificationTime', () => {
        const validCases = [
            undefined,
            new Date(1234567890000),
            '2026-10-21T09:55:00Z',
            '2026-10-21T09:55:00+08:00',
            '2026-10-21T09:55:00-05:30',
            '2026-10-21T09:55:00.1Z',
            '2026-10-21T09:55:00.1234567+08:00',
            '2024-02-29T23:59:59Z',
            '0001-01-01T00:00:00Z',
            '2026-10-21T09:55:00+14:00',
            '2026-10-21T09:55:00-14:00',
        ];
        validCases.forEach((input) => {
            it(`should accept ${input}`, () => {
                expect(() => validateModificationTime(input)).not.toThrow();
            });
        });

        const invalidCases = [
            '',
            '2026-10-21T09:55+08:00',
            '2026-10-21T09:55:00+0800',
            '2026-10-21T09:55:00+8:00',
            '2026-10-21T09:55:00+08',
            '2026-10-21T09:55:00.+08:00',
            '2026-10-21T09:55:00.12345678Z',
            '2026-10-21T09:55:00',
            '2026-10-21T09:55:00z',
            '2026-10-21 09:55:00Z',
            '2026-10-21T09:55:00Z\n',
            '2026-13-21T09:55:00Z',
            '2026-00-21T09:55:00Z',
            '2026-10-00T09:55:00Z',
            '2026-02-31T00:00:00Z',
            '2025-02-29T00:00:00Z',
            '0000-01-01T00:00:00Z',
            '2026-10-21T24:00:00Z',
            '2026-10-21T09:60:00Z',
            '2026-10-21T09:55:60Z',
            '2026-10-21T09:55:00+14:01',
            '2026-10-21T09:55:00+25:00',
            '2026-10-21T09:55:00+08:60',
        ];
        invalidCases.forEach((input) => {
            it(`should reject ${JSON.stringify(input)}`, () => {
                expect(() => validateModificationTime(input)).toThrow(
                    'Modification time must be an ISO 8601 date and time with seconds and a UTC offset',
                );
            });
        });

        it('should reject invalid string when generating attributes', () => {
            expect(() => generateFolderExtendedAttributes('2026-10-21T09:55:00')).toThrow();
            expect(() => generateFolderExtendedAttributes('')).toThrow();
        });
    });

    describe('modificationTimeToDate', () => {
        it('should keep Date as is', () => {
            const date = new Date(1234567890000);
            expect(modificationTimeToDate(date)).toBe(date);
        });

        it('should convert ISO string with offset to the same point in time', () => {
            expect(modificationTimeToDate('2009-02-14T07:31:30+08:00')).toEqual(new Date(1234567890000));
        });

        it('should keep undefined', () => {
            expect(modificationTimeToDate(undefined)).toBeUndefined();
        });
    });

    describe('should generate folder attributes', () => {
        const testCases: [Date | string | undefined, string | undefined][] = [
            [undefined, undefined],
            [new Date(1234567890000), '{"Common":{"ModificationTime":"2009-02-13T23:31:30.000Z"}}'],
            ['2009-02-14T07:31:30+08:00', '{"Common":{"ModificationTime":"2009-02-14T07:31:30+08:00"}}'],
            ['2009-02-13T23:31:30.1234567Z', '{"Common":{"ModificationTime":"2009-02-13T23:31:30.1234567Z"}}'],
        ];
        testCases.forEach(([input, expectedAttributes]) => {
            it(`should generate ${input}`, () => {
                const output = generateFolderExtendedAttributes(input);
                expect(output).toBe(expectedAttributes);
            });
        });
    });

    describe('should parse folder attributes', () => {
        const testCases: [string, FolderExtendedAttributes][] = [
            ['', {}],
            ['{}', {}],
            ['a', {}],
            [
                '{"Common": {"ModificationTime": "2009-02-13T23:31:30+0000"}}',
                {
                    claimedModificationTime: new Date(1234567890000),
                },
            ],
            ['{"Common": {"ModificationTime": "aa"}}', {}],
            [
                '{"Common": {"ModificationTime": "2009-02-13T23:31:30+0000", "Size": 123}}',
                {
                    claimedModificationTime: new Date(1234567890000),
                },
            ],
            ['{"Common": {"Whatever": 123}}', {}],
        ];
        testCases.forEach(([input, expectedAttributes]) => {
            it(`should parse ${input}`, () => {
                const output = parseFolderExtendedAttributes(getMockLogger(), input);
                expect(output).toMatchObject(expectedAttributes);
            });
        });
    });

    describe('should generate file attributes without additional metadata', () => {
        const testCases: [any, string | undefined][] = [
            [
                { size: 0, blockSizes: [], digests: { sha1: 'abcdef' } },
                '{"Common":{"Size":0,"BlockSizes":[],"Digests":{"SHA1":"abcdef"}}}',
            ],
            [
                { size: 1234, blockSizes: [1200, 34], digests: { sha1: 'gedcba' } },
                '{"Common":{"Size":1234,"BlockSizes":[1200,34],"Digests":{"SHA1":"gedcba"}}}',
            ],
            [
                {
                    modificationTime: new Date(1234567890000),
                    size: 1234,
                    blockSizes: [4, 4, 4, 2],
                    digests: { sha1: 'abcdef' },
                },
                '{"Common":{"ModificationTime":"2009-02-13T23:31:30.000Z","Size":1234,"BlockSizes":[4,4,4,2],"Digests":{"SHA1":"abcdef"}}}',
            ],
            [
                {
                    modificationTime: '2009-02-13T18:31:30.000-05:00',
                    size: 1234,
                    blockSizes: [4, 4, 4, 2],
                    digests: { sha1: 'abcdef' },
                },
                '{"Common":{"ModificationTime":"2009-02-13T18:31:30.000-05:00","Size":1234,"BlockSizes":[4,4,4,2],"Digests":{"SHA1":"abcdef"}}}',
            ],
        ];
        testCases.forEach(([input, expectedAttributes]) => {
            it(`should generate ${JSON.stringify(input)}`, () => {
                const output = generateFileExtendedAttributes(input);
                expect(output).toBe(expectedAttributes);
            });
        });
    });

    describe('should generate file attributes with additional metadata', () => {
        const input = {
            size: 1234,
            blockSizes: [1200, 34],
            digests: { sha1: 'abcdef' },
        };

        it(`should generate ${JSON.stringify(input)}`, () => {
            const output = generateFileExtendedAttributes(input, { Media: { Width: 100, Height: 100 } });
            expect(output).toBe(
                '{"Common":{"Size":1234,"BlockSizes":[1200,34],"Digests":{"SHA1":"abcdef"}},"Media":{"Width":100,"Height":100}}',
            );
        });
    });

    describe('should throw an error if additional metadata contains common attributes', () => {
        it('should throw an error', () => {
            expect(() =>
                generateFileExtendedAttributes(
                    { size: 123, blockSizes: [], digests: { sha1: 'abcdef' } },
                    { Common: { Hello: 'World' } },
                ),
            ).toThrow('Common attributes are not allowed in additional metadata');
        });
    });

    describe('should parses file attributes', () => {
        const testCases: [Date, string, FileExtendedAttributesParsed][] = [
            [new Date('2025-01-01'), '', {}],
            [new Date('2025-01-01'), '{}', {}],
            [new Date('2025-01-01'), 'a', {}],
            [
                new Date('2025-01-01'),
                '{"Common": {"ModificationTime": "2009-02-13T23:31:30+0000"}}',
                {
                    claimedModificationTime: new Date(1234567890000),
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"Size": 123}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: 123,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"ModificationTime": "2009-02-13T23:31:30+0000", "Size": 123, "BlockSizes": [123]}}',
                {
                    claimedModificationTime: new Date(1234567890000),
                    claimedSize: 123,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: [123],
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"ModificationTime": "aa", "Size": 123}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: 123,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"ModificationTime": "2009-02-13T23:31:30+0000", "Size": "aaa"}}',
                {
                    claimedModificationTime: new Date(1234567890000),
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"Digests": {}}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"Digests": {"SHA1": null}}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"Digests": {"SHA1": "abcdef"}}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: { sha1: 'abcdef' },
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {}, "Media": {}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: {
                        Media: {},
                    },
                    claimedBlockSizes: undefined,
                },
            ],
            [
                new Date('2025-01-01'),
                '{"Common": {"BlockSizes": [1024, 1024, 1024, 1024, 123]}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: [1024, 1024, 1024, 1024, 123],
                },
            ],
            [
                // Starting from 2025-01-01, block sizes are passed as is.
                new Date('2025-01-01'),
                '{"Common": {"BlockSizes": [1024, 1024, 123, 1024, 1024]}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: [1024, 1024, 123, 1024, 1024],
                },
            ],
            [
                // Before 2025-01-01, block sizes are sorted in descending order.
                new Date('2024-01-01'),
                '{"Common": {"BlockSizes": [123, 1024, 1024, 1024, 1024]}}',
                {
                    claimedModificationTime: undefined,
                    claimedSize: undefined,
                    claimedDigests: undefined,
                    claimedAdditionalMetadata: undefined,
                    claimedBlockSizes: [1024, 1024, 1024, 1024, 123],
                },
            ],
        ];
        testCases.forEach(([creationTime, input, expectedAttributes]) => {
            it(`should parse ${input}`, () => {
                const output = parseFileExtendedAttributes(getMockLogger(), creationTime, input);
                expect(output).toMatchObject(expectedAttributes);
            });
        });
    });
});
