import { lstat } from 'node:fs/promises';

import { MemberRole, NodeEntity, NodeType, ValidationError } from '@protontech/drive-sdk';

import { type ActionArgs, type Command, Options, type Paths, readPasswordLine } from '../../cli';
import { runUpload } from '../fileSystem/commandFileSystemUpload';
import { resolveLocalPaths } from '../fileSystem/localPath';
import { ConflictChoice, getConflictChoicesHelp } from '../fileSystem/transferConflictResolver';
import { ensureFolderPath } from './ensureFolderPath';
import { PASSWORD_ENV, readUrlAccessSecrets } from './urlAccessSecrets';

// No "replace" (trash the remote copy): URL access cannot trash, and it can
// delete only nodes created in the same session within the last hour.
const FILE_CONFLICT_STRATEGIES = [ConflictChoice.Rename, ConflictChoice.Skip, ConflictChoice.CreateNewRevision];
const FOLDER_CONFLICT_STRATEGIES = [ConflictChoice.Merge, ConflictChoice.Rename, ConflictChoice.Skip];

/**
 * Code the `drive/urls/{token}/auth` endpoint returns (HTTP 422, "Invalid SRP
 * parameter") when the link password check fails. WebClients' public-link
 * session treats it the same way (`ERROR_CODE_INVALID_SRP_PARAMS`).
 */
const LINK_PASSWORD_REJECTED_CODE = 2026;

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
        'secrets-file': {
            type: 'string',
            short: 's',
            default: '',
            help: 'File with the link on the first line and the custom password on the second. Must be chmod 600.',
        },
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
 * Signed in, the SDK would sign uploads with the account's address key
 * instead of anonymously. A backup machine should hold only the link, never
 * account credentials.
 */
export function assertSignedOut(auth: { isLoggedIn(): boolean }): void {
    if (auth.isLoggedIn()) {
        throw new ValidationError(
            'url-access upload runs only while no account is signed in, so uploads stay anonymous. Sign out with "auth logout" first.',
        );
    }
}

export async function authenticateLink(paths: Pick<Paths, 'authPublicLinkSession'>, url: string, password: string) {
    try {
        return await paths.authPublicLinkSession(url, password);
    } catch (error: unknown) {
        if (error instanceof ValidationError && error.code === LINK_PASSWORD_REJECTED_CODE) {
            throw new ValidationError(
                `The link password was rejected (server: ${error.message}). Check ${PASSWORD_ENV} or the secrets file, and the part of the link after #.`,
                error.code,
                { cause: error },
            );
        }
        throw error;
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
