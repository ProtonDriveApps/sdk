import { ValidationError } from '@protontech/drive-sdk';
import { makeNodeUidFromRevisionUid } from '@protontech/drive-sdk/internal/uids';

import { type ActionArgs, type Command, Options, readPasswordLine } from '../../cli';
import {
    createLocalFolder,
    type DownloadContext,
    downloadRemoteFile,
    ensureDirectory,
} from '../fileSystem/downloadOperations';
import { assertValidDownloadRoot } from '../fileSystem/downloadPathValidation';
import { resolveLocalPaths } from '../fileSystem/localPath';
import { PRESERVE_OPTION, shouldPreserveTimestamps, TimestampPreserver } from '../fileSystem/preserveTimestamps';
import {
    ConflictChoice,
    getConflictChoicesHelp,
    TransferConflictResolver,
} from '../fileSystem/transferConflictResolver';
import { createTransferProgress } from '../fileSystem/transferProgress';
import { DownloadQueue } from '../fileSystem/transferQueue';
import { TransferSummary } from '../fileSystem/transferSummary';
import { readUrlAccessSecrets, SECRETS_FILE_OPTION } from './urlAccessSecrets';
import { assertSignedOut, authenticateLink } from './urlAccessSession';

const FILE_CONFLICT_STRATEGIES = [ConflictChoice.Rename, ConflictChoice.DeleteLocal, ConflictChoice.Skip];
const FOLDER_CONFLICT_STRATEGIES = [
    ConflictChoice.Merge,
    ConflictChoice.Rename,
    ConflictChoice.DeleteLocal,
    ConflictChoice.Skip,
];

export class CommandUrlAccessDownload implements Command {
    group = 'url-access';
    name = 'download';
    help =
        'Downloads files and folders from a folder shared by URL access, without signing in. Paths are inside the shared folder. Reads the link like url-access upload. Conflicts are resolved with rename for files and merge for folders unless a strategy option is set, so unattended restores never prompt. Proton Docs or Sheets will be skipped.';
    args = ['path...', 'localFolder'];
    isPublicAction = true;
    options: Options = {
        'file-conflict-strategy': {
            type: 'string',
            short: 'f',
            default: ConflictChoice.Rename,
            allowedValues: getConflictChoicesHelp(FILE_CONFLICT_STRATEGIES),
            help: 'Conflict strategy applied to files.',
        },
        'folder-conflict-strategy': {
            type: 'string',
            short: 'd',
            default: ConflictChoice.Merge,
            allowedValues: getConflictChoicesHelp(FOLDER_CONFLICT_STRATEGIES),
            help: 'Conflict strategy applied to folders.',
        },
        preserve: PRESERVE_OPTION,
        'secrets-file': SECRETS_FILE_OPTION,
    };

    async action({
        logger,
        auth,
        paths,
        metrics,
        args,
        options: {
            json,
            'file-conflict-strategy': fileConflictStrategy,
            'folder-conflict-strategy': folderConflictStrategy,
            preserve,
            'secrets-file': secretsFile,
        },
    }: ActionArgs) {
        const remotePathStrings = args.slice(0, -1);
        const localFolder = args[args.length - 1]!;

        if (remotePathStrings.length === 0) {
            throw new ValidationError('At least one remote path and a local folder are required');
        }

        const preserveTimestamps = shouldPreserveTimestamps(preserve);

        assertSignedOut(auth);

        const resolvedLocalPaths = await resolveLocalPaths(localFolder);
        if (resolvedLocalPaths.length !== 1) {
            throw new ValidationError('Expected exactly one local path');
        }
        const downloadRoot = assertValidDownloadRoot(resolvedLocalPaths[0]);

        const { url, password } = await readUrlAccessSecrets({
            secretsFile: secretsFile || undefined,
            interactive: !json,
            prompt: readPasswordLine,
        });
        const linkClient = await authenticateLink(paths, url, password);

        await ensureDirectory(downloadRoot);

        const summary = new TransferSummary('download');
        const progress = json ? undefined : createTransferProgress(() => summary.formatProgressLine());

        const conflictResolver = new TransferConflictResolver(logger, {
            fileStrategyChoices: FILE_CONFLICT_STRATEGIES,
            folderStrategyChoices: FOLDER_CONFLICT_STRATEGIES,
            forcedFileStrategy: fileConflictStrategy,
            forcedFolderStrategy: folderConflictStrategy,
            disableInteractiveResolution: json,
            onInteractivePromptBegin: () => progress?.pause(),
            onInteractivePromptEnd: () => progress?.resume(),
        });

        const ctx: DownloadContext = {
            logger,
            progress,
            conflictResolver,
            downloadRoot,
            metrics,
            // URL access downloads only the active revision, which is the one the queue enqueues.
            getFileRevisionDownloader: (revisionUid) => {
                const nodeUid = makeNodeUidFromRevisionUid(revisionUid);
                return linkClient.getFileDownloader(nodeUid);
            },
            timestampPreserver: preserveTimestamps ? new TimestampPreserver(logger) : undefined,
        };

        const downloadQueue = new DownloadQueue(logger, summary, linkClient, {
            onDirectory: async (item) => {
                const createdPath = await createLocalFolder(ctx, item);
                if (createdPath) {
                    await downloadQueue.enqueueRemoteFolderChildren(item.remoteNode, createdPath);
                    return true;
                }
                return false;
            },
            startFile: async (item) => {
                return await downloadRemoteFile(ctx, item);
            },
        });

        try {
            await downloadQueue.enqueueRemotePaths(remotePathStrings, downloadRoot, (pathString) =>
                paths.getPublicLinkPath(pathString).getNode(),
            );

            await downloadQueue.processQueue();
        } finally {
            progress?.dispose();
            summary.print({ json });
        }

        if (summary.failureCount > 0) {
            throw new ValidationError(`${summary.failureCount} item(s) failed to download`);
        }
    }
}
