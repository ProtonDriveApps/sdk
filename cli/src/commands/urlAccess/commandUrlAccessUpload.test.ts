import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';

import { MemberRole, NodeEntity, NodeType } from '@protontech/drive-sdk';

jest.mock('../../cli', () => ({
    PathType: jest.requireActual('../../cli/paths').PathType,
    readPasswordLine: jest.fn(),
}));
jest.mock('../fileSystem/commandFileSystemUpload', () => ({
    runUpload: jest.fn(),
}));

import { ConflictChoice } from '../fileSystem/transferConflictResolver';
import { assertLocalPathsExist, assertUploadableRoot, CommandUrlAccessUpload } from './commandUrlAccessUpload';

const author = { ok: true as const, value: 'a@b.c' };

function node(name: string, uid: string, type = NodeType.Folder, directRole = MemberRole.Editor): NodeEntity {
    return {
        uid,
        name: { ok: true, value: name },
        type,
        keyAuthor: author,
        nameAuthor: author,
        directRole,
        ownedBy: {},
        isShared: false,
        isSharedByUrl: true,
        creationTime: new Date(),
        modificationTime: new Date(),
        treeEventScopeId: 'scope',
    };
}

function allowedValues(option: { allowedValues?: string[] | { value: string }[] }): string[] {
    return (option.allowedValues ?? []).map((v) => (typeof v === 'string' ? v : v.value));
}

describe('CommandUrlAccessUpload', () => {
    const command = new CommandUrlAccessUpload();

    it('runs without sign-in', () => {
        expect(command.isPublicAction).toBe(true);
    });

    it('never offers trashing the remote copy', () => {
        expect(allowedValues(command.options['file-conflict-strategy'])).toEqual([
            ConflictChoice.Rename,
            ConflictChoice.Skip,
            ConflictChoice.CreateNewRevision,
        ]);
        expect(allowedValues(command.options['folder-conflict-strategy'])).toEqual([
            ConflictChoice.Merge,
            ConflictChoice.Rename,
            ConflictChoice.Skip,
        ]);
    });

    it('defaults to non-interactive strategies so unattended runs never prompt', () => {
        expect(command.options['file-conflict-strategy'].default).toBe(ConflictChoice.Rename);
        expect(command.options['folder-conflict-strategy'].default).toBe(ConflictChoice.Merge);
    });

    it('takes no secret as a command-line argument', () => {
        expect(command.args).toEqual(['localPath...']);
        expect(Object.keys(command.options)).not.toContain('url');
        expect(Object.keys(command.options)).not.toContain('password');
    });
});

describe('assertLocalPathsExist', () => {
    let dir: string;
    let fileA: string;

    beforeAll(async () => {
        dir = await mkdtemp(path.join(tmpdir(), 'url-access-upload-'));
        fileA = path.join(dir, 'a.age');
        await writeFile(fileA, 'a');
        await writeFile(path.join(dir, 'b.age'), 'b');
    });

    afterAll(async () => {
        await rm(dir, { recursive: true, force: true });
    });

    it('accepts existing files, including through a glob', async () => {
        await expect(assertLocalPathsExist([fileA, path.join(dir, '*.age')])).resolves.toBeUndefined();
    });

    it('reports a missing path as typed', async () => {
        await expect(assertLocalPathsExist([fileA, './somefile'])).rejects.toThrow('Local path not found: ./somefile');
    });

    it('reports a glob that matches nothing', async () => {
        await expect(assertLocalPathsExist([path.join(dir, '*.none')])).rejects.toThrow('No paths matched');
    });
});

describe('assertUploadableRoot', () => {
    it('accepts a folder with editor access', () => {
        expect(() => assertUploadableRoot(node('root', 'r'))).not.toThrow();
    });

    it('rejects a link to a file', () => {
        expect(() => assertUploadableRoot(node('f', 'r', NodeType.File))).toThrow('points to a file');
    });

    it('rejects viewer access', () => {
        expect(() => assertUploadableRoot(node('root', 'r', NodeType.Folder, MemberRole.Viewer))).toThrow(
            'editor access',
        );
    });
});
