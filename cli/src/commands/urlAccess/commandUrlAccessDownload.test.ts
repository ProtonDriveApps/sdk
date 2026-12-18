jest.mock('../../cli', () => ({
    PathType: jest.requireActual('../../cli/paths').PathType,
    readPasswordLine: jest.fn(),
}));
jest.mock('../fileSystem/transferProgress', () => ({
    createTransferProgress: jest.fn(),
}));

import { PRESERVE_OPTION } from '../fileSystem/preserveTimestamps';
import { ConflictChoice } from '../fileSystem/transferConflictResolver';
import { CommandUrlAccessDownload } from './commandUrlAccessDownload';
import { SECRETS_FILE_OPTION } from './urlAccessSecrets';

function allowedValues(option: { allowedValues?: string[] | { value: string }[] }): string[] {
    return (option.allowedValues ?? []).map((v) => (typeof v === 'string' ? v : v.value));
}

describe('CommandUrlAccessDownload', () => {
    const command = new CommandUrlAccessDownload();

    it('runs without sign-in', () => {
        expect(command.isPublicAction).toBe(true);
    });

    it('takes remote paths and a local folder, and no secret as an argument', () => {
        expect(command.args).toEqual(['path...', 'localFolder']);
        expect(Object.keys(command.options)).not.toContain('url');
        expect(Object.keys(command.options)).not.toContain('password');
        expect(command.options['secrets-file']).toBe(SECRETS_FILE_OPTION);
    });

    it('offers the same conflict strategies as filesystem download', () => {
        expect(allowedValues(command.options['file-conflict-strategy'])).toEqual([
            ConflictChoice.Rename,
            ConflictChoice.DeleteLocal,
            ConflictChoice.Skip,
        ]);
        expect(allowedValues(command.options['folder-conflict-strategy'])).toEqual([
            ConflictChoice.Merge,
            ConflictChoice.Rename,
            ConflictChoice.DeleteLocal,
            ConflictChoice.Skip,
        ]);
    });

    it('defaults to strategies that never delete local data or prompt', () => {
        expect(command.options['file-conflict-strategy'].default).toBe(ConflictChoice.Rename);
        expect(command.options['folder-conflict-strategy'].default).toBe(ConflictChoice.Merge);
    });

    it('can preserve timestamps like filesystem download', () => {
        expect(command.options.preserve).toBe(PRESERVE_OPTION);
    });
});
