import { NodeEntity, ProtonDriveClient, ValidationError } from '@protontech/drive-sdk';
import { ProtonDrivePhotosClient } from '@protontech/drive-sdk/protonDrivePhotosClient';

import type { Manager } from '../events/manager';
import { Path, pathBasename, pathDirname, splitPathSegments } from './paths';

describe('Path trash resolution', () => {
    const uid = 'volumeId~nodeId';

    function trashedNode(nodeUid: string, name: string): NodeEntity {
        return {
            uid: nodeUid,
            name: { ok: true, value: name },
            treeEventScopeId: 'scopeId',
        } as unknown as NodeEntity;
    }

    function trashPath(segment: string, trashedNodes: NodeEntity[]): Path {
        const driveSdk = {
            iterateTrashedNodes: async function* () {
                yield* trashedNodes;
            },
        } as unknown as ProtonDriveClient;
        const eventsManager = {
            subscribeDriveScope: jest.fn(),
        } as unknown as Manager;
        return new Path(driveSdk, {} as ProtonDrivePhotosClient, `/trash/${segment}`, eventsManager);
    }

    it('resolves a trashed node by UID', async () => {
        // Arrange
        const expectedNode = trashedNode(uid, 'file.txt');
        const path = trashPath(uid, [trashedNode('volumeId~otherId', 'other.txt'), expectedNode]);

        // Act
        const node = await path.getNode();

        // Assert
        expect(node).toBe(expectedNode);
    });

    it('resolves a trashed node by name', async () => {
        // Arrange
        const expectedNode = trashedNode(uid, 'file.txt');
        const path = trashPath('file.txt', [trashedNode('volumeId~otherId', 'other.txt'), expectedNode]);

        // Act
        const node = await path.getNode();

        // Assert
        expect(node).toBe(expectedNode);
    });

    it('prefers a UID match over a name match', async () => {
        // Arrange
        const expectedNode = trashedNode(uid, 'file.txt');
        const path = trashPath(uid, [trashedNode('volumeId~otherId', uid), expectedNode]);

        // Act
        const node = await path.getNode();

        // Assert
        expect(node).toBe(expectedNode);
    });

    it('fails when no trashed node matches by UID or name', async () => {
        // Arrange
        const path = trashPath('missing', [trashedNode(uid, 'file.txt')]);

        // Act
        const result = path.getNode();

        // Assert
        await expect(result).rejects.toThrow(new ValidationError('Trashed node not found'));
    });
});

describe('pathDirname', () => {
    it('returns the parent path with slashes re-escaped in segment names', () => {
        expect(pathDirname('/my-files/foo\\/bar/baz')).toBe('/my-files/foo\\/bar');
    });
});

describe('pathBasename', () => {
    it('returns the last segment with escapes decoded', () => {
        expect(pathBasename('/my-files/foo\\/bar')).toBe('foo/bar');
    });
});

describe('splitPathSegments', () => {
    it('splits on unescaped slashes', () => {
        expect(splitPathSegments('/my-files/foo/bar')).toEqual(['', 'my-files', 'foo', 'bar']);
    });

    it('treats escaped slash as part of the segment name', () => {
        expect(splitPathSegments('/my-files/foo\\/bar/baz')).toEqual(['', 'my-files', 'foo/bar', 'baz']);
    });

    it('treats escaped backslash as a literal backslash', () => {
        expect(splitPathSegments('/my-files/foo\\bar')).toEqual(['', 'my-files', 'foo\\bar']);
    });

    it('leaves a trailing backslash literal when not escaping', () => {
        expect(splitPathSegments('/my-files/foo\\')).toEqual(['', 'my-files', 'foo\\']);
    });
});
