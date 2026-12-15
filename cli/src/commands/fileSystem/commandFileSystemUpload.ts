import {
    Logger,
    NodeEntity,
    NodeType,
    NodeWithSameNameExistsValidationError,
    type ProtonDriveClient,
    Thumbnail,
    ValidationError,
} from '@protontech/drive-sdk';
import { generateAdditionalNodeMetadata } from '@protontech/drive-sdk/additionalNodeMetadata';

import { type ActionArgs, type Command, Options, PathType } from '../../cli';
import type { CliMetrics } from '../../telemetry';
import { getSha1 } from './digest';
import { generateThumbnails } from './generateThumbnails';
import { getLocalFileMediaType } from './mediaType';
import { showUpsellWhenInsufficientQuota } from './storageQuotaUpsell';
import {
    ConflictChoice,
    ConflictTargetKind,
    getConflictChoicesHelp,
    TransferConflictResolver,
} from './transferConflictResolver';
import { createTransferProgress, TransferProgressInterface, TransferProgressItem } from './transferProgress';
import { type QueueItemDirectory, type QueueItemFile, UploadQueue } from './transferQueue';
import { TransferSummary } from './transferSummary';

const SUPPORTED_REMOTE_PATH_TYPES = [PathType.MyFiles, PathType.Devices, PathType.SharedWithMe];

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
 * `fileSize` and `progressTracker`. The file size and progress tracker are
 * invisible to them and can be garbage collected as soon as the upload
 * completes.
 */
export function createUploadProgressCallback(
    fileSize: number,
    progressTracker?: TransferProgressItem,
): ((uploadedBytes: number) => void) | undefined {
    if (!progressTracker) {
        return;
    }

    return (uploadedBytes: number) => {
        // file.size is raw size while uploadedBytes is encrypted size.
        // Encrypted size will be a bit higher. It is enough to cap the
        // progress to 100%.
        if (uploadedBytes <= fileSize) {
            progressTracker.onProgress(uploadedBytes);
        }
    };
}

/**
 * Drive operations the upload needs. `ProtonDriveClient` provides all of them;
 * `ProtonDrivePublicLinkClient` (URL access) provides all but `trashNodes`.
 */
export type UploadTargetClient = Pick<
    ProtonDriveClient,
    'createFolder' | 'getNode' | 'getAvailableName' | 'getFileUploader' | 'getFileRevisionUploader'
> &
    Partial<Pick<ProtonDriveClient, 'trashNodes'>>;

export type RunUploadParams = {
    logger: Logger;
    sdk: UploadTargetClient;
    metrics?: CliMetrics;
    json: boolean;
    skipThumbnails: boolean;
    localSources: string[];
    parentNode: NodeEntity;
    fileStrategyChoices: readonly ConflictChoice[];
    folderStrategyChoices: readonly ConflictChoice[];
    fileConflictStrategy?: string;
    folderConflictStrategy?: string;
};

type UploadContext = {
    logger: Logger;
    sdk: UploadTargetClient;
    json: boolean;
    skipThumbnails: boolean;
    progress?: TransferProgressInterface;
    uploadQueue: UploadQueue;
    conflictResolver: TransferConflictResolver;
    metrics?: CliMetrics;
};

const FILE_CONFLICT_STRATEGIES = [
    ConflictChoice.CreateNewRevision,
    ConflictChoice.Rename,
    ConflictChoice.TrashRemote,
    ConflictChoice.Skip,
];
const FOLDER_CONFLICT_STRATEGIES = [
    ConflictChoice.Merge,
    ConflictChoice.Rename,
    ConflictChoice.TrashRemote,
    ConflictChoice.Skip,
];

export class CommandFileSystemUpload implements Command {
    group = 'filesystem';
    name = 'upload';
    help =
        'Uploads files and folders. It prompts for conflict resolution unless a strategy option is set. Files with the same content are automatically skipped.';
    args = ['localPath...', 'parentPath'];
    options: Options = {
        'file-conflict-strategy': {
            type: 'string',
            short: 'f',
            default: '',
            allowedValues: getConflictChoicesHelp(FILE_CONFLICT_STRATEGIES),
            help: 'Conflict strategy applied to files.',
        },
        'folder-conflict-strategy': {
            type: 'string',
            short: 'd',
            default: '',
            allowedValues: getConflictChoicesHelp(FOLDER_CONFLICT_STRATEGIES),
            help: 'Conflict strategy applied to folders.',
        },
        'skip-thumbnails': {
            type: 'boolean',
            short: 't',
            default: false,
            help: 'Skip generating thumbnails.',
        },
    };

    async action({
        config,
        logger,
        sdk,
        paths,
        metrics,
        args,
        options: {
            json,
            'file-conflict-strategy': fileConflictStrategy,
            'folder-conflict-strategy': folderConflictStrategy,
            'skip-thumbnails': skipThumbnails,
        },
    }: ActionArgs) {
        if (args.length < 2) {
            throw new ValidationError('At least one local source and a remote parent path are required');
        }

        const localSources = args.slice(0, -1);
        const parentPathString = args[args.length - 1]!;

        if (!parentPathString.trim()) {
            throw new ValidationError('Remote parent path must not be empty');
        }

        if (localSources.some((p) => !p.trim())) {
            throw new ValidationError('Local source paths must not be empty');
        }

        const parentNode = await paths.getNode(parentPathString, SUPPORTED_REMOTE_PATH_TYPES);

        const summary = await runUpload({
            logger,
            sdk,
            metrics,
            json,
            skipThumbnails,
            localSources,
            parentNode,
            fileStrategyChoices: FILE_CONFLICT_STRATEGIES,
            folderStrategyChoices: FOLDER_CONFLICT_STRATEGIES,
            fileConflictStrategy,
            folderConflictStrategy,
        });

        if (summary.failureCount > 0) {
            showUpsellWhenInsufficientQuota(config, summary, { json });
            throw new ValidationError(`${summary.failureCount} item(s) failed to upload`);
        }
    }
}

/**
 * Uploads local files and folders into `parentNode` and prints the summary.
 *
 * Shared with `url-access upload`, which passes a URL-access client as
 * `sdk`. Failures are counted in the returned summary, not thrown.
 */
export async function runUpload({
    logger,
    sdk,
    metrics,
    json,
    skipThumbnails,
    localSources,
    parentNode,
    fileStrategyChoices,
    folderStrategyChoices,
    fileConflictStrategy,
    folderConflictStrategy,
}: RunUploadParams): Promise<TransferSummary> {
    const summary = new TransferSummary('upload');
    const progress = json ? undefined : createTransferProgress(() => summary.formatProgressLine());

    const conflictResolver = new TransferConflictResolver(logger, {
        fileStrategyChoices,
        folderStrategyChoices,
        forcedFileStrategy: fileConflictStrategy,
        forcedFolderStrategy: folderConflictStrategy,
        disableInteractiveResolution: json,
        onInteractivePromptBegin: () => progress?.pause(),
        onInteractivePromptEnd: () => progress?.resume(),
    });

    const uploadQueue = new UploadQueue(logger, summary, {
        onDirectory: async (item) => {
            const pending = await createFolder(ctx, item);
            if (pending) {
                await ctx.uploadQueue.enqueueLocalDirectoryChildren(item.localPath, pending.node);
                return true;
            }
            return false;
        },
        startFile: async (item) => {
            return await uploadFile(ctx, item);
        },
    });

    const ctx: UploadContext = {
        logger,
        sdk,
        json,
        skipThumbnails,
        progress,
        uploadQueue,
        conflictResolver,
        metrics,
    };

    try {
        await ctx.uploadQueue.enqueueLocalPaths(localSources, parentNode);
        await ctx.uploadQueue.processQueue();
    } finally {
        progress?.dispose();
        summary.print({ json });
    }

    return summary;
}

async function createFolder(
    ctx: UploadContext,
    item: QueueItemDirectory<{ parentNode: NodeEntity }>,
): Promise<{ node: NodeEntity } | undefined> {
    let name = item.baseName;

    while (true) {
        try {
            const createdFolder = await ctx.sdk.createFolder(item.parentNode, name);
            return { node: createdFolder };
        } catch (error: unknown) {
            if (!(error instanceof NodeWithSameNameExistsValidationError)) {
                throw error;
            }
            const existingNodeUid = error.existingNodeUid;
            if (!existingNodeUid) {
                throw error;
            }

            const existingNode = await ctx.sdk.getNode(existingNodeUid);

            const choice = await ctx.conflictResolver.resolve(item.baseName, ConflictTargetKind.Folder);
            switch (choice) {
                case ConflictChoice.Skip:
                    return;
                case ConflictChoice.Merge:
                    return { node: existingNode };
                case ConflictChoice.TrashRemote:
                    await trashConflictingNode(ctx, existingNode);
                    continue;
                case ConflictChoice.Rename:
                    name = await ctx.sdk.getAvailableName(item.parentNode, item.baseName, NodeType.Folder);
                    continue;
                default:
                    throw new ValidationError(`Unexpected conflict choice: ${choice}`);
            }
        }
    }
}

async function uploadFile(
    ctx: UploadContext,
    item: QueueItemFile<{ parentNode: NodeEntity }>,
): Promise<number | false> {
    const { file, metadata, thumbnails } = await getFileMetadata(
        ctx,
        item,
        getLocalFileMediaType(ctx.logger, item.localPath),
    );

    let name = item.baseName;
    let newRevisionForNodeUid: string | undefined;

    while (true) {
        const progressTracker = ctx.progress?.trackItem(item.baseName, file.size);
        const stream = file.stream();

        try {
            const uploader = newRevisionForNodeUid
                ? await ctx.sdk.getFileRevisionUploader(newRevisionForNodeUid, metadata)
                : await ctx.sdk.getFileUploader(item.parentNode, name, metadata);

            const controller = await uploader.uploadFromStream(
                stream,
                thumbnails,
                createUploadProgressCallback(file.size, progressTracker),
            );

            await controller.completion();
            ctx.metrics?.reportUploadVerifierAttempt();
            return file.size;
        } catch (error: unknown) {
            if (!(error instanceof NodeWithSameNameExistsValidationError)) {
                throw error;
            }
            const existingNodeUid = error.existingNodeUid;
            if (!existingNodeUid) {
                throw error;
            }
            const existingNode = await ctx.sdk.getNode(existingNodeUid);

            // If the existing node is already the same file, automatically skip the upload.
            const existingSha1 = existingNode.activeRevision?.claimedDigests?.sha1;
            if (existingSha1 === metadata.expectedSha1) {
                return false;
            }

            const choice = await ctx.conflictResolver.resolve(item.baseName, ConflictTargetKind.File);
            switch (choice) {
                case ConflictChoice.Skip:
                    return false;
                case ConflictChoice.CreateNewRevision:
                    newRevisionForNodeUid = existingNodeUid;
                    break;
                case ConflictChoice.TrashRemote:
                    await trashConflictingNode(ctx, existingNode);
                    break;
                case ConflictChoice.Rename:
                    name = await ctx.sdk.getAvailableName(item.parentNode, item.baseName, NodeType.File);
                    break;
                default:
                    throw new ValidationError(`Unexpected conflict choice: ${choice}`);
            }
        } finally {
            progressTracker?.onFinished();
            await cancelUnconsumedStream(ctx.logger, stream);
        }
    }
}

async function trashConflictingNode(ctx: UploadContext, node: NodeEntity): Promise<void> {
    if (!ctx.sdk.trashNodes) {
        throw new ValidationError('Trashing is not supported for this upload target');
    }
    for await (const result of ctx.sdk.trashNodes([node])) {
        if (!result.ok) {
            throw result.error;
        }
    }
}

export async function getFileMetadata(
    ctx: {
        skipThumbnails: boolean;
        logger: Logger;
    },
    item: QueueItemFile<{ parentNode: NodeEntity }>,
    mediaType: string,
    additionalMetadataCallback = async (file: Bun.BunFile) =>
        generateAdditionalNodeMetadata(file, mediaType, undefined, ctx.logger),
) {
    const expectedSha1 = await getSha1(item.localPath);
    const file = Bun.file(item.localPath);
    const metadata = {
        mediaType,
        expectedSize: file.size,
        expectedSha1,
        modificationTime: file.lastModified && file.lastModified !== 0 ? new Date(file.lastModified) : undefined,
        ...(await additionalMetadataCallback(file)),
    };

    let thumbnails: Thumbnail[] = [];
    if (!ctx.skipThumbnails) {
        try {
            thumbnails = await generateThumbnails(metadata.mediaType || '', item.localPath);
        } catch (error: unknown) {
            const message = error instanceof Error ? error.message : String(error);
            throw new ValidationError(
                `Failed to generate thumbnails (use --skip-thumbnails to upload without thumbnails): ${message}`,
                undefined,
                { cause: error },
            );
        }
    }

    return {
        file,
        metadata,
        thumbnails,
    };
}

/**
 * Cancels the stream if the upload did not consume it, for example when the
 * file was skipped due to a conflict or the upload failed before reading it.
 * Without this, the open file handle is held until garbage collection.
 *
 * A locked stream is still owned by the SDK reader, which is responsible
 * for releasing it.
 */
export async function cancelUnconsumedStream(logger: Logger, stream: ReadableStream): Promise<void> {
    if (stream.locked) {
        return;
    }
    try {
        await stream.cancel();
    } catch (error: unknown) {
        logger.warn(`Failed to close local file: ${error instanceof Error ? error.message : String(error)}`);
    }
}
