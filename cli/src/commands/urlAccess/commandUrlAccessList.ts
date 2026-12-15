import { NodeType, ValidationError } from '@protontech/drive-sdk';

import { type ActionArgs, type Command, Options, printIterable, readPasswordLine } from '../../cli';
import { printNodeHuman } from '../fileSystem/commandFileSystemList';
import { readUrlAccessSecrets, SECRETS_FILE_OPTION } from './urlAccessSecrets';
import { assertSignedOut, authenticateLink } from './urlAccessSession';

export class CommandUrlAccessList implements Command {
    group = 'url-access';
    name = 'list';
    help =
        'Lists a folder shared by URL access, without signing in. Paths are inside the shared folder; use / for the shared folder itself. Reads the link like url-access upload.';
    args = ['path'];
    isPublicAction = true;
    options: Options = {
        type: {
            type: 'string',
            short: 't',
            default: '',
            allowedValues: Object.values(NodeType),
            help: 'Type of the node to filter by.',
        },
        'secrets-file': SECRETS_FILE_OPTION,
    };

    async action({
        auth,
        paths,
        args: [pathString],
        options: { json, type, 'secrets-file': secretsFile },
    }: ActionArgs) {
        const nodeType = type ? Object.entries(NodeType).find(([, value]) => value === type)?.[1] : undefined;
        if (type && !nodeType) {
            throw new ValidationError(`Invalid node type: ${type}`);
        }

        assertSignedOut(auth);

        const { url, password } = await readUrlAccessSecrets({
            secretsFile: secretsFile || undefined,
            interactive: !json,
            prompt: readPasswordLine,
        });
        const linkClient = await authenticateLink(paths, url, password);

        const node = await paths.getPublicLinkPath(pathString).getNode();
        if (node.type !== NodeType.Folder) {
            await printIterable([node], json, (node) => printNodeHuman(node));
            return;
        }

        const filterOptions = nodeType ? { type: nodeType } : undefined;
        const childrenIterator = linkClient.iterateFolderChildren(node, filterOptions);
        await printIterable(childrenIterator, json, (node) => printNodeHuman(node));
    }
}
