import { c } from 'ttag';

import { DriveCrypto } from '../../crypto';
import { AbortError } from '../../errors';
import {
    Logger,
    PhotoDuplicateMatch,
    PhotoDuplicateMatchType,
    PhotoDuplicateQuery,
    PhotoDuplicateResult,
    PhotoDuplicateStatus,
} from '../../interface';
import { makeNodeUid } from '../uids';
import { PhotosAPIService } from './apiService';
import { PhotoDuplicate, TimelineItem } from './interface';
import { PhotosNodesAccess } from './nodes';
import { PhotoSharesManager } from './shares';

/**
 * Provides access to the photo timeline.
 */
export class PhotosTimeline {
    constructor(
        private logger: Logger,
        private apiService: PhotosAPIService,
        private driveCrypto: DriveCrypto,
        private photoShares: PhotoSharesManager,
        private nodesService: PhotosNodesAccess,
    ) {
        this.logger = logger;
        this.apiService = apiService;
        this.driveCrypto = driveCrypto;
        this.photoShares = photoShares;
        this.nodesService = nodesService;
    }

    async *iterateTimeline(signal?: AbortSignal): AsyncGenerator<TimelineItem> {
        const { volumeId } = await this.photoShares.getRootIDs();
        yield* this.apiService.iterateTimeline(volumeId, signal);
    }

    /**
     * Finds the duplicates of the queried photos, in batches, yielding one
     * result per query as soon as it is known.
     *
     * The existing photos are first reduced to the ones whose type is in
     * `matchTypes`. An unfinished upload is a duplicate by name alone. An
     * active, trashed or deleted photo is a duplicate only when its content
     * hash matches too, so the SHA1 is generated only for queries having
     * such a photo to compare with. Queries that need no SHA1 are yielded first in each
     * batch.
     *
     * Same steps, in the same order, as the C# `PhotoOperations.FindDuplicatesAsync`.
     */
    async *findPhotoDuplicates(
        queries: PhotoDuplicateQuery[],
        matchTypes: PhotoDuplicateMatchType[],
        generateSha1: (queryId: string) => Promise<string>,
        signal?: AbortSignal,
    ): AsyncGenerator<PhotoDuplicateResult> {
        if (matchTypes.length === 0) {
            throw new Error('At least one match type is required');
        }

        if (queries.length === 0) {
            return;
        }

        const { volumeId, rootNodeId } = await this.photoShares.getRootIDs();
        const rootNodeUid = makeNodeUid(volumeId, rootNodeId);
        const { hashKey } = await this.nodesService.getNodeKeys(rootNodeUid);
        if (!hashKey) {
            throw new Error('Hash key of photo root node not found');
        }

        const queriesByNameHash = new Map<string, PhotoDuplicateQuery[]>();
        for (const query of queries) {
            throwIfAborted(signal);
            const nameHash = await this.driveCrypto.generateLookupHash(query.name, hashKey);
            queriesByNameHash.set(nameHash, [...(queriesByNameHash.get(nameHash) || []), query]);
        }

        this.logger.debug(`Looking up duplicates of ${queries.length} photos: ${queriesByNameHash.size} unique names`);

        for await (const { nameHashes, duplicates } of this.apiService.iteratePhotoDuplicates(
            volumeId,
            [...queriesByNameHash.keys()],
            signal,
        )) {
            throwIfAborted(signal);

            const queriesToCompare: {
                query: PhotoDuplicateQuery;
                drafts: PhotoDuplicateMatch[];
                candidates: ContentCandidate[];
            }[] = [];

            for (const nameHash of nameHashes) {
                const { drafts, candidates } = this.selectRemotePhotos(
                    duplicates.filter((duplicate) => duplicate.nameHash === nameHash),
                    matchTypes,
                );

                for (const query of queriesByNameHash.get(nameHash) || []) {
                    if (candidates.length === 0) {
                        yield toDuplicateResult(query, drafts);
                    } else {
                        queriesToCompare.push({ query, drafts, candidates });
                    }
                }
            }

            this.logger.debug(
                `Duplicates batch of ${nameHashes.length} names returned ${duplicates.length} photos, ${queriesToCompare.length} need their SHA1`,
            );

            for (const { query, drafts, candidates } of queriesToCompare) {
                throwIfAborted(signal);

                let contentHash: string;
                try {
                    // Generate the SHA1 only when there is any matching node hash to avoid
                    // computing it for every node as in most cases there is no match.
                    const sha1 = await generateSha1(query.queryId);
                    contentHash = await this.driveCrypto.generateLookupHash(sha1, hashKey);
                } catch (error) {
                    throwIfAborted(signal);
                    this.logger.error(`Generating SHA1 for photo ${query.queryId} failed`, error);
                    yield {
                        queryId: query.queryId,
                        status: PhotoDuplicateStatus.Error,
                        error:
                            error instanceof Error ? error : new Error(c('Error').t`Unknown error`, { cause: error }),
                    };
                    continue;
                }

                const matches = [
                    ...drafts,
                    ...candidates
                        .filter((candidate) => candidate.contentHash === contentHash)
                        .map(({ match }) => match),
                ];
                yield toDuplicateResult(query, matches);
            }
        }
    }

    /**
     * Keeps the remote photos whose type is in `matchTypes`, split into the
     * drafts, which match on name alone, and the candidates, which also need
     * a matching content hash. A photo that cannot be mapped to a match is
     * skipped.
     */
    private selectRemotePhotos(
        remotePhotos: PhotoDuplicate[],
        matchTypes: PhotoDuplicateMatchType[],
    ): { drafts: PhotoDuplicateMatch[]; candidates: ContentCandidate[] } {
        const drafts: PhotoDuplicateMatch[] = [];
        const candidates: ContentCandidate[] = [];

        for (const remotePhoto of remotePhotos) {
            const match = toMatch(remotePhoto);
            if (!match) {
                this.logger.warn(
                    `Skipped a remote photo with link state ${remotePhoto.linkState}: unknown state, or no node UID`,
                );
                continue;
            }

            if (!matchTypes.includes(match.type)) {
                continue;
            }

            if (match.type === PhotoDuplicateMatchType.Timeline && match.isUnfinishedUpload) {
                drafts.push(match);
            } else if (remotePhoto.contentHash) {
                // Without a content hash, a photo can never match on content.
                candidates.push({ match, contentHash: remotePhoto.contentHash });
            }
        }

        return { drafts, candidates };
    }
}

type ContentCandidate = { match: PhotoDuplicateMatch; contentHash: string };

const DRAFT_LINK_STATE = 0;
const ACTIVE_LINK_STATE = 1;
const TRASHED_LINK_STATE = 2;

/**
 * Maps a remote photo to its match: a draft (link state 0), an active photo
 * (1), a trashed photo (2) or a deleted photo (no link state). Returns
 * undefined when the photo has an unknown link state, or when a draft or
 * active photo has no node UID to identify it.
 */
function toMatch({ nodeUid, linkState, clientUid }: PhotoDuplicate): PhotoDuplicateMatch | undefined {
    switch (linkState) {
        case DRAFT_LINK_STATE:
            return nodeUid
                ? { type: PhotoDuplicateMatchType.Timeline, nodeUid, isUnfinishedUpload: true, clientUid }
                : undefined;
        case ACTIVE_LINK_STATE:
            return nodeUid ? { type: PhotoDuplicateMatchType.Timeline, nodeUid, isUnfinishedUpload: false } : undefined;
        case TRASHED_LINK_STATE:
        case undefined:
            return { type: PhotoDuplicateMatchType.Removed, nodeUid };
        default:
            return undefined;
    }
}

function toDuplicateResult(query: PhotoDuplicateQuery, matches: PhotoDuplicateMatch[]): PhotoDuplicateResult {
    if (matches.length === 0) {
        return { queryId: query.queryId, status: PhotoDuplicateStatus.NotDuplicate };
    }
    return { queryId: query.queryId, status: PhotoDuplicateStatus.Duplicate, matches };
}

function throwIfAborted(signal?: AbortSignal) {
    if (signal?.aborted) {
        throw new AbortError();
    }
}
