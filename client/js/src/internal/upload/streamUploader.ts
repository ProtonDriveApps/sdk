import { c } from 'ttag';

import { AbortError, IntegrityError } from '../../errors';
import { Logger, Thumbnail, ThumbnailType, UploadMetadata } from '../../interface';
import { LoggerWithPrefix } from '../../telemetry';
import { APIHTTPError, HTTPErrorCode, isServerTimeoutError, NotFoundAPIError } from '../apiService';
import { getErrorMessage } from '../errors';
import { makeNodeUidFromRevisionUid } from '../uids';
import { mergeUint8Arrays } from '../utils';
import { waitForCondition } from '../wait';
import { UploadAPIService } from './apiService';
import { BlockVerifier } from './blockVerifier';
import { ChunkStreamReader } from './chunkStreamReader';
import { UploadController } from './controller';
import { UploadCryptoService } from './cryptoService';
import { UploadDigests } from './digests';
import { EncryptedBlock, EncryptedBlockMetadata, EncryptedThumbnail, NodeRevisionDraft } from './interface';
import { UploadManager } from './manager';
import { UploadTelemetry } from './telemetry';

/**
 * File chunk size in bytes representing the size of each block.
 */
export const FILE_CHUNK_SIZE = 4 * 1024 * 1024;

/**
 * Creates an upload progress callback isolated from the caller's scope.
 *
 * When a closure is defined inside a function, the JS engine attaches it to
 * the entire lexical environment of that function — all variables in scope,
 * whether the closure uses them or not. This means an inline `onProgress`
 * lambda defined inside `uploadBlockData` would keep `encryptedData` (the
 * 4 MB buffer) alive for as long as the HTTP client holds the callback,
 * even though the lambda never references `encryptedData`.
 *
 * By defining this factory at module level, the returned closures only see
 * `reported` and `onProgress`. The encrypted data is invisible to them and
 * can be garbage collected as soon as the upload completes.
 */
function createProgressCallback(onProgress?: (n: number) => void): {
    callback: (uploadedBytes: number) => void;
    rollback: () => void;
} {
    let reported = 0;
    return {
        callback: (uploadedBytes: number) => {
            reported += uploadedBytes;
            onProgress?.(uploadedBytes);
        },
        rollback: () => {
            if (reported !== 0) {
                onProgress?.(-reported);
                reported = 0;
            }
        },
    };
}

/**
 * Maximum number of blocks that can be buffered before upload.
 * This is to prevent using too much memory.
 */
const MAX_BUFFERED_BLOCKS = 15;

/**
 * Maximum number of blocks that can be uploaded at the same time.
 * This is to prevent overloading the server with too many requests.
 */
const MAX_UPLOADING_BLOCKS = 5;

/**
 * Maximum number of retries for block encryption.
 * This is to automatically retry random errors that can happen
 * during encryption, for example bitflips.
 */
export const MAX_BLOCK_ENCRYPTION_RETRIES = 1;

/**
 * Maximum number of retries for block upload.
 * This is to ensure we don't end up in an infinite loop.
 */
const MAX_BLOCK_UPLOAD_RETRIES = 3;

/**
 * StreamUploader is responsible for uploading file content to the server.
 *
 * It handles the encryption of file blocks and thumbnails, as well as
 * the upload process itself. It manages the upload queue and ensures
 * that the upload process is efficient and does not overload the server.
 */
export class StreamUploader {
    protected maxUploadingBlocks = MAX_UPLOADING_BLOCKS;

    protected logger: Logger;

    protected digests: UploadDigests;
    protected controller: UploadController;

    protected encryptedThumbnails = new Map<ThumbnailType, EncryptedThumbnail>();
    protected encryptedBlocks = new Map<number, EncryptedBlock>();
    // Upload tokens of encrypted thumbnails and blocks that are not uploading yet.
    protected thumbnailUploadTokens = new Map<ThumbnailType, { type: ThumbnailType; bareUrl: string; token: string }>();
    protected blockUploadTokens = new Map<number, { index: number; bareUrl: string; token: string }>();
    protected encryptionFinished = false;

    protected ongoingUploads = new Map<
        string,
        {
            index?: number;
            uploadPromise: Promise<void>;
        }
    >();
    protected uploadedThumbnails: ({ type: ThumbnailType } & EncryptedBlockMetadata)[] = [];
    protected uploadedBlocks: ({ index: number } & EncryptedBlockMetadata)[] = [];

    // Error of the whole upload - either encryption or upload error.
    protected error: unknown | undefined;

    constructor(
        protected telemetry: UploadTelemetry,
        protected apiService: UploadAPIService,
        protected cryptoService: UploadCryptoService,
        protected uploadManager: UploadManager,
        protected blockVerifier: BlockVerifier,
        protected revisionDraft: NodeRevisionDraft,
        protected metadata: UploadMetadata,
        protected onFinish: (failure: boolean) => Promise<void>,
        protected uploadController: UploadController,
        protected abortController: AbortController,
    ) {
        this.telemetry = telemetry;
        this.logger = telemetry.getLoggerForRevision(revisionDraft.nodeRevisionUid);
        this.apiService = apiService;
        this.cryptoService = cryptoService;
        this.blockVerifier = blockVerifier;
        this.revisionDraft = revisionDraft;
        this.metadata = metadata;
        this.onFinish = onFinish;

        this.digests = new UploadDigests();
        this.controller = uploadController;
        this.abortController = abortController;
    }

    async start(
        stream: ReadableStream,
        thumbnails: Thumbnail[],
        onProgress?: (uploadedBytes: number) => void,
    ): Promise<{ nodeRevisionUid: string; nodeUid: string }> {
        let failure = false;

        // File progress is tracked for telemetry - to track at what
        // point the download failed.
        let fileProgress = 0;

        try {
            this.logger.info(`Starting upload`);
            await this.encryptAndUploadBlocks(stream, thumbnails, (uploadedBytes) => {
                fileProgress += uploadedBytes;
                if (!failure) {
                    onProgress?.(fileProgress);
                }
            });

            this.logger.debug(`All blocks uploaded, committing`);
            await this.commitFile(thumbnails);

            void this.telemetry.uploadFinished(this.revisionDraft.nodeRevisionUid, fileProgress);
            this.logger.info(`Upload succeeded`);
        } catch (error: unknown) {
            failure = true;
            this.logger.error(`Upload failed`, error);
            void this.telemetry.uploadFailed(
                this.revisionDraft.nodeRevisionUid,
                error,
                fileProgress,
                this.metadata.expectedSize,
            );
            throw error;
        } finally {
            this.logger.debug(`Upload cleanup`);

            // Help the garbage collector to clean up the memory.
            this.encryptedBlocks.clear();
            this.thumbnailUploadTokens.clear();
            this.blockUploadTokens.clear();
            this.encryptedThumbnails.clear();
            this.ongoingUploads.clear();
            this.uploadedBlocks = [];
            this.uploadedThumbnails = [];
            this.encryptionFinished = false;

            await this.onFinish(failure);
        }

        return {
            nodeRevisionUid: this.revisionDraft.nodeRevisionUid,
            nodeUid: this.revisionDraft.nodeUid,
        };
    }

    private async encryptAndUploadBlocks(
        stream: ReadableStream,
        thumbnails: Thumbnail[],
        onProgress?: (uploadedBytes: number) => void,
    ) {
        // We await for the encryption of thumbnails to finish before
        // starting the upload. This is because we need to request the
        // upload tokens for the thumbnails with the first blocks.
        await this.encryptThumbnails(thumbnails);

        // Encrypting blocks and uploading them is done in parallel.
        // For that reason, we want to await for the encryption later.
        // However, jest complains if encryptBlock rejects asynchronously.
        // For that reason we handle manually to save error to the variable
        // and throw if set after we await for the encryption.
        let encryptionError;
        const encryptBlocksPromise = this.encryptBlocks(stream).catch((error) => {
            encryptionError = error;
            void this.abortUpload(error);
        });

        while (!this.isUploadAborted) {
            await this.controller.waitWhilePaused();
            await this.waitForUploadCapacityAndBufferedBlocks();

            if (this.isEncryptionFullyFinished || this.isUploadAborted) {
                break;
            }

            await this.requestAndInitiateUpload(onProgress);

            if (this.isEncryptionFullyFinished) {
                break;
            }
        }

        // If the upload was aborted due to encryption or upload error, throw
        // the original error (it is failing upload).
        // If the upload was aborted due to abort signal, throw AbortError
        // (it is aborted by the user).
        if (this.error) {
            throw this.error;
        }
        if (this.abortController.signal.aborted) {
            throw new AbortError();
        }

        this.logger.debug(`All blocks uploading, waiting for them to finish`);
        // Technically this is finished as while-block above will break
        // when encryption is finished. But in case of error there could
        // be a race condition that would cause the encryptionError to
        // not be set yet.
        await encryptBlocksPromise;
        if (encryptionError) {
            throw encryptionError;
        }
        await Promise.all(this.ongoingUploads.values().map(({ uploadPromise }) => uploadPromise));
    }

    protected async commitFile(thumbnails: Thumbnail[]) {
        const digests = this.digests.digests();
        const integrityInfo = this.verifyIntegrity(thumbnails, digests);

        const extendedAttributes = {
            modificationTime: this.metadata.modificationTime,
            size: this.uploadedOriginalFileSize,
            blockSizes: this.uploadedBlockSizes,
            digests,
        };
        await this.uploadManager.commitDraft(
            this.revisionDraft,
            await this.getManifest(),
            extendedAttributes,
            this.metadata.additionalMetadata,
            integrityInfo,
        );
    }

    private async encryptThumbnails(thumbnails: Thumbnail[]) {
        if (new Set(thumbnails.map(({ type }) => type)).size !== thumbnails.length) {
            throw new Error(`Duplicate thumbnail types`);
        }

        for (const thumbnail of thumbnails) {
            if (thumbnail.thumbnail.length === 0) {
                throw new Error(`Thumbnail content must not be empty`);
            }

            if (this.isUploadAborted) {
                break;
            }

            this.logger.debug(`Encrypting thumbnail ${thumbnail.type}`);
            const encryptedThumbnail = await this.cryptoService.encryptThumbnail(
                this.revisionDraft.nodeKeys,
                thumbnail,
            );
            this.encryptedThumbnails.set(thumbnail.type, encryptedThumbnail);
        }
    }

    private async encryptBlocks(stream: ReadableStream) {
        try {
            let index = 0;
            const reader = new ChunkStreamReader(stream, FILE_CHUNK_SIZE, this.abortController.signal);
            for await (const block of reader.iterateChunks()) {
                index++;

                this.digests.update(block);

                await this.controller.waitWhilePaused();
                await this.waitForBufferCapacity();

                if (this.isUploadAborted) {
                    break;
                }

                this.logger.debug(`Encrypting block ${index}`);
                let attempt = 0;
                let integrityError = false;
                let encryptedBlock;
                while (!encryptedBlock) {
                    attempt++;

                    try {
                        encryptedBlock = await this.cryptoService.encryptBlock(
                            (encryptedBlock) => this.blockVerifier.verifyBlock(encryptedBlock),
                            this.revisionDraft.nodeKeys,
                            block,
                            index,
                        );
                        if (integrityError) {
                            void this.telemetry.logBlockVerificationError(
                                makeNodeUidFromRevisionUid(this.revisionDraft.nodeRevisionUid),
                                true,
                            );
                        }
                    } catch (error: unknown) {
                        // Do not retry or report anything if the upload was aborted.
                        if (error instanceof AbortError) {
                            throw error;
                        }

                        if (error instanceof IntegrityError) {
                            integrityError = true;
                        }

                        if (attempt <= MAX_BLOCK_ENCRYPTION_RETRIES) {
                            this.logger.warn(
                                `Block encryption failed #${attempt}, retrying: ${getErrorMessage(error)}`,
                            );
                            continue;
                        }

                        this.logger.error(`Failed to encrypt block ${index}`, error);
                        if (integrityError) {
                            void this.telemetry.logBlockVerificationError(
                                makeNodeUidFromRevisionUid(this.revisionDraft.nodeRevisionUid),
                                false,
                            );
                        }
                        throw error;
                    }
                }
                this.encryptedBlocks.set(index, encryptedBlock);
            }
        } finally {
            this.encryptionFinished = true;
        }
    }

    private async requestAndInitiateUpload(onProgress?: (uploadedBytes: number) => void): Promise<void> {
        // Start only as many blocks as there are free upload slots. The rest
        // stays buffered and is started once ongoing uploads finish. Starting
        // all buffered blocks at once would split the bandwidth among too many
        // requests, and on slow connections every request would then take
        // longer than the server allows.
        const freeUploadSlots = Math.max(1, this.maxUploadingBlocks - this.ongoingUploads.size);

        // Tokens are requested in batches for all buffered blocks, and only
        // when there are not enough of them left to fill the free slots.
        // Requesting a token per started block would add an API round trip
        // before every block and many more requests to the API.
        if (this.blockUploadTokens.size < freeUploadSlots || this.encryptedThumbnails.size > 0) {
            await this.requestUploadTokens();
        }

        this.initiateThumbnailUploads(onProgress);
        this.initiateBlockUploads(freeUploadSlots, onProgress);
    }

    /**
     * Requests upload tokens for all encrypted thumbnails and blocks that do
     * not have one yet. It only stores the tokens, the uploads are initiated
     * separately.
     */
    private async requestUploadTokens(): Promise<void> {
        const thumbnailsWithoutToken = Array.from(this.encryptedThumbnails.values()).filter(
            (thumbnail) => !this.thumbnailUploadTokens.has(thumbnail.type),
        );
        const blocksWithoutToken = Array.from(this.encryptedBlocks.values()).filter(
            (block) => !this.blockUploadTokens.has(block.index),
        );
        if (thumbnailsWithoutToken.length === 0 && blocksWithoutToken.length === 0) {
            return;
        }

        this.logger.info(`Requesting upload tokens for ${blocksWithoutToken.length} blocks`);
        const uploadTokens = await this.apiService.requestBlockUpload(
            this.revisionDraft.nodeRevisionUid,
            this.revisionDraft.nodeKeys.signingKeys.addressId,
            {
                contentBlocks: blocksWithoutToken.map((block) => ({
                    index: block.index,
                    armoredSignature: block.armoredSignature,
                    verificationToken: block.verificationToken,
                })),
                thumbnails: thumbnailsWithoutToken.map((thumbnail) => ({
                    type: thumbnail.type,
                })),
            },
        );

        // If the upload was aborted while requesting next upload tokens,
        // do not schedule any next upload.
        if (this.isUploadAborted) {
            throw this.error || new AbortError();
        }

        for (const thumbnailToken of uploadTokens.thumbnailTokens) {
            if (!this.encryptedThumbnails.has(thumbnailToken.type)) {
                throw new Error(`Thumbnail ${thumbnailToken.type} not found`);
            }
            this.thumbnailUploadTokens.set(thumbnailToken.type, thumbnailToken);
        }

        for (const blockToken of uploadTokens.blockTokens) {
            if (!this.encryptedBlocks.has(blockToken.index)) {
                throw new Error(`Block ${blockToken.index} not found`);
            }
            this.blockUploadTokens.set(blockToken.index, blockToken);
        }
    }

    private initiateThumbnailUploads(onProgress?: (uploadedBytes: number) => void): void {
        for (const thumbnailToken of this.thumbnailUploadTokens.values()) {
            let encryptedThumbnail = this.encryptedThumbnails.get(thumbnailToken.type);
            if (!encryptedThumbnail) {
                continue;
            }

            this.encryptedThumbnails.delete(thumbnailToken.type);
            this.thumbnailUploadTokens.delete(thumbnailToken.type);

            const uploadKey = `thumbnail:${thumbnailToken.type}`;
            const uploadPromise = this.uploadThumbnail(thumbnailToken, encryptedThumbnail, onProgress).finally(() => {
                this.ongoingUploads.delete(uploadKey);

                // Help the garbage collector to clean up the memory.
                encryptedThumbnail = undefined;
            });
            // encryptAndUploadBlocks can throw before it awaits this promise,
            // for example on abort. Promise.race and Promise.all still get
            // the rejection.
            uploadPromise.catch(() => {});
            this.ongoingUploads.set(uploadKey, { uploadPromise });
        }
    }

    /**
     * Initiates uploads of up to `freeUploadSlots` blocks that have a token,
     * lowest index first.
     */
    private initiateBlockUploads(freeUploadSlots: number, onProgress?: (uploadedBytes: number) => void): void {
        const blockTokensToUpload = Array.from(this.blockUploadTokens.values())
            .sort((a, b) => a.index - b.index)
            .slice(0, freeUploadSlots);

        for (const blockToken of blockTokensToUpload) {
            let encryptedBlock = this.encryptedBlocks.get(blockToken.index);
            if (!encryptedBlock) {
                continue;
            }

            this.encryptedBlocks.delete(blockToken.index);
            this.blockUploadTokens.delete(blockToken.index);

            const uploadKey = `block:${blockToken.index}`;
            const uploadPromise = this.uploadBlock(blockToken, encryptedBlock, onProgress).finally(() => {
                this.ongoingUploads.delete(uploadKey);

                // Help the garbage collector to clean up the memory.
                encryptedBlock = undefined;
            });
            // encryptAndUploadBlocks can throw before it awaits this promise,
            // for example on abort. Promise.race and Promise.all still get
            // the rejection.
            uploadPromise.catch(() => {});
            this.ongoingUploads.set(uploadKey, { index: blockToken.index, uploadPromise });
        }
    }

    private async uploadThumbnail(
        uploadToken: { bareUrl: string; token: string },
        encryptedThumbnail: EncryptedThumbnail,
        onProgress?: (uploadedBytes: number) => void,
    ) {
        const logger = new LoggerWithPrefix(this.logger, `thumbnail type ${encryptedThumbnail.type}`);
        logger.info(`Upload started`);

        let attempt = 0;
        const { callback: progressCallback, rollback: rollbackProgress } = createProgressCallback(onProgress);

        while (true) {
            attempt++;
            try {
                logger.debug(`Uploading`);
                await this.apiService.uploadBlock(
                    uploadToken.bareUrl,
                    uploadToken.token,
                    encryptedThumbnail.encryptedData,
                    progressCallback,
                    this.abortController.signal,
                );
                this.uploadedThumbnails.push({
                    type: encryptedThumbnail.type,
                    hashPromise: encryptedThumbnail.hashPromise,
                    encryptedSize: encryptedThumbnail.encryptedSize,
                    originalSize: encryptedThumbnail.originalSize,
                });
                break;
            } catch (error: unknown) {
                // Do not retry or report anything if the upload was aborted.
                if (error instanceof AbortError || this.isUploadAborted) {
                    throw error;
                }

                rollbackProgress();

                // Note: We don't handle token expiration for thumbnails, because
                // the API requires the thumbnails to be requested with the first
                // upload block request. Thumbnails are tiny, so this edge case
                // should be very rare and considering it is the beginning of the
                // upload, the whole retry is cheap.

                // Upload can fail for various reasons, for example integrity
                // can fail due to bitflips. We want to retry and solve the issue
                // seamlessly for the user. We retry only once, because we don't
                // want to get stuck in a loop.
                if (attempt <= MAX_BLOCK_UPLOAD_RETRIES) {
                    logger.warn(`Upload failed #${attempt}, retrying: ${getErrorMessage(error)}`);
                    continue;
                }

                logger.error(`Upload failed`, error);
                await this.abortUpload(error);
                throw error;
            }
        }

        logger.info(`Uploaded`);
    }

    private async uploadBlock(
        uploadToken: { index: number; bareUrl: string; token: string },
        encryptedBlock: EncryptedBlock,
        onProgress?: (uploadedBytes: number) => void,
    ) {
        const logger = new LoggerWithPrefix(this.logger, `block ${uploadToken.index}`);
        logger.info(`Upload started`);

        let attempt = 0;
        const { callback: progressCallback, rollback: rollbackProgress } = createProgressCallback(onProgress);

        while (true) {
            if (this.isUploadAborted) {
                throw this.error || new AbortError();
            }

            attempt++;
            try {
                logger.debug(`Uploading`);
                await this.apiService.uploadBlock(
                    uploadToken.bareUrl,
                    uploadToken.token,
                    encryptedBlock.encryptedData,
                    progressCallback,
                    this.abortController.signal,
                );
                this.uploadedBlocks.push({
                    index: encryptedBlock.index,
                    hashPromise: encryptedBlock.hashPromise,
                    encryptedSize: encryptedBlock.encryptedSize,
                    originalSize: encryptedBlock.originalSize,
                });
                break;
            } catch (error: unknown) {
                // Do not retry or report anything if the upload was aborted.
                if (error instanceof AbortError || this.isUploadAborted) {
                    throw error;
                }

                rollbackProgress();

                if (error instanceof Error && error.name === 'TimeoutError') {
                    logger.warn(`Upload timeout, limiting upload capacity to 1 block`);
                    await this.limitUploadCapacity(uploadToken.index);
                    logger.warn(`Upload timeout, retrying`);
                    continue;
                }

                // The server can give up on a slow upload before the client
                // timeout is reached. Handle it the same way as the client
                // timeout, but count the attempts so a server that keeps
                // failing does not cause endless retries.
                if (isServerTimeoutError(error) && attempt <= MAX_BLOCK_UPLOAD_RETRIES) {
                    logger.warn(
                        `Upload failed #${attempt} with server timeout, limiting upload capacity to 1 block: ${getErrorMessage(error)}`,
                    );
                    await this.limitUploadCapacity(uploadToken.index);
                    logger.warn(`Upload server timeout, retrying`);
                    continue;
                }

                if (
                    (error instanceof APIHTTPError && error.statusCode === HTTPErrorCode.NOT_FOUND) ||
                    error instanceof NotFoundAPIError
                ) {
                    logger.warn(`Token expired, fetching new token and retrying`);
                    const uploadTokens = await this.apiService.requestBlockUpload(
                        this.revisionDraft.nodeRevisionUid,
                        this.revisionDraft.nodeKeys.signingKeys.addressId,
                        {
                            contentBlocks: [
                                {
                                    index: encryptedBlock.index,
                                    armoredSignature: encryptedBlock.armoredSignature,
                                    verificationToken: encryptedBlock.verificationToken,
                                },
                            ],
                        },
                    );
                    uploadToken = uploadTokens.blockTokens[0];
                    continue;
                }

                // Upload can fail for various reasons, for example integrity
                // can fail due to bitflips. We want to retry and solve the issue
                // seamlessly for the user. We retry only once, because we don't
                // want to get stuck in a loop.
                if (attempt <= MAX_BLOCK_UPLOAD_RETRIES) {
                    logger.warn(`Upload failed #${attempt}, retrying: ${getErrorMessage(error)}`);
                    continue;
                }

                logger.error(`Upload failed`, error);
                await this.abortUpload(error);
                throw error;
            }
        }

        logger.info(`Uploaded`);
    }

    private async limitUploadCapacity(index: number) {
        this.maxUploadingBlocks = 1;

        // This ensures that when the upload is downscaled, all ongoing block
        // uploads are waiting for their turn one by one.
        try {
            await waitForCondition(() => {
                const ongoingIndexes = Array.from(this.ongoingUploads.values())
                    .map(({ index: ongoingIndex }) => ongoingIndex)
                    .filter((ongoingIndex) => ongoingIndex !== undefined);
                ongoingIndexes.sort((a, b) => a - b);
                return ongoingIndexes[0] === index;
            }, this.abortController.signal);
        } catch (error: unknown) {
            if (error instanceof AbortError) {
                return;
            }
            throw error;
        }
    }

    private async waitForBufferCapacity() {
        if (this.encryptedBlocks.size >= MAX_BUFFERED_BLOCKS) {
            try {
                await waitForCondition(
                    () => this.encryptedBlocks.size < MAX_BUFFERED_BLOCKS,
                    this.abortController.signal,
                );
            } catch (error: unknown) {
                if (error instanceof AbortError) {
                    return;
                }
                throw error;
            }
        }
    }

    private async waitForUploadCapacityAndBufferedBlocks() {
        while (this.ongoingUploads.size >= this.maxUploadingBlocks) {
            await Promise.race(this.ongoingUploads.values().map(({ uploadPromise }) => uploadPromise));
        }
        try {
            await waitForCondition(
                () => this.encryptedBlocks.size > 0 || this.encryptionFinished,
                this.abortController.signal,
            );
        } catch (error: unknown) {
            if (error instanceof AbortError) {
                return;
            }
            throw error;
        }
    }

    protected verifyIntegrity(
        thumbnails: Thumbnail[],
        digests: { sha1: string },
    ): {
        checksumVerified: boolean;
    } {
        const { expectedSize } = this.metadata;

        // When the size isn't known upfront, we cannot assert an expected
        // block count or byte total against anything - only that at least
        // one block/thumbnail was uploaded and, when provided, that the
        // content hash matches.
        if (expectedSize !== null) {
            const expectedBlockCount =
                Math.ceil(expectedSize / FILE_CHUNK_SIZE) + (thumbnails ? thumbnails?.length : 0);
            if (this.uploadedBlockCount !== expectedBlockCount) {
                throw new IntegrityError(c('Error').t`Some file parts failed to upload. Please try again.`, {
                    uploadedBlockCount: this.uploadedBlockCount,
                    expectedBlockCount,
                });
            }
            if (this.uploadedOriginalFileSize !== expectedSize) {
                throw new IntegrityError(c('Error').t`Some file data failed to upload. Please try again.`, {
                    uploadedOriginalFileSize: this.uploadedOriginalFileSize,
                    expectedFileSize: expectedSize,
                });
            }
        } else if (this.uploadedBlockCount === 0) {
            throw new IntegrityError(c('Error').t`No file data was received. Please try again.`, {
                uploadedBlockCount: this.uploadedBlockCount,
                expectedBlockCount: undefined,
            });
        }
        if (this.metadata.expectedSha1 && digests.sha1 !== this.metadata.expectedSha1) {
            throw new IntegrityError(c('Error').t`The uploaded file does not match the original. Please try again.`, {
                uploadedSha1: digests.sha1,
                expectedSha1: this.metadata.expectedSha1,
            });
        }
        return {
            checksumVerified: !!(this.metadata.expectedSha1 && digests.sha1 === this.metadata.expectedSha1),
        };
    }

    /**
     * Check if the encryption is fully finished.
     * This means that all blocks and thumbnails have been encrypted and
     * requested to be uploaded, and there are no more blocks or thumbnails
     * to encrypt and upload.
     */
    private get isEncryptionFullyFinished(): boolean {
        return this.encryptionFinished && this.encryptedBlocks.size === 0 && this.encryptedThumbnails.size === 0;
    }

    private get uploadedBlockCount(): number {
        return this.uploadedBlocks.length + this.uploadedThumbnails.length;
    }

    /**
     * Actual total of uploaded block bytes, and the file size to report to
     * the server: `verifyIntegrity` (called earlier in `commitFile`) already
     * guarantees this equals `metadata.expectedSize` whenever that was
     * declared, so this value alone is correct whether the size was known
     * upfront or not.
     */
    protected get uploadedOriginalFileSize(): number {
        return this.uploadedBlocks.reduce((sum, { originalSize }) => sum + originalSize, 0);
    }

    protected get uploadedBlockSizes(): number[] {
        const uploadedBlocks = Array.from(this.uploadedBlocks.values());
        uploadedBlocks.sort((a, b) => a.index - b.index);
        return uploadedBlocks.map((block) => block.originalSize);
    }

    protected async getManifest(): Promise<Uint8Array<ArrayBuffer>> {
        this.uploadedThumbnails.sort((a, b) => a.type - b.type);
        this.uploadedBlocks.sort((a, b) => a.index - b.index);
        const hashes = [
            ...(await Promise.all(this.uploadedThumbnails.map(({ hashPromise }) => hashPromise))),
            ...(await Promise.all(this.uploadedBlocks.map(({ hashPromise }) => hashPromise))),
        ];
        return mergeUint8Arrays(hashes);
    }

    private async abortUpload(error: unknown) {
        if (this.isUploadAborted) {
            return;
        }
        this.error = error;
        this.abortController.abort(error);
    }

    private get isUploadAborted(): boolean {
        return !!this.error || this.abortController.signal.aborted;
    }
}
