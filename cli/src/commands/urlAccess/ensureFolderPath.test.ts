import {
    MemberRole,
    NodeEntity,
    NodeType,
    NodeWithSameNameExistsValidationError,
    ValidationError,
} from '@protontech/drive-sdk';

import { ensureFolderPath, FolderPathClient } from './ensureFolderPath';

const author = { ok: true as const, value: 'a@b.c' };

function node(name: string, uid: string, type = NodeType.Folder): NodeEntity {
    return {
        uid,
        name: { ok: true, value: name },
        type,
        keyAuthor: author,
        nameAuthor: author,
        directRole: MemberRole.Editor,
        ownedBy: {},
        isShared: false,
        isSharedByUrl: false,
        creationTime: new Date(),
        modificationTime: new Date(),
        treeEventScopeId: 'scope',
    };
}

/** In-memory folder tree keyed by parent uid. */
function createClient(tree: Record<string, NodeEntity[]>) {
    let nextId = 0;
    const client = {
        iterateFolderChildren: jest.fn(async function* (parent: NodeEntity | string) {
            const uid = typeof parent === 'string' ? parent : parent.uid;
            for (const child of tree[uid] ?? []) {
                yield child;
            }
        }),
        createFolder: jest.fn(async (parent: NodeEntity | string, name: string) => {
            const uid = typeof parent === 'string' ? parent : parent.uid;
            const created = node(name, `new-${nextId++}`);
            tree[uid] = [...(tree[uid] ?? []), created];
            return created;
        }),
        getNode: jest.fn(),
    };
    return client;
}

describe('ensureFolderPath', () => {
    const root = node('root', 'root');

    it.each(['/', '', '.', '//'])('returns the root for "%s"', async (remotePath) => {
        const client = createClient({});
        await expect(ensureFolderPath(client as unknown as FolderPathClient, root, remotePath)).resolves.toBe(root);
        expect(client.createFolder).not.toHaveBeenCalled();
    });

    it('resolves an existing nested path without creating anything', async () => {
        const host = node('host', 'host');
        const daily = node('daily', 'daily');
        const client = createClient({ root: [node('other', 'other'), host], host: [daily] });

        const result = await ensureFolderPath(client as unknown as FolderPathClient, root, '/host/daily/');

        expect(result).toBe(daily);
        expect(client.createFolder).not.toHaveBeenCalled();
    });

    it('creates missing folders like mkdir -p', async () => {
        const host = node('host', 'host');
        const client = createClient({ root: [host] });

        const result = await ensureFolderPath(client as unknown as FolderPathClient, root, 'host/2026/12');

        expect(client.createFolder).toHaveBeenNthCalledWith(1, host, '2026');
        expect(client.createFolder).toHaveBeenNthCalledWith(2, expect.objectContaining({ uid: 'new-0' }), '12');
        expect(result.name).toEqual({ ok: true, value: '12' });
    });

    it('treats an escaped slash as part of the name', async () => {
        const client = createClient({});

        await ensureFolderPath(client as unknown as FolderPathClient, root, 'a\\/b');

        expect(client.createFolder).toHaveBeenCalledTimes(1);
        expect(client.createFolder).toHaveBeenCalledWith(root, 'a/b');
    });

    it('fails when a path segment is a file', async () => {
        const client = createClient({ root: [node('host', 'host', NodeType.File)] });

        await expect(ensureFolderPath(client as unknown as FolderPathClient, root, '/host/daily')).rejects.toThrow(
            'exists but is not a folder',
        );
        expect(client.createFolder).not.toHaveBeenCalled();
    });

    it('rejects ".."', async () => {
        const client = createClient({});

        await expect(ensureFolderPath(client as unknown as FolderPathClient, root, '/host/../x')).rejects.toThrow(
            ValidationError,
        );
    });

    it('uses the folder another run created between listing and creating', async () => {
        const raced = node('host', 'raced');
        const client = createClient({});
        client.createFolder.mockRejectedValueOnce(new NodeWithSameNameExistsValidationError('exists', 2500, 'raced'));
        client.getNode.mockResolvedValueOnce(raced);

        await expect(ensureFolderPath(client as unknown as FolderPathClient, root, '/host')).resolves.toBe(raced);
        expect(client.getNode).toHaveBeenCalledWith('raced');
    });

    it('fails when the raced item is a file', async () => {
        const client = createClient({});
        client.createFolder.mockRejectedValueOnce(new NodeWithSameNameExistsValidationError('exists', 2500, 'raced'));
        client.getNode.mockResolvedValueOnce(node('host', 'raced', NodeType.File));

        await expect(ensureFolderPath(client as unknown as FolderPathClient, root, '/host')).rejects.toThrow(
            'exists but is not a folder',
        );
    });
});
