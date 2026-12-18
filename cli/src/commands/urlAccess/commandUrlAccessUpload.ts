import { lstat } from 'node:fs/promises';

import { MemberRole, NodeEntity, NodeType, ValidationError } from '@protontech/drive-sdk';

import { type ActionArgs, type Command, Options, readPasswordLine } from '../../cli';
import { runUpload } from '../fileSystem/commandFileSystemUpload';
import { resolveLocalPaths } from '../fileSystem/localPath';
import { ConflictChoice, getConflictChoicesHelp } from '../fileSystem/transferConflictResolver';
import { ensureFolderPath } from './ensureFolderPath';
import { readUrlAccessSecrets, SECRETS_FILE_OPTION } from './urlAccessSecrets';
import { assertSignedOut, authenticateLink } from './urlAccessSession';

// No "replace" (trash the remote copy): URL access cannot trash, and it can
// delete only nodes created in the same session within the last hour.
const FILE_CONFLICT_STRATEGIES = [ConflictChoice.Rename, ConflictChoice.Skip, ConflictChoice.CreateNewRevision];
const FOLDER_CONFLICT_STRATEGIES = [ConflictChoice.Merge, ConflictChoice.Rename, ConflictChoice.Skip];

export class CommandUrlAccessUpload implements Command {
    group = 'url-access';
    name = 'upload';
    help =
        'Uploads files and folders into a folder shared by URL access with editor rights, without signing in. Reads the link from PROTON_DRIVE_URL and its custom password from PROTON_DRIVE_URL_PASSWORD, from --secrets-file, or prompts for them. Refuses to run while an account is signed in, so uploads stay anonymous. Files with the same content are automatically skipped.';
    args = ['localPath...'];
    isPublicAction = true;
    options: Options = {
        'remote-path': {
            type: 'string',
            short: 'r',
            default: '/',
            help: 'Folder inside the shared folder to upload into. Missing folders are created.',
        },
        'secrets-file': SECRETS_FILE_OPTION,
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
        thumbnails: {
            type: 'boolean',
            default: false,
            help: 'Generate thumbnails for images (off by default).',
        },
    };

    async action({
        logger,
        auth,
        paths,
        metrics,
        args,
        options: {
            json,
            'remote-path': remotePath,
            'secrets-file': secretsFile,
            'file-conflict-strategy': fileConflictStrategy,
            'folder-conflict-strategy': folderConflictStrategy,
            thumbnails,
        },
    }: ActionArgs) {
        if (args.length < 1) {
            throw new ValidationError('At least one local source path is required');
        }
        if (args.some((p) => !p.trim())) {
            throw new ValidationError('Local source paths must not be empty');
        }

        assertSignedOut(auth);

        // Fail on a mistyped path before signing in to the link or creating
        // any remote folder.
        await assertLocalPathsExist(args);

        const { url, password } = await readUrlAccessSecrets({
            secretsFile: secretsFile || undefined,
            interactive: !json,
            prompt: readPasswordLine,
        });

        const linkClient = await authenticateLink(paths, url, password);
        const rootNode = await linkClient.getRootNode();
        assertUploadableRoot(rootNode);

        const parentNode = await ensureFolderPath(linkClient, rootNode, remotePath);
        logger.info(`Uploading ${args.length} item(s) to URL access folder`);

        const summary = await runUpload({
            logger,
            sdk: linkClient,
            metrics,
            json,
            skipThumbnails: !thumbnails,
            localSources: args,
            parentNode,
            fileStrategyChoices: FILE_CONFLICT_STRATEGIES,
            folderStrategyChoices: FOLDER_CONFLICT_STRATEGIES,
            fileConflictStrategy,
            folderConflictStrategy,
        });

        if (summary.failureCount > 0) {
            throw new ValidationError(`${summary.failureCount} item(s) failed to upload`);
        }
    }
}

/**
 * Checks that every local path exists, with the same `~` and glob expansion
 * the upload uses. Paths are reported as typed.
 */
export async function assertLocalPathsExist(localPaths: string[]): Promise<void> {
    for (const localPath of localPaths) {
        for (const absolutePath of await resolveLocalPaths(localPath)) {
            try {
                await lstat(absolutePath);
            } catch (error: unknown) {
                if ((error as NodeJS.ErrnoException).code === 'ENOENT') {
                    throw new ValidationError(`Local path not found: ${localPath}`);
                }
                throw error;
            }
        }
    }
}

export function assertUploadableRoot(rootNode: NodeEntity): void {
    if (rootNode.type !== NodeType.Folder) {
        throw new ValidationError('The link points to a file. Uploading needs a link to a folder.');
    }
    if (rootNode.directRole !== MemberRole.Editor && rootNode.directRole !== MemberRole.Admin) {
        throw new ValidationError(
            `The link grants "${rootNode.directRole}" access. Uploading needs a link with editor access.`,
        );
    }
}
