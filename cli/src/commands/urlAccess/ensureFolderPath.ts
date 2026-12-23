import { NodeEntity, NodeType, NodeWithSameNameExistsValidationError, ValidationError } from '@protontech/drive-sdk';
import type { ProtonDrivePublicLinkClient } from '@protontech/drive-sdk/protonDrivePublicLinkClient';

import { splitPathSegments } from '../../cli/paths';

export type FolderPathClient = Pick<ProtonDrivePublicLinkClient, 'iterateFolderChildren' | 'createFolder' | 'getNode'>;

/**
 * Resolves `remotePath` inside the URL access root, creating missing folders
 * along the way (like `mkdir -p`). Returns the final folder.
 */
export async function ensureFolderPath(
    client: FolderPathClient,
    rootNode: NodeEntity,
    remotePath: string,
): Promise<NodeEntity> {
    let current = rootNode;
    for (const segment of splitPathSegments(remotePath)) {
        if (segment === '' || segment === '.') {
            continue;
        }
        if (segment === '..') {
            throw new ValidationError('Remote path must not contain ".."');
        }
        current =
            (await findChildFolder(client, current, segment)) ?? (await createChildFolder(client, current, segment));
    }
    return current;
}

async function findChildFolder(
    client: FolderPathClient,
    parent: NodeEntity,
    name: string,
): Promise<NodeEntity | undefined> {
    for await (const child of client.iterateFolderChildren(parent)) {
        if (child.name.ok && child.name.value === name) {
            if (child.type !== NodeType.Folder) {
                throw new ValidationError(`Remote path segment "${name}" exists but is not a folder`);
            }
            return child;
        }
    }
    return undefined;
}

async function createChildFolder(client: FolderPathClient, parent: NodeEntity, name: string): Promise<NodeEntity> {
    try {
        return await client.createFolder(parent, name);
    } catch (error: unknown) {
        // Another run created it between listing and creating.
        if (error instanceof NodeWithSameNameExistsValidationError && error.existingNodeUid) {
            const existing = await client.getNode(error.existingNodeUid);
            if (existing.type !== NodeType.Folder) {
                throw new ValidationError(`Remote path segment "${name}" exists but is not a folder`);
            }
            return existing;
        }
        throw error;
    }
}
