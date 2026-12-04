import { c } from 'ttag';

import { ValidationError } from '../../errors';
import {  Logger, ProtonDriveTelemetry, ThumbnailResult, ThumbnailType } from '../../interface';
import { LoggerWithPrefix } from '../../telemetry';
import { getErrorMessage } from '../errors';
import { DownloadAPIService } from './apiService';
import { DownloadCryptoService } from './cryptoService';
import { NodesService } from './interface';

/**
 * Maximum number of thumbnails that can be downloaded at the same time.
 */
const MAX_DOWNLOAD_THUMBNAILS = 10;

/**
 * Maximum number of retries for thumbnail download and decryption.
 */
const MAX_THUMBNAIL_DOWNLOAD_ATTEMPTS = 2;

export class ThumbnailDownloader {
    private logger: Logger;

    private batchRevisionToNodeUids = new Map<string, string>();
    private ongoingDownloads = new Map<string, Promise<void>>();
    private bufferedThumbnails: (
        | { nodeUid: string; ok: true; thumbnail: Uint8Array<ArrayBuffer> }
        | { nodeUid: string; ok: false; error: string }
    )[] = [];

    constructor(
        telemetry: ProtonDriveTelemetry,
        private nodesService: NodesService,
        private apiService: DownloadAPIService,
        private cryptoService: DownloadCryptoService,
    ) {
        this.logger = telemetry.getLogger('download');
        this.nodesService = nodesService;
        this.apiService = apiService;
        this.cryptoService = cryptoService;
    }

    async *iterateThumbnails(
        nodeUids: string[],
        thumbnailType = ThumbnailType.Type1,
        signal?: AbortSignal,
    ): AsyncGenerator<ThumbnailResult> {
        if (nodeUids.length === 0) {
            return;
        }

        for await (const result of this.iterateRevisionUids(nodeUids, thumbnailType, signal)) {
            if (!result.ok) {
                yield result;
                continue;
            }

            this.batchRevisionToNodeUids.set(result.nodeRevisionUid, result.nodeUid);
            if (this.batchRevisionToNodeUids.size >= MAX_DOWNLOAD_THUMBNAILS) {
                await this.requestBatchedThumbnailDownloads(thumbnailType, signal);
            }

            while (this.ongoingDownloads.size >= MAX_DOWNLOAD_THUMBNAILS) {
                await Promise.race(this.ongoingDownloads.values());
                yield* this.bufferedThumbnails;
                this.bufferedThumbnails = [];
            }
        }

        await this.requestBatchedThumbnailDownloads(thumbnailType, signal);

        while (this.ongoingDownloads.size > 0) {
            await Promise.race(this.ongoingDownloads.values());
            yield* this.bufferedThumbnails;
            this.bufferedThumbnails = [];
        }

        yield* this.bufferedThumbnails;
        this.bufferedThumbnails = [];
    }

    /**
     * Iterates the active revision of each node that has a thumbnail
     * of the requested type. Nodes that are missing or have no such
     * thumbnail are reported as failures.
     */
    private async *iterateRevisionUids(
        nodeUids: string[],
        thumbnailType: ThumbnailType,
        signal?: AbortSignal,
    ): AsyncGenerator<
        { nodeUid: string; ok: true; nodeRevisionUid: string } | { nodeUid: string; ok: false; error: string }
    > {
        for await (const node of this.nodesService.iterateNodes(nodeUids, signal)) {
            if ('missingUid' in node) {
                yield {
                    nodeUid: node.missingUid,
                    ok: false,
                    error: c('Error').t`Item not found`,
                };
                continue;
            }

            const hasThumbnail = node.activeRevision?.thumbnails?.some((t) => t.type === thumbnailType);
            if (!node.activeRevision || !hasThumbnail) {
                yield {
                    nodeUid: node.uid,
                    ok: false,
                    error: c('Error').t`This item has no image preview`,
                };
                continue;
            }

            yield {
                nodeUid: node.uid,
                ok: true,
                nodeRevisionUid: node.activeRevision.uid,
            };
        }
    }

    private async requestBatchedThumbnailDownloads(thumbnailType: ThumbnailType, signal?: AbortSignal) {
        if (this.batchRevisionToNodeUids.size === 0) {
            return;
        }

        this.logger.debug(`Downloading thumbnail batch of size ${this.batchRevisionToNodeUids.size}`);

        for await (const downloadResult of this.iterateThumbnailDownloads(thumbnailType, signal)) {
            if (!downloadResult.ok) {
                this.bufferedThumbnails.push({
                    nodeUid: downloadResult.nodeUid,
                    ok: false,
                    error: downloadResult.error,
                });
                continue;
            }

            this.ongoingDownloads.set(
                downloadResult.nodeUid,
                downloadResult.downloadPromise
                    .then((thumbnail) => {
                        this.bufferedThumbnails.push({
                            nodeUid: downloadResult.nodeUid,
                            ok: true,
                            thumbnail,
                        });
                    })
                    .catch((error) => {
                        this.bufferedThumbnails.push({
                            nodeUid: downloadResult.nodeUid,
                            ok: false,
                            error: getErrorMessage(error),
                        });
                    })
                    .finally(() => {
                        this.ongoingDownloads.delete(downloadResult.nodeUid);
                    }),
            );
        }

        this.batchRevisionToNodeUids.clear();
    }

    private async *iterateThumbnailDownloads(
        thumbnailType: ThumbnailType,
        signal?: AbortSignal,
    ): AsyncGenerator<
        | { nodeUid: string; ok: true; downloadPromise: Promise<Uint8Array<ArrayBuffer>> }
        | { nodeUid: string; ok: false; error: string }
    > {
        const missingRevisionUids = new Set(this.batchRevisionToNodeUids.keys());

        for await (const result of this.apiService.iterateThumbnails(
            Array.from(this.batchRevisionToNodeUids.keys()),
            thumbnailType,
            signal,
        )) {
            const nodeUid = this.batchRevisionToNodeUids.get(result.uid);
            if (!nodeUid) {
                this.logger.warn(`Unexpected revision UID ${result.uid} returned from API`);
                continue;
            }

            missingRevisionUids.delete(result.uid);

            if (!result.ok) {
                yield {
                    nodeUid,
                    ok: false,
                    error: result.error,
                };
                continue;
            }

            yield {
                nodeUid,
                ok: true,
                downloadPromise: this.downloadThumbnail(nodeUid, result.bareUrl, result.token, signal),
            };
        }

        for (const uid of missingRevisionUids) {
            const nodeUid = this.batchRevisionToNodeUids.get(uid)!;
            this.logger.warn(`Thumbnail of revision UID ${uid} not found in API response`);
            yield {
                nodeUid,
                ok: false,
                error: c('Error').t`Image preview not found`,
            };
        }
    }

    private async downloadThumbnail(
        nodeUid: string,
        bareUrl: string,
        token: string,
        signal?: AbortSignal,
    ): Promise<Uint8Array<ArrayBuffer>> {
        const logger = new LoggerWithPrefix(this.logger, `thumbnail`);

        let decryptedBlock: Uint8Array<ArrayBuffer> | null = null;
        let attempt = 0;

        while (!decryptedBlock) {
            logger.debug(`Downloading`);
            attempt++;

            try {
                const [nodeKeys, encryptedBlock] = await Promise.all([
                    this.nodesService.getNodeKeys(nodeUid),
                    this.apiService.downloadBlock(bareUrl, token, undefined, signal),
                ]);

                if (!nodeKeys.contentKeyPacketSessionKey) {
                    throw new ValidationError(c('Error').t`This file has missing crypto material`);
                }

                logger.debug(`Decrypting`);
                decryptedBlock = await this.cryptoService.decryptThumbnail(
                    encryptedBlock,
                    nodeKeys.contentKeyPacketSessionKey,
                );
            } catch (error: unknown) {
                if (attempt <= MAX_THUMBNAIL_DOWNLOAD_ATTEMPTS) {
                    logger.warn(`Thumbnail download failed #${attempt}, retrying: ${getErrorMessage(error)}`);
                    continue;
                }

                logger.error(`Thumbnail download failed`, error);
                throw error;
            }
        }

        return decryptedBlock;
    }
}
