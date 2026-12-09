import { DriveCrypto } from '../../crypto';
import { AbortError } from '../../errors';
import { PhotoDuplicateMatch, PhotoDuplicateMatchType, PhotoDuplicateStatus, PhotoTag } from '../../interface';
import { getMockLogger } from '../../tests/logger';
import { makeNodeUid } from '../uids';
import { PhotosAPIService } from './apiService';
import { PhotoDuplicate } from './interface';
import { PhotosNodesAccess } from './nodes';
import { PhotoSharesManager } from './shares';
import { PhotosTimeline } from './timeline';

describe('PhotosTimeline', () => {
    let logger: ReturnType<typeof getMockLogger>;
    let apiService: PhotosAPIService;
    let driveCrypto: DriveCrypto;
    let photoShares: PhotoSharesManager;
    let nodesService: PhotosNodesAccess;
    let timeline: PhotosTimeline;

    const volumeId = 'volumeId';
    const rootNodeId = 'rootNodeId';
    const rootNodeUid = makeNodeUid(volumeId, rootNodeId);
    const hashKey = new Uint8Array([1, 2, 3]);
    const name = 'photo.jpg';
    const nameHash = 'nameHash123';
    const sha1 = 'sha1Hash123';
    const contentHash = 'contentHash123';
    const clientUid = 'client1';
    const allMatchTypes = Object.values(PhotoDuplicateMatchType);

    beforeEach(() => {
        logger = getMockLogger();
        // @ts-expect-error No need to implement all methods for mocking
        apiService = {
            iteratePhotoDuplicates: jest.fn(),
        };
        // @ts-expect-error No need to implement all methods for mocking
        driveCrypto = {
            generateLookupHash: jest.fn(),
        };
        // @ts-expect-error No need to implement all methods for mocking
        photoShares = {
            getRootIDs: jest.fn().mockResolvedValue({ volumeId, rootNodeId }),
        };
        // @ts-expect-error No need to implement all methods for mocking
        nodesService = {
            getNodeKeys: jest.fn().mockResolvedValue({ hashKey }),
        };

        timeline = new PhotosTimeline(logger, apiService, driveCrypto, photoShares, nodesService);
    });

    describe('iterateTimeline', () => {
        it('should carry the tags of timeline items', async () => {
            const items = [{ nodeUid: 'volumeId~node1', captureTime: new Date(0), tags: [PhotoTag.Videos] }];
            apiService.iterateTimeline = jest.fn().mockImplementation(async function* () {
                yield* items;
            });
            const signal = new AbortController().signal;

            const result = await Array.fromAsync(timeline.iterateTimeline(signal));

            expect(result).toEqual(items);
            expect(apiService.iterateTimeline).toHaveBeenCalledWith(volumeId, signal);
        });
    });

    describe('findPhotoDuplicates', () => {
        const hashes: Record<string, string> = {
            [name]: nameHash,
            'other.jpg': 'otherNameHash',
            [sha1]: contentHash,
        };

        const mockBatches = (...batches: { nameHashes: string[]; duplicates: PhotoDuplicate[] }[]) => {
            apiService.iteratePhotoDuplicates = jest.fn().mockImplementation(async function* () {
                yield* batches;
            });
        };

        const collect = (
            queries: { queryId: string; name: string }[],
            generateSha1: (queryId: string) => Promise<string>,
            signal?: AbortSignal,
            matchTypes: PhotoDuplicateMatchType[] = allMatchTypes,
        ) => Array.fromAsync(timeline.findPhotoDuplicates(queries, matchTypes, generateSha1, signal));

        beforeEach(() => {
            driveCrypto.generateLookupHash = jest.fn().mockImplementation(async (value: string) => hashes[value]);
        });

        it('should not call anything when there are no queries', async () => {
            const result = await collect([], jest.fn());

            expect(result).toEqual([]);
            expect(photoShares.getRootIDs).not.toHaveBeenCalled();
        });

        it('should not call sha1 callback when there is no name hash match', async () => {
            const generateSha1 = jest.fn();
            mockBatches({ nameHashes: [nameHash], duplicates: [] });

            const result = await collect([{ queryId: 'q1', name }], generateSha1);

            expect(result).toEqual([{ queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate }]);
            expect(generateSha1).not.toHaveBeenCalled();
            expect(nodesService.getNodeKeys).toHaveBeenCalledWith(rootNodeUid);
            expect(apiService.iteratePhotoDuplicates).toHaveBeenCalledWith(volumeId, [nameHash], undefined);
        });

        it('should send each unique name hash once', async () => {
            mockBatches({ nameHashes: [nameHash], duplicates: [] });

            await collect(
                [
                    { queryId: 'q1', name },
                    { queryId: 'q2', name },
                ],
                jest.fn(),
            );

            expect(apiService.iteratePhotoDuplicates).toHaveBeenCalledWith(volumeId, [nameHash], undefined);
        });

        it('should call sha1 callback and return no match when only the name matches', async () => {
            const generateSha1 = jest.fn().mockResolvedValue(sha1);
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [
                    { nameHash, contentHash: 'differentContentHash', nodeUid: 'volumeId~node1', linkState: 1 },
                ],
            });

            const result = await collect([{ queryId: 'q1', name }], generateSha1);

            expect(result).toEqual([{ queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate }]);
            expect(generateSha1).toHaveBeenCalledTimes(1);
            expect(generateSha1).toHaveBeenCalledWith('q1');
        });

        it('should throw when no match type is requested', async () => {
            await expect(collect([{ queryId: 'q1', name }], jest.fn(), undefined, [])).rejects.toThrow(
                'At least one match type is required',
            );
            expect(photoShares.getRootIDs).not.toHaveBeenCalled();
        });

        it('should ignore candidates without matching content', async () => {
            const generateSha1 = jest.fn().mockResolvedValue(sha1);
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [
                    { nameHash, contentHash: 'differentContentHash', nodeUid: 'volumeId~other', linkState: 1 },
                    { nameHash, nodeUid: 'volumeId~no-content-hash', linkState: 1 },
                ],
            });

            const result = await collect([{ queryId: 'q1', name }], generateSha1);

            expect(result).toEqual([{ queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate }]);
        });

        describe('match types', () => {
            const nodeUid = 'volumeId~node';

            const remotePhotos: Record<string, (contentMatches: boolean) => PhotoDuplicate> = {
                active: (contentMatches) => ({ nameHash, contentHash: content(contentMatches), nodeUid, linkState: 1 }),
                trashed: (contentMatches) => ({
                    nameHash,
                    contentHash: content(contentMatches),
                    nodeUid,
                    linkState: 2,
                }),
                deleted: (contentMatches) => ({ nameHash, contentHash: content(contentMatches) }),
                'draft from this client': () => ({ nameHash, nodeUid, linkState: 0, clientUid }),
                'draft from another client': () => ({ nameHash, nodeUid, linkState: 0, clientUid: 'otherClient' }),
                'draft without client UID': () => ({ nameHash, nodeUid, linkState: 0 }),
            };

            const expectedMatches: Record<string, [PhotoDuplicateMatchType, PhotoDuplicateMatch]> = {
                active: [
                    PhotoDuplicateMatchType.Timeline,
                    { type: PhotoDuplicateMatchType.Timeline, nodeUid, isUnfinishedUpload: false },
                ],
                trashed: [PhotoDuplicateMatchType.Removed, { type: PhotoDuplicateMatchType.Removed, nodeUid }],
                deleted: [PhotoDuplicateMatchType.Removed, { type: PhotoDuplicateMatchType.Removed }],
                'draft from this client': [
                    PhotoDuplicateMatchType.Timeline,
                    { type: PhotoDuplicateMatchType.Timeline, nodeUid, isUnfinishedUpload: true, clientUid },
                ],
                'draft from another client': [
                    PhotoDuplicateMatchType.Timeline,
                    {
                        type: PhotoDuplicateMatchType.Timeline,
                        nodeUid,
                        isUnfinishedUpload: true,
                        clientUid: 'otherClient',
                    },
                ],
                'draft without client UID': [
                    PhotoDuplicateMatchType.Timeline,
                    { type: PhotoDuplicateMatchType.Timeline, nodeUid, isUnfinishedUpload: true },
                ],
            };

            const matchTypeSets = [
                [PhotoDuplicateMatchType.Timeline],
                [PhotoDuplicateMatchType.Removed],
                [PhotoDuplicateMatchType.Timeline, PhotoDuplicateMatchType.Removed],
            ];

            function content(matches: boolean) {
                return matches ? contentHash : 'differentContentHash';
            }

            const cases = Object.keys(remotePhotos).flatMap((kind) =>
                matchTypeSets.flatMap((matchTypes) =>
                    [true, false].map((contentMatches) => ({ kind, matchTypes, contentMatches })),
                ),
            );

            it.each(cases)(
                'should return $kind only when requested: $matchTypes, content matches: $contentMatches',
                async ({ kind, matchTypes, contentMatches }) => {
                    const generateSha1 = jest.fn().mockResolvedValue(sha1);
                    mockBatches({ nameHashes: [nameHash], duplicates: [remotePhotos[kind](contentMatches)] });
                    const [matchType, match] = expectedMatches[kind];
                    const isDraft = match.type === PhotoDuplicateMatchType.Timeline && match.isUnfinishedUpload;

                    const result = await collect([{ queryId: 'q1', name }], generateSha1, undefined, matchTypes);

                    const isMatching = matchTypes.includes(matchType) && (isDraft || contentMatches);
                    expect(result).toEqual([
                        isMatching
                            ? { queryId: 'q1', status: PhotoDuplicateStatus.Duplicate, matches: [match] }
                            : { queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate },
                    ]);
                },
            );

            it('should not call sha1 callback when only a draft matches', async () => {
                const generateSha1 = jest.fn();
                mockBatches({
                    nameHashes: [nameHash],
                    duplicates: [{ nameHash, nodeUid: 'volumeId~draft', linkState: 0, clientUid }],
                });

                const result = await collect([{ queryId: 'q1', name }], generateSha1, undefined, [
                    PhotoDuplicateMatchType.Timeline,
                ]);

                expect(result).toEqual([
                    {
                        queryId: 'q1',
                        status: PhotoDuplicateStatus.Duplicate,
                        matches: [
                            {
                                type: PhotoDuplicateMatchType.Timeline,
                                nodeUid: 'volumeId~draft',
                                isUnfinishedUpload: true,
                                clientUid,
                            },
                        ],
                    },
                ]);
                expect(generateSha1).not.toHaveBeenCalled();
            });

            it('should not call sha1 callback when only a draft matches and timeline is not requested', async () => {
                const generateSha1 = jest.fn();
                mockBatches({
                    nameHashes: [nameHash],
                    duplicates: [{ nameHash, nodeUid: 'volumeId~draft', linkState: 0, clientUid }],
                });

                const result = await collect([{ queryId: 'q1', name }], generateSha1, undefined, [
                    PhotoDuplicateMatchType.Removed,
                ]);

                expect(result).toEqual([{ queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate }]);
                expect(generateSha1).not.toHaveBeenCalled();
            });
        });

        it('should return every match when several remote photos match', async () => {
            const generateSha1 = jest.fn().mockResolvedValue(sha1);
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [
                    { nameHash, nodeUid: 'volumeId~draft', linkState: 0 },
                    { nameHash, contentHash, nodeUid: 'volumeId~active', linkState: 1 },
                    { nameHash, contentHash, nodeUid: 'volumeId~trashed', linkState: 2 },
                    { nameHash, contentHash },
                ],
            });

            const result = await collect([{ queryId: 'q1', name }], generateSha1);

            expect(result).toEqual([
                {
                    queryId: 'q1',
                    status: PhotoDuplicateStatus.Duplicate,
                    matches: [
                        { type: PhotoDuplicateMatchType.Timeline, nodeUid: 'volumeId~draft', isUnfinishedUpload: true },
                        {
                            type: PhotoDuplicateMatchType.Timeline,
                            nodeUid: 'volumeId~active',
                            isUnfinishedUpload: false,
                        },
                        { type: PhotoDuplicateMatchType.Removed, nodeUid: 'volumeId~trashed' },
                        { type: PhotoDuplicateMatchType.Removed },
                    ],
                },
            ]);
        });

        it('should skip remote photos that cannot be identified', async () => {
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [
                    { nameHash, linkState: 0 },
                    { nameHash, contentHash, linkState: 1 },
                    { nameHash, contentHash, nodeUid: 'volumeId~unknown', linkState: 7 },
                ],
            });

            const result = await collect([{ queryId: 'q1', name }], jest.fn());

            expect(result).toEqual([{ queryId: 'q1', status: PhotoDuplicateStatus.NotDuplicate }]);
        });

        it('should yield results that need no sha1 first within a batch', async () => {
            const generateSha1 = jest.fn().mockResolvedValue(sha1);
            mockBatches({
                nameHashes: [nameHash, 'otherNameHash'],
                duplicates: [{ nameHash, contentHash, nodeUid: 'volumeId~active', linkState: 1 }],
            });

            const result = await collect(
                [
                    { queryId: 'needs-sha1', name },
                    { queryId: 'no-match', name: 'other.jpg' },
                ],
                generateSha1,
            );

            expect(result.map((item) => item.queryId)).toEqual(['no-match', 'needs-sha1']);
        });

        it('should yield error only for the query whose sha1 fails', async () => {
            const error = new Error('sha1 failed');
            const generateSha1 = jest.fn().mockImplementation(async (queryId: string) => {
                if (queryId === 'fails') {
                    throw error;
                }
                return sha1;
            });
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [{ nameHash, contentHash, nodeUid: 'volumeId~active', linkState: 1 }],
            });

            const result = await collect(
                [
                    { queryId: 'fails', name },
                    { queryId: 'works', name },
                ],
                generateSha1,
            );

            expect(result).toEqual([
                { queryId: 'fails', status: PhotoDuplicateStatus.Error, error },
                {
                    queryId: 'works',
                    status: PhotoDuplicateStatus.Duplicate,
                    matches: [
                        {
                            type: PhotoDuplicateMatchType.Timeline,
                            nodeUid: 'volumeId~active',
                            isUnfinishedUpload: false,
                        },
                    ],
                },
            ]);
        });

        it('should throw AbortError when aborted while generating sha1', async () => {
            const controller = new AbortController();
            const generateSha1 = jest.fn().mockImplementation(async () => {
                controller.abort();
                throw new Error('sha1 interrupted');
            });
            mockBatches({
                nameHashes: [nameHash],
                duplicates: [{ nameHash, contentHash, nodeUid: 'volumeId~active', linkState: 1 }],
            });

            await expect(collect([{ queryId: 'q1', name }], generateSha1, controller.signal)).rejects.toThrow(
                AbortError,
            );
        });

        it('should not call the API when already aborted', async () => {
            const controller = new AbortController();
            controller.abort();
            mockBatches({ nameHashes: [nameHash], duplicates: [] });

            await expect(collect([{ queryId: 'q1', name }], jest.fn(), controller.signal)).rejects.toThrow(AbortError);
            expect(apiService.iteratePhotoDuplicates).not.toHaveBeenCalled();
        });
    });
});
