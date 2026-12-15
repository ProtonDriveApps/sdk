import { NodeType } from '@protontech/drive-sdk';

jest.mock('../../cli', () => ({
    PathType: jest.requireActual('../../cli/paths').PathType,
    printIterable: jest.fn(),
    readPasswordLine: jest.fn(),
}));

import { CommandUrlAccessList } from './commandUrlAccessList';
import { SECRETS_FILE_OPTION } from './urlAccessSecrets';

describe('CommandUrlAccessList', () => {
    const command = new CommandUrlAccessList();

    it('runs without sign-in', () => {
        expect(command.isPublicAction).toBe(true);
    });

    it('takes a path inside the shared folder and no secret as an argument', () => {
        expect(command.args).toEqual(['path']);
        expect(Object.keys(command.options)).not.toContain('url');
        expect(Object.keys(command.options)).not.toContain('password');
        expect(command.options['secrets-file']).toBe(SECRETS_FILE_OPTION);
    });

    it('filters by the same node types as filesystem list', () => {
        expect(command.options.type.allowedValues).toEqual(Object.values(NodeType));
    });
});
