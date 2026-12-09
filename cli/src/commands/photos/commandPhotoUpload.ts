import {
    Logger,
    NodeEntity,
    NodeType,
    PhotoDuplicateMatchType,
    PhotoDuplicateStatus,
    ValidationError,
} from '@protontech/drive-sdk';
import { generateAdditionalPhotoNodeMetadata } from '@protontech/drive-sdk/additionalNodeMetadata';
import { ProtonDrivePhotosClient } from '@protontech/drive-sdk/protonDrivePhotosClient';

import { type ActionArgs, type Command, Options } from '../../cli';
import type { CliMetrics } from '../../telemetry';
import { createUploadProgressCallback, getFileMetadata } from '../fileSystem/commandFileSystemUpload';
import { getLocalFileMediaType } from '../fileSystem/mediaType';
import { showUpsellWhenInsufficientQuota } from '../fileSystem/storageQuotaUpsell';
import {
    ConflictChoice,
    ConflictTargetKind,
    getConflictChoicesHelp,
    TransferConflictResolver,
} from '../fileSystem/transferConflictResolver';
import { createTransferProgress, TransferProgressInterface } from '../fileSystem/transferProgress';
import { type QueueItemFile, UploadQueue } from '../fileSystem/transferQueue';
import { TransferSummary } from '../fileSystem/transferSummary';

type PhotosUploadContext = {
    logger: Logger;
    photosSdk: ProtonDrivePhotosClient;
    volumeRootFolder: NodeEntity;
    json: boolean;
    skipThumbnails: boolean;
    duplicateMatchTypes: PhotoDuplicateMatchType[];
    progress?: TransferProgressInterface;
    uploadQueue: UploadQueue;
    conflictResolver: TransferConflictResolver;
    metrics?: CliMetrics;
};

const PHOTO_FILE_CONFLICT_STRATEGIES = [ConflictChoice.Rename, ConflictChoice.Skip];

export class CommandPhotoUpload implements Command {
    group = 'photo';
    name = 'upload';
    help =
        'Uploads photos from local files and folders to My Photos. Folder structure is flattened. It prompts for conflict resolution unless a strategy option is set.';
    args = ['localPath...'];
    options: Options = {
        'conflict-strategy': {
            type: 'string',
            short: 'c',
            default: '',
            allowedValues: getConflictChoicesHelp(PHOTO_FILE_CONFLICT_STRATEGIES),
            help: 'Conflict strategy applied to duplicate photos.',
        },
        'match-types': {
            type: 'string',
            short: 'm',
            default: PhotoDuplicateMatchType.Timeline,
            allowedValues: [
                {
                    value: PhotoDuplicateMatchType.Timeline,
                    help: 'Active photos, matched by name and content. Unfinished uploads are ignored.',
                },
                {
                    value: PhotoDuplicateMatchType.Removed,
                    help: 'Trashed and deleted photos, matched by name and content.',
                },
            ],
            help: 'Comma-separated kinds of existing photos that count as duplicates.',
        },
    };

    async action({
        config,
        logger,
        photosSdk,
        metrics,
        args: localSources,
        options: { json, 'conflict-strategy': conflictStrategy, 'match-types': matchTypesOption },
    }: ActionArgs) {
        if (localSources.length === 0) {
            throw new ValidationError('At least one local source path is required');
        }

        if (localSources.some((p) => !p.trim())) {
            throw new ValidationError('Local source paths must not be empty');
        }

        const duplicateMatchTypes = parseMatchTypes(matchTypesOption);

        const volumeRootFolder = await photosSdk.getMyPhotosRootFolder();

        const summary = new TransferSummary('upload');
        const progress = json ? undefined : createTransferProgress(() => summary.formatProgressLine());

        const conflictResolver = new TransferConflictResolver(logger, {
            fileStrategyChoices: PHOTO_FILE_CONFLICT_STRATEGIES,
            folderStrategyChoices: [],
            forcedFileStrategy: conflictStrategy,
            disableInteractiveResolution: json,
            onInteractivePromptBegin: () => progress?.pause(),
            onInteractivePromptEnd: () => progress?.resume(),
        });

        const uploadQueue = new UploadQueue(logger, summary, {
            onDirectory: async (item) => {
                await ctx.uploadQueue.enqueueLocalDirectoryChildren(item.localPath, volumeRootFolder);
                return undefined;
            },
            startFile: async (item) => {
                const mediaType = getLocalFileMediaType(ctx.logger, item.localPath);
                if (!isPhotoMediaType(mediaType)) {
                    return false;
                }
                return await this.uploadPhoto(ctx, item, mediaType);
            },
        });

        const ctx: PhotosUploadContext = {
            logger,
            photosSdk,
            volumeRootFolder,
            json,
            // Do not allow skipping thumbnails for photo timeline as the product is not usable without them.
            skipThumbnails: false,
            duplicateMatchTypes,
            progress,
            uploadQueue,
            conflictResolver,
            metrics,
        };

        try {
            await ctx.uploadQueue.enqueueLocalPaths(localSources, volumeRootFolder);
            await ctx.uploadQueue.processQueue();
        } finally {
            progress?.dispose();
            summary.print({ json });
        }

        if (summary.failureCount > 0) {
            showUpsellWhenInsufficientQuota(config, summary, { json });
            throw new ValidationError(`${summary.failureCount} item(s) failed to upload`);
        }
    }

    private async uploadPhoto(
        ctx: PhotosUploadContext,
        item: QueueItemFile<{ parentNode: NodeEntity }>,
        mediaType: string,
    ): Promise<number | false> {
        const { file, metadata, thumbnails } = await getFileMetadata(ctx, item, mediaType, (file) =>
            generateAdditionalPhotoNodeMetadata(file, mediaType, undefined, ctx.logger),
        );

        let name = item.baseName;

        while (true) {
            let isDuplicate = false;
            const results = ctx.photosSdk.findPhotoDuplicates(
                [{ queryId: name, name }],
                ctx.duplicateMatchTypes,
                () => Promise.resolve(metadata.expectedSha1),
            );
            for await (const result of results) {
                if (result.status === PhotoDuplicateStatus.Error) {
                    throw result.error;
                }
                isDuplicate =
                    result.status === PhotoDuplicateStatus.Duplicate &&
                    result.matches.some(
                        (match) => !(match.type === PhotoDuplicateMatchType.Timeline && match.isUnfinishedUpload),
                    );
            }
            if (isDuplicate) {
                const choice = await ctx.conflictResolver.resolve(item.baseName, ConflictTargetKind.File);
                switch (choice) {
                    case ConflictChoice.Skip:
                        return false;
                    case ConflictChoice.Rename:
                        name = await ctx.photosSdk.getAvailableName(ctx.volumeRootFolder, name, NodeType.Photo);
                        continue;
                    default:
                        throw new ValidationError(`Unexpected conflict choice: ${choice}`);
                }
            }

            const progressTracker = ctx.progress?.trackItem(item.baseName, file.size);

            try {
                const uploader = await ctx.photosSdk.getFileUploader(name, metadata);
                const controller = await uploader.uploadFromStream(
                    file.stream(),
                    thumbnails,
                    createUploadProgressCallback(file.size, progressTracker),
                );

                await controller.completion();
                ctx.metrics?.reportUploadVerifierAttempt();
                return file.size;
            } finally {
                progressTracker?.onFinished();
            }
        }
    }
}

function parseMatchTypes(value: string): PhotoDuplicateMatchType[] {
    const allowedValues: string[] = Object.values(PhotoDuplicateMatchType);
    const parts = value
        .split(',')
        .map((part) => part.trim().toLowerCase())
        .filter(Boolean);
    for (const part of parts) {
        if (!allowedValues.includes(part)) {
            throw new ValidationError(
                `Invalid match type "${part}". Use a comma-separated list of: ${allowedValues.join(', ')}`,
            );
        }
    }
    if (parts.length === 0) {
        throw new ValidationError('At least one match type is required');
    }
    return parts as PhotoDuplicateMatchType[];
}

function isPhotoMediaType(mediaType: string): boolean {
    return mediaType.startsWith('image/') || mediaType.startsWith('video/');
}
