import { ThumbnailType } from '../../interface';
import { DriveAPIService, drivePaths, ObserverStream } from '../apiService';
import { batch } from '../batch';
import { splitNodeRevisionUid } from '../uids';
import { readStreamToUint8Array } from '../upload/streamReader';
import { BlockMetadata } from './interface';

const BLOCKS_PAGE_SIZE = 20;
const MAX_REVISION_IDS_PER_THUMBNAILS_REQUEST = 150;

type GetRevisionResponse =
    drivePaths['/drive/v2/volumes/{volumeID}/files/{linkID}/revisions/{revisionID}']['get']['responses']['200']['content']['application/json'];

type PostGetRevisionThumbnailsRequest = Extract<
    drivePaths['/drive/volumes/{volumeID}/revisions/thumbnails']['post']['requestBody'],
    { content: object }
>['content']['application/json'];
type PostGetRevisionThumbnailsResponse =
    drivePaths['/drive/volumes/{volumeID}/revisions/thumbnails']['post']['responses']['200']['content']['application/json'];

export class DownloadAPIService {
    constructor(private apiService: DriveAPIService) {
        this.apiService = apiService;
    }

    async *iterateRevisionBlocks(
        nodeRevisionUid: string,
        signal?: AbortSignal,
        fromBlockIndex = 1,
    ): AsyncGenerator<
        | { type: 'manifestSignature'; armoredManifestSignature?: string }
        | { type: 'thumbnail'; base64sha256Hash: string }
        | ({ type: 'block' } & BlockMetadata)
    > {
        const { volumeId, nodeId, revisionId } = splitNodeRevisionUid(nodeRevisionUid);

        while (true) {
            if (signal?.aborted) {
                break;
            }

            const result = await this.apiService.get<GetRevisionResponse>(
                `drive/v2/volumes/${volumeId}/files/${nodeId}/revisions/${revisionId}?PageSize=${BLOCKS_PAGE_SIZE}&FromBlockIndex=${fromBlockIndex}`,
                signal,
            );

            if (fromBlockIndex === 1) {
                yield {
                    type: 'manifestSignature',
                    armoredManifestSignature: result.Revision.ManifestSignature || undefined,
                };

                if (result.Revision.Thumbnails.length > 0) {
                    for (const block of result.Revision.Thumbnails) {
                        yield {
                            type: 'thumbnail',
                            base64sha256Hash: block.Hash,
                        };
                    }
                }
            }

            if (result.Revision.Blocks.length === 0) {
                break;
            }

            for (const block of result.Revision.Blocks) {
                yield {
                    type: 'block',
                    ...transformBlock(block),
                };
                fromBlockIndex = block.Index + 1;
            }
        }
    }

    async getRevisionBlockToken(
        nodeRevisionUid: string,
        blockIndex: number,
        signal?: AbortSignal,
    ): Promise<BlockMetadata> {
        const { volumeId, nodeId, revisionId } = splitNodeRevisionUid(nodeRevisionUid);

        const result = await this.apiService.get<GetRevisionResponse>(
            `drive/v2/volumes/${volumeId}/files/${nodeId}/revisions/${revisionId}?PageSize=1&FromBlockIndex=${blockIndex}`,
            signal,
        );

        const block = result.Revision.Blocks[0];
        return transformBlock(block);
    }

    async downloadBlock(
        baseUrl: string,
        token: string,
        onProgress?: (downloadedBytes: number) => void,
        signal?: AbortSignal,
    ): Promise<Uint8Array<ArrayBuffer>> {
        const rawBlockStream = await this.apiService.getBlockStream(baseUrl, token, signal);
        const progressStream = new ObserverStream((value) => {
            onProgress?.(value.length);
        });
        const blockStream = rawBlockStream.pipeThrough(progressStream);
        const encryptedBlock = readStreamToUint8Array(blockStream);
        return encryptedBlock;
    }

    /**
     * Iterates the download tokens of the thumbnails of the given revisions.
     *
     * Results are identified by the node revision UID. In the public link
     * context, the `UnauthDriveAPIService` sends the request to the `unauth`
     * variant of the endpoint.
     */
    async *iterateThumbnails(
        nodeRevisionUids: string[],
        thumbnailType: ThumbnailType,
        signal?: AbortSignal,
    ): AsyncGenerator<
        { uid: string; ok: true; bareUrl: string; token: string } | { uid: string; ok: false; error: string }
    > {
        const revisionsByVolumeId = new Map<string, { nodeRevisionUid: string; revisionId: string }[]>();
        for (const nodeRevisionUid of nodeRevisionUids) {
            const { volumeId, revisionId } = splitNodeRevisionUid(nodeRevisionUid);
            if (!revisionsByVolumeId.has(volumeId)) {
                revisionsByVolumeId.set(volumeId, []);
            }
            revisionsByVolumeId.get(volumeId)?.push({ nodeRevisionUid, revisionId });
        }

        for (const [volumeId, revisions] of revisionsByVolumeId.entries()) {
            for (const revisionBatch of batch(revisions, MAX_REVISION_IDS_PER_THUMBNAILS_REQUEST)) {
                const result = await this.apiService.post<
                    PostGetRevisionThumbnailsRequest,
                    PostGetRevisionThumbnailsResponse
                >(
                    `drive/volumes/${volumeId}/revisions/thumbnails`,
                    {
                        RevisionIDs: revisionBatch.map(({ revisionId }) => revisionId),
                        Type: thumbnailType,
                    },
                    signal,
                );

                for (const thumbnail of result.Thumbnails) {
                    const revision = revisionBatch.find(({ revisionId }) => revisionId === thumbnail.RevisionID);
                    if (!revision) {
                        continue;
                    }
                    yield {
                        uid: revision.nodeRevisionUid,
                        ok: true,
                        bareUrl: thumbnail.BareURL,
                        token: thumbnail.Token,
                    };
                }

                for (const error of result.Errors) {
                    const revision = revisionBatch.find(({ revisionId }) => revisionId === error.RevisionID);
                    if (!revision) {
                        continue;
                    }
                    yield {
                        uid: revision.nodeRevisionUid,
                        ok: false,
                        error: error.Error,
                    };
                }
            }
        }
    }
}

function transformBlock(block: GetRevisionResponse['Revision']['Blocks'][0]): BlockMetadata {
    return {
        index: block.Index,
        bareUrl: block.BareURL as string,
        token: block.Token as string,
        base64sha256Hash: block.Hash,
        signatureEmail: block.SignatureEmail || undefined,
    };
}
