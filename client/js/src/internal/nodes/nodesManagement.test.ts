import { NodeWithSameNameExistsValidationError, ValidationError } from '../../errors';
import { NodeResult, NodeType } from '../../interface';
import { NodeAPIService } from './apiService';
import { NodesCryptoCache } from './cryptoCache';
import { NodesCryptoService } from './cryptoService';
import { NodeOutOfSyncError } from './errors';
import { DecryptedNode } from './interface';
import { NodesAccess } from './nodesAccess';
import { NodesManagement } from './nodesManagement';

describe('NodesManagement', () => {
    let apiService: NodeAPIService;
    let cryptoCache: NodesCryptoCache;
    let cryptoService: NodesCryptoService;
    let nodesAccess: NodesAccess;
    let management: NodesManagement;

    let nodes: { [uid: string]: DecryptedNode };

    beforeEach(() => {
        nodes = {
            nodeUid: {
                uid: 'nodeUid',
                parentUid: 'parentUid',
                name: { ok: true, value: 'old name' },
                keyAuthor: { ok: true, value: 'keyAauthor' },
                nameAuthor: { ok: true, value: 'nameAuthor' },
                hash: 'hash',
                mediaType: 'mediaType',
            } as DecryptedNode,
            anonymousNodeUid: {
                uid: 'anonymousNodeUid',
                parentUid: 'parentUid',
                name: { ok: true, value: 'old name' },
                keyAuthor: { ok: true, value: null },
                nameAuthor: { ok: true, value: 'nameAuthor' },
                hash: 'hash',
                mediaType: 'mediaType',
            } as DecryptedNode,
            parentUid: {
                uid: 'parentUid',
                name: { ok: true, value: 'parent' },
            } as DecryptedNode,
            newParentUid: {
                uid: 'newParentUid',
                name: { ok: true, value: 'new parent' },
            } as DecryptedNode,
        };

        // @ts-expect-error No need to implement all methods for mocking
        apiService = {
            renameNode: jest.fn(),
            moveNode: jest.fn(),
            copyNode: jest.fn().mockResolvedValue('newCopiedNodeUid'),
            trashNodes: jest.fn(async function* (uids) {
                yield* uids.map((uid) => ({ ok: true, uid }) as NodeResult);
            }),
            restoreNodes: jest.fn(async function* (uids) {
                yield* uids.map((uid) => ({ ok: true, uid }) as NodeResult);
            }),
            deleteTrashedNodes: jest.fn(async function* (uids) {
                yield* uids.map((uid) => ({ ok: true, uid }) as NodeResult);
            }),
            createFolder: jest.fn(),
            checkAvailableHashes: jest.fn().mockResolvedValue({
                availableHashes: ['name1Hash'],
                pendingHashes: [],
            }),
            reportRecentlyAccessed: jest.fn().mockResolvedValue(undefined),
        };
        // @ts-expect-error No need to implement all methods for mocking
        cryptoCache = {
            setNodeKeys: jest.fn(),
        };
        // @ts-expect-error No need to implement all methods for mocking
        cryptoService = {
            encryptNewName: jest.fn().mockResolvedValue({
                signatureEmail: 'newSignatureEmail',
                armoredNodeName: 'newArmoredNodeName',
                hash: 'newHash',
            }),
            encryptNodeWithNewParent: jest.fn(),
            createFolder: jest.fn(),
            generateNameHashes: jest.fn().mockResolvedValue([
                {
                    name: 'name1',
                    hash: 'name1Hash',
                },
                {
                    name: 'name2',
                    hash: 'name2Hash',
                },
                {
                    name: 'name3',
                    hash: 'name3Hash',
                },
            ]),
        };
        // @ts-expect-error No need to implement all methods for mocking
        nodesAccess = {
            getNode: jest.fn().mockImplementation((uid: string) => nodes[uid]),
            getNodeKeys: jest.fn().mockImplementation((uid) => ({
                key: `${uid}-key`,
                hashKey: `${uid}-hashKey`,
                passphrase: `${uid}-passphrase`,
                passphraseSessionKey: `${uid}-passphraseSessionKey`,
            })),
            getParentKeys: jest.fn().mockImplementation(({ uid }) => ({
                key: `${nodes[uid].parentUid}-key`,
                hashKey: `${nodes[uid].parentUid}-hashKey`,
            })),
            iterateNodes: jest.fn(),
            getNodePrivateAndSessionKeys: jest.fn().mockImplementation((uid) =>
                Promise.resolve({
                    key: `${uid}-key`,
                    passphrase: `${uid}-passphrase`,
                    passphraseSessionKey: `${uid}-passphraseSessionKey`,
                    contentKeyPacketSessionKey: `${uid}-contentKeyPacketSessionKey`,
                    nameSessionKey: `${uid}-nameSessionKey`,
                }),
            ),
            getNodeSigningKeys: jest.fn().mockResolvedValue({
                type: 'userAddress',
                email: 'root-email',
                addressId: 'root-addressId',
                key: 'root-key',
            }),
            notifyNodeChanged: jest.fn(),
            notifyNodeCreated: jest.fn(),
            notifyNodeDeleted: jest.fn(),
        };

        management = new NodesManagement(apiService, cryptoCache, cryptoService, nodesAccess);
    });

    it('renameNode manages rename and updates cache', async () => {
        const newNode = await management.renameNode('nodeUid', 'new name');

        expect(newNode).toEqual({
            ...nodes.nodeUid,
            name: { ok: true, value: 'new name' },
            encryptedName: 'newArmoredNodeName',
            nameAuthor: { ok: true, value: 'newSignatureEmail' },
            hash: 'newHash',
        });
        expect(nodesAccess.getNodeSigningKeys).toHaveBeenCalledWith({ nodeUid: 'nodeUid', parentNodeUid: 'parentUid' });
        expect(cryptoService.encryptNewName).toHaveBeenCalledWith(
            { key: 'parentUid-key', hashKey: 'parentUid-hashKey' },
            'nodeUid-nameSessionKey',
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
            'new name',
        );
        expect(apiService.renameNode).toHaveBeenCalledWith(
            nodes.nodeUid.uid,
            { hash: nodes.nodeUid.hash },
            { encryptedName: 'newArmoredNodeName', nameSignatureEmail: 'newSignatureEmail', hash: 'newHash' },
        );
        expect(nodesAccess.notifyNodeChanged).toHaveBeenCalledWith('nodeUid');
    });

    it('renameNode refreshes cache if node is out of sync', async () => {
        const error = new NodeOutOfSyncError('Node is out of sync');
        apiService.renameNode = jest.fn().mockRejectedValue(error);

        await expect(management.renameNode('nodeUid', 'new name')).rejects.toThrow(error);

        expect(nodesAccess.notifyNodeChanged).toHaveBeenCalledWith('nodeUid');
    });

    it('moveNode manages move and updates cache', async () => {
        const encryptedCrypto = {
            encryptedName: 'movedArmoredNodeName',
            hash: 'movedHash',
            armoredNodePassphrase: 'movedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'movedArmoredNodePassphraseSignature',
            signatureEmail: 'movedSignatureEmail',
            nameSignatureEmail: 'movedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);

        const newNode = await management.moveNode('nodeUid', 'newParentNodeUid');

        expect(newNode).toEqual({
            ...nodes.nodeUid,
            parentUid: 'newParentNodeUid',
            encryptedName: 'movedArmoredNodeName',
            hash: 'movedHash',
            keyAuthor: { ok: true, value: 'movedSignatureEmail' },
            nameAuthor: { ok: true, value: 'movedNameSignatureEmail' },
        });
        expect(nodesAccess.getNodeSigningKeys).toHaveBeenCalledWith({
            nodeUid: 'nodeUid',
            parentNodeUid: 'newParentNodeUid',
        });
        expect(cryptoService.encryptNodeWithNewParent).toHaveBeenCalledWith(
            nodes.nodeUid.name,
            expect.objectContaining({
                key: 'nodeUid-key',
                passphrase: 'nodeUid-passphrase',
                passphraseSessionKey: 'nodeUid-passphraseSessionKey',
                contentKeyPacketSessionKey: 'nodeUid-contentKeyPacketSessionKey',
                nameSessionKey: 'nodeUid-nameSessionKey',
            }),
            expect.objectContaining({ key: 'newParentNodeUid-key', hashKey: 'newParentNodeUid-hashKey' }),
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
        );
        expect(apiService.moveNode).toHaveBeenCalledWith(
            'nodeUid',
            {
                hash: nodes.nodeUid.hash,
            },
            {
                parentUid: 'newParentNodeUid',
                ...encryptedCrypto,
                armoredNodePassphraseSignature: undefined,
                signatureEmail: undefined,
            },
        );
        expect(nodesAccess.notifyNodeChanged).toHaveBeenCalledWith('nodeUid', 'newParentNodeUid');
    });

    it('moveNode manages move of anonymous node', async () => {
        const encryptedCrypto = {
            encryptedName: 'movedArmoredNodeName',
            hash: 'movedHash',
            armoredNodePassphrase: 'movedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'movedArmoredNodePassphraseSignature',
            signatureEmail: 'movedSignatureEmail',
            nameSignatureEmail: 'movedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);

        const newNode = await management.moveNode('anonymousNodeUid', 'newParentNodeUid');

        expect(cryptoService.encryptNodeWithNewParent).toHaveBeenCalledWith(
            nodes.anonymousNodeUid.name,
            expect.objectContaining({
                key: 'anonymousNodeUid-key',
                passphrase: 'anonymousNodeUid-passphrase',
                passphraseSessionKey: 'anonymousNodeUid-passphraseSessionKey',
                contentKeyPacketSessionKey: 'anonymousNodeUid-contentKeyPacketSessionKey',
                nameSessionKey: 'anonymousNodeUid-nameSessionKey',
            }),
            expect.objectContaining({ key: 'newParentNodeUid-key', hashKey: 'newParentNodeUid-hashKey' }),
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
        );
        expect(newNode).toEqual({
            ...nodes.anonymousNodeUid,
            parentUid: 'newParentNodeUid',
            encryptedName: 'movedArmoredNodeName',
            hash: 'movedHash',
            keyAuthor: { ok: true, value: 'movedSignatureEmail' },
            nameAuthor: { ok: true, value: 'movedNameSignatureEmail' },
        });
        expect(apiService.moveNode).toHaveBeenCalledWith(
            'anonymousNodeUid',
            {
                hash: nodes.nodeUid.hash,
            },
            {
                parentUid: 'newParentNodeUid',
                ...encryptedCrypto,
            },
        );
    });

    it('moveNodes yields NodeWithSameNameExistsValidationError in case of duplicate node name', async () => {
        const encryptedCrypto = {
            encryptedName: 'movedArmoredNodeName',
            hash: 'movedHash',
            armoredNodePassphrase: 'movedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'movedArmoredNodePassphraseSignature',
            signatureEmail: 'movedSignatureEmail',
            nameSignatureEmail: 'movedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);
        const error = new NodeWithSameNameExistsValidationError('Node with same name exists', 2500, 'existingNodeUid');
        apiService.moveNode = jest.fn().mockRejectedValue(error);

        const results: NodeResult[] = [];
        for await (const result of management.moveNodes(['nodeUid'], 'newParentNodeUid')) {
            results.push(result);
        }

        expect(results).toHaveLength(1);
        expect(results[0]).toEqual({ uid: 'nodeUid', ok: false, error });
        expect(results[0].ok === false && results[0].error).toBeInstanceOf(NodeWithSameNameExistsValidationError);
    });

    it('moveNodes yields NodeResult with Error on failure', async () => {
        const error = new Error('move failed');
        cryptoService.encryptNodeWithNewParent = jest.fn().mockRejectedValue(error);

        const results: NodeResult[] = [];
        for await (const result of management.moveNodes(['nodeUid'], 'newParentNodeUid')) {
            results.push(result);
        }

        expect(results).toHaveLength(1);
        expect(results[0]).toEqual({ uid: 'nodeUid', ok: false, error });
    });

    it('copyNode manages copy and updates cache', async () => {
        const encryptedCrypto = {
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            armoredNodePassphrase: 'copiedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'copiedArmoredNodePassphraseSignature',
            signatureEmail: 'copiedSignatureEmail',
            nameSignatureEmail: 'copiedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);

        const newNode = await management.copyNode('nodeUid', 'newParentNodeUid');

        expect(newNode).toEqual({
            ...nodes.nodeUid,
            uid: 'newCopiedNodeUid',
            parentUid: 'newParentNodeUid',
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            keyAuthor: { ok: true, value: 'copiedSignatureEmail' },
            nameAuthor: { ok: true, value: 'copiedNameSignatureEmail' },
        });
        expect(nodesAccess.getNodeSigningKeys).toHaveBeenCalledWith({
            nodeUid: 'nodeUid',
            parentNodeUid: 'newParentNodeUid',
        });
        expect(cryptoService.encryptNodeWithNewParent).toHaveBeenCalledWith(
            nodes.nodeUid.name,
            expect.objectContaining({
                key: 'nodeUid-key',
                passphrase: 'nodeUid-passphrase',
                passphraseSessionKey: 'nodeUid-passphraseSessionKey',
                contentKeyPacketSessionKey: 'nodeUid-contentKeyPacketSessionKey',
                nameSessionKey: 'nodeUid-nameSessionKey',
            }),
            expect.objectContaining({ key: 'newParentNodeUid-key', hashKey: 'newParentNodeUid-hashKey' }),
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
        );
        expect(apiService.copyNode).toHaveBeenCalledWith('nodeUid', {
            parentUid: 'newParentNodeUid',
            ...encryptedCrypto,
            armoredNodePassphraseSignature: undefined,
            signatureEmail: undefined,
        });
        expect(nodesAccess.notifyNodeChanged).not.toHaveBeenCalledWith();
    });

    it('copyNode manages copy of anonymous node', async () => {
        const encryptedCrypto = {
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            armoredNodePassphrase: 'copiedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'copiedArmoredNodePassphraseSignature',
            signatureEmail: 'copiedSignatureEmail',
            nameSignatureEmail: 'copiedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);

        const newNode = await management.copyNode('anonymousNodeUid', 'newParentNodeUid');

        expect(cryptoService.encryptNodeWithNewParent).toHaveBeenCalledWith(
            nodes.anonymousNodeUid.name,
            expect.objectContaining({
                key: 'anonymousNodeUid-key',
                passphrase: 'anonymousNodeUid-passphrase',
                passphraseSessionKey: 'anonymousNodeUid-passphraseSessionKey',
                contentKeyPacketSessionKey: 'anonymousNodeUid-contentKeyPacketSessionKey',
                nameSessionKey: 'anonymousNodeUid-nameSessionKey',
            }),
            expect.objectContaining({ key: 'newParentNodeUid-key', hashKey: 'newParentNodeUid-hashKey' }),
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
        );
        expect(newNode).toEqual({
            ...nodes.anonymousNodeUid,
            uid: 'newCopiedNodeUid',
            parentUid: 'newParentNodeUid',
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            keyAuthor: { ok: true, value: 'copiedSignatureEmail' },
            nameAuthor: { ok: true, value: 'copiedNameSignatureEmail' },
        });
        expect(apiService.copyNode).toHaveBeenCalledWith('anonymousNodeUid', {
            parentUid: 'newParentNodeUid',
            ...encryptedCrypto,
        });
    });

    it('copyNode manages copy of node with new name', async () => {
        const encryptedCrypto = {
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            armoredNodePassphrase: 'copiedArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'copiedArmoredNodePassphraseSignature',
            signatureEmail: 'copiedSignatureEmail',
            nameSignatureEmail: 'copiedNameSignatureEmail',
        };
        cryptoService.encryptNodeWithNewParent = jest.fn().mockResolvedValue(encryptedCrypto);

        const newName = 'new name';
        const newNode = await management.copyNode('nodeUid', 'newParentNodeUid', newName);

        expect(newNode).toEqual({
            ...nodes.nodeUid,
            name: { ok: true, value: newName },
            uid: 'newCopiedNodeUid',
            parentUid: 'newParentNodeUid',
            encryptedName: 'copiedArmoredNodeName',
            hash: 'copiedHash',
            keyAuthor: { ok: true, value: 'copiedSignatureEmail' },
            nameAuthor: { ok: true, value: 'copiedNameSignatureEmail' },
        });
        expect(cryptoService.encryptNodeWithNewParent).toHaveBeenCalledWith(
            { ok: true, value: newName },
            expect.objectContaining({
                key: 'nodeUid-key',
                passphrase: 'nodeUid-passphrase',
                passphraseSessionKey: 'nodeUid-passphraseSessionKey',
                contentKeyPacketSessionKey: 'nodeUid-contentKeyPacketSessionKey',
                nameSessionKey: 'nodeUid-nameSessionKey',
            }),
            expect.objectContaining({ key: 'newParentNodeUid-key', hashKey: 'newParentNodeUid-hashKey' }),
            { type: 'userAddress', email: 'root-email', addressId: 'root-addressId', key: 'root-key' },
        );
    });

    it('copyNode throws error if name is invalid', async () => {
        const promise = management.copyNode('nodeUid', 'newParentNodeUid', '');
        await expect(promise).rejects.toThrow(ValidationError);
    });

    it('createFolder caches the new folder node', async () => {
        const encryptedCrypto = {
            encryptedName: 'folderEncryptedName',
            hash: 'folderHash',
            armoredKey: 'folderArmoredKey',
            armoredNodePassphrase: 'folderArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'folderArmoredNodePassphraseSignature',
            folder: {
                armoredExtendedAttributes: undefined,
                armoredHashKey: 'folderArmoredHashKey',
            },
            signatureEmail: 'folderSignatureEmail',
            nameSignatureEmail: 'folderNameSignatureEmail',
        };
        const keys = {
            passphrase: 'folderPassphrase',
            key: 'folderKey',
            passphraseSessionKey: 'folderPassphraseSessionKey',
            hashKey: new Uint8Array([1, 2, 3]),
        };
        cryptoService.createFolder = jest.fn().mockResolvedValue({ encryptedCrypto, keys });
        apiService.createFolder = jest.fn().mockResolvedValue('v1~newFolderId');

        const node = await management.createFolder('parentUid', 'new folder');

        expect(apiService.createFolder).toHaveBeenCalledWith('parentUid', {
            armoredKey: 'folderArmoredKey',
            armoredHashKey: 'folderArmoredHashKey',
            armoredNodePassphrase: 'folderArmoredNodePassphrase',
            armoredNodePassphraseSignature: 'folderArmoredNodePassphraseSignature',
            signatureEmail: 'folderSignatureEmail',
            encryptedName: 'folderEncryptedName',
            hash: 'folderHash',
            armoredExtendedAttributes: undefined,
        });
        expect(cryptoCache.setNodeKeys).toHaveBeenCalledWith('v1~newFolderId', keys);
        expect(node).toMatchObject({
            uid: 'v1~newFolderId',
            parentUid: 'parentUid',
            type: NodeType.Folder,
            name: { ok: true, value: 'new folder' },
            encryptedName: 'folderEncryptedName',
            hash: 'folderHash',
            isStale: false,
        });
        expect(nodesAccess.notifyNodeCreated).toHaveBeenCalledWith(node);
    });

    it('trashes node and updates cache', async () => {
        const uids = ['v1~n1', 'v1~n2'];
        const trashed = new Set();
        for await (const node of management.trashNodes(uids)) {
            trashed.add(node.uid);
        }
        expect(trashed).toEqual(new Set(uids));
        expect(nodesAccess.notifyNodeChanged).toHaveBeenCalledTimes(2);
    });

    it('restores node and updates cache', async () => {
        const uids = ['v1~n1', 'v1~n2'];
        const restored = new Set();
        for await (const node of management.restoreNodes(uids)) {
            restored.add(node.uid);
        }
        expect(restored).toEqual(new Set(uids));
        expect(nodesAccess.notifyNodeChanged).toHaveBeenCalledTimes(2);
    });

    describe('findAvailableName', () => {
        it('should find available name', async () => {
            apiService.checkAvailableHashes = jest.fn().mockImplementation(() => {
                return {
                    availableHashes: ['name3Hash'],
                    pendingHashes: [],
                };
            });

            const result = await management.findAvailableName('parentUid', 'name', NodeType.File);
            expect(result).toBe('name3');
            expect(apiService.checkAvailableHashes).toHaveBeenCalledTimes(1);
            expect(apiService.checkAvailableHashes).toHaveBeenCalledWith('parentUid', [
                'name1Hash',
                'name2Hash',
                'name3Hash',
            ]);
        });

        it('should find available name with multiple pages', async () => {
            let firstCall = false;
            apiService.checkAvailableHashes = jest.fn().mockImplementation(() => {
                if (!firstCall) {
                    firstCall = true;
                    return {
                        // First page has no available hashes
                        availableHashes: [],
                        pendingHashes: [],
                    };
                }
                return {
                    availableHashes: ['name3Hash'],
                    pendingHashes: [],
                };
            });

            const result = await management.findAvailableName('parentUid', 'name', NodeType.File);
            expect(result).toBe('name3');
            expect(apiService.checkAvailableHashes).toHaveBeenCalledTimes(2);
            expect(apiService.checkAvailableHashes).toHaveBeenCalledWith('parentUid', [
                'name1Hash',
                'name2Hash',
                'name3Hash',
            ]);
        });

        it.each([NodeType.File, NodeType.Photo])(
            'should insert index before extension of %s name',
            async (nodeType) => {
                apiService.checkAvailableHashes = jest.fn().mockImplementation(() => {
                    return {
                        availableHashes: ['name1Hash'],
                        pendingHashes: [],
                    };
                });

                await management.findAvailableName('parentUid', 'name.ext', nodeType);
                expect(cryptoService.generateNameHashes).toHaveBeenCalledWith(
                    'parentUid-hashKey',
                    expect.arrayContaining(['name.ext', 'name (1).ext', 'name (10).ext']),
                );
            },
        );

        it.each([NodeType.Folder, NodeType.Album])('should append index at the end of %s name', async (nodeType) => {
            apiService.checkAvailableHashes = jest.fn().mockImplementation(() => {
                return {
                    availableHashes: ['name1Hash'],
                    pendingHashes: [],
                };
            });

            await management.findAvailableName('parentUid', 'name.ext', nodeType);
            expect(cryptoService.generateNameHashes).toHaveBeenCalledWith(
                'parentUid-hashKey',
                expect.arrayContaining(['name.ext', 'name.ext (1)', 'name.ext (10)']),
            );
        });
    });

    describe('reportRecentlyAccessed', () => {
        beforeEach(() => {
            jest.useFakeTimers().setSystemTime(1700000000000);
        });

        afterEach(() => {
            jest.useRealTimers();
        });

        it('should default the access time to now', async () => {
            await management.reportRecentlyAccessed([{ nodeUid: 'volume1~node1' }]);

            expect(apiService.reportRecentlyAccessed).toHaveBeenCalledWith([
                { nodeUid: 'volume1~node1', accessTime: new Date(1700000000000) },
            ]);
        });

        it('should keep provided access times', async () => {
            const accessTime = new Date(1600000000000);

            await management.reportRecentlyAccessed([
                { nodeUid: 'volume1~node1', accessTime },
                { nodeUid: 'volume1~node1b' },
            ]);

            expect(apiService.reportRecentlyAccessed).toHaveBeenCalledWith([
                { nodeUid: 'volume1~node1', accessTime },
                { nodeUid: 'volume1~node1b', accessTime: new Date(1700000000000) },
            ]);
        });
    });
});
