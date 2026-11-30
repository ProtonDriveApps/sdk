import { ValidationError } from '../../errors';
import { MemberRole, NodeType, resultError, resultOk } from '../../interface';
import { SharingAPIService } from './apiService';
import { SharingCache } from './cache';
import { SharingCryptoService } from './cryptoService';
import { NodesService, SharesService } from './interface';
import { BATCH_LOADING_SIZE, SharingAccess } from './sharingAccess';

describe('SharingAccess', () => {
    let apiService: SharingAPIService;
    let cache: SharingCache;
    let cryptoService: SharingCryptoService;
    let sharesService: SharesService;
    let nodesService: NodesService;
    let sharingAccess: SharingAccess;

    const nodeUids = Array.from({ length: BATCH_LOADING_SIZE + 5 }, (_, i) => `volumeId~nodeUid${i}`);
    const nodes = nodeUids.map((nodeUid) => ({
        nodeUid,
        shareId: 'shareId',
        name: { ok: true, value: `name${nodeUid.split('~')[1]}` }
    }));
    const nodeUidsIterator = async function* () {
        for (const nodeUid of nodeUids) {
            yield nodeUid;
        }
    };

    beforeEach(() => {
        // @ts-expect-error No need to implement all methods for mocking
        apiService = {
            iterateSharedNodeUids: jest.fn().mockImplementation(() => nodeUidsIterator()),
            iterateSharedWithMeNodeUids: jest.fn().mockImplementation(() => nodeUidsIterator()),
            iterateBookmarks: jest.fn().mockImplementation(async function* () {
                yield {
                    tokenId: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    node: {
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                };
            }),
            removeMember: jest.fn(),
            iterateInvitationUids: jest.fn().mockImplementation(async function* () {
                yield 'invitationUid';
            }),
            iterateNodeInvitationUids: jest.fn().mockImplementation(async function* () {
                yield 'nodeInvitationUid';
            }),
            getInvitation: jest.fn().mockResolvedValue({
                uid: 'invitationUid',
                node: { uid: 'volumeId~nodeUid' },
                inviteeEmail: 'invitee-email',
                role: MemberRole.Viewer,
            }),
            acceptInvitation: jest.fn(),
            rejectInvitation: jest.fn(),
            deleteBookmark: jest.fn(),
        };

        // @ts-expect-error No need to implement all methods for mocking
        cache = {
            setSharedByMeNodeUids: jest.fn(),
            setSharedWithMeNodeUids: jest.fn(),
            getSharedByMeNodeUids: jest.fn(),
            getSharedWithMeNodeUids: jest.fn(),
            hasSharedByMeNodeUidsLoaded: jest.fn().mockResolvedValue(true),
            hasSharedWithMeNodeUidsLoaded: jest.fn().mockResolvedValue(true),
            addSharedByMeNodeUid: jest.fn(),
            removeSharedByMeNodeUid: jest.fn(),
            addSharedWithMeNodeUid: jest.fn(),
            removeSharedWithMeNodeUid: jest.fn(),
        };

        // @ts-expect-error No need to implement all methods for mocking
        cryptoService = {
            decryptInvitation: jest.fn(),
            decryptBookmark: jest.fn(),
            decryptInvitationWithNode: jest.fn().mockResolvedValue({
                uid: 'invitationUid',
                inviteeEmail: 'invitee-email',
                role: MemberRole.Viewer,
                node: {
                    uid: 'volumeId~nodeUid',
                    name: { ok: true, value: 'SharedFile.txt' },
                    type: NodeType.File,
                },
            }),
            acceptInvitation: jest.fn().mockResolvedValue({
                base64SessionKeySignature: 'mockSignature',
            }),
        };

        // @ts-expect-error No need to implement all methods for mocking
        sharesService = {
            getRootIDs: jest.fn().mockResolvedValue({ volumeId: 'volumeId' }),
            loadEncryptedShare: jest.fn().mockResolvedValue({
                id: 'shareId',
                membership: { memberUid: 'memberUid' },
            }),
        };

        // @ts-expect-error No need to implement all methods for mocking
        nodesService = {
            iterateNodes: jest.fn().mockImplementation(async function* (nodeUids) {
                for (const node of nodes) {
                    if (nodeUids.includes(node.nodeUid)) {
                        yield node;
                    }
                }
            }),
            getNode: jest.fn().mockResolvedValue({
                nodeUid: 'volumeId~nodeUid',
                shareId: 'shareId',
                name: { ok: true, value: 'TestFile.txt' },
            }),
        };

        sharingAccess = new SharingAccess(apiService, cache, cryptoService, sharesService, nodesService);
    });

    describe('iterateSharedNodes', () => {
        it('should iterate from cache when available', async () => {
            cache.getSharedByMeNodeUids = jest.fn().mockResolvedValue(nodeUids);

            const result = await Array.fromAsync(sharingAccess.iterateSharedNodes());

            expect(result).toEqual(nodes);
            expect(apiService.iterateSharedNodeUids).not.toHaveBeenCalled();
            expect(cache.setSharedByMeNodeUids).not.toHaveBeenCalled();
        });

        it('should iterate from API when cache is empty', async () => {
            cache.getSharedByMeNodeUids = jest.fn().mockRejectedValue(new Error('Cache miss'));

            const result = await Array.fromAsync(sharingAccess.iterateSharedNodes());

            expect(result).toEqual(nodes);
            expect(apiService.iterateSharedNodeUids).toHaveBeenCalledWith('volumeId', undefined);
            expect(nodesService.iterateNodes).toHaveBeenCalledTimes(2);
            expect(cache.setSharedByMeNodeUids).toHaveBeenCalledWith(nodeUids);
        });

        it('should ignore missing nodes during iteration', async () => {
            cache.getSharedByMeNodeUids = jest.fn().mockResolvedValue(['volumeId~nodeUid1', 'volumeId~missingNode']);
            nodesService.iterateNodes = jest.fn().mockImplementation(async function* () {
                yield { nodeUid: 'volumeId~nodeUid1', name: { ok: true, value: 'file1.txt' } };
                yield { missingUid: 'volumeId~missingNode' };
            });

            const result = await Array.fromAsync(sharingAccess.iterateSharedNodes());

            expect(result).toEqual([{ nodeUid: 'volumeId~nodeUid1', name: { ok: true, value: 'file1.txt' } }]);
        });
    });

    describe('iterateSharedNodesWithMe', () => {
        it('should iterate from cache when available', async () => {
            cache.getSharedWithMeNodeUids = jest.fn().mockResolvedValue(nodeUids);

            const result = await Array.fromAsync(sharingAccess.iterateSharedNodesWithMe());

            expect(result).toEqual(nodes);
            expect(apiService.iterateSharedWithMeNodeUids).not.toHaveBeenCalled();
            expect(cache.setSharedWithMeNodeUids).not.toHaveBeenCalled();
        });

        it('should iterate from API when cache is empty', async () => {
            cache.getSharedWithMeNodeUids = jest.fn().mockRejectedValue(new Error('Cache miss'));

            const result = await Array.fromAsync(sharingAccess.iterateSharedNodesWithMe());

            expect(result).toEqual(nodes);
            expect(apiService.iterateSharedWithMeNodeUids).toHaveBeenCalledWith(undefined);
            expect(nodesService.iterateNodes).toHaveBeenCalledTimes(2);
            expect(cache.setSharedWithMeNodeUids).toHaveBeenCalledWith(nodeUids);
        });
    });

    describe('removeSharedNodeWithMe', () => {
        const nodeUid = 'volumeId~nodeUid';

        it('should remove member and update cache', async () => {
            await sharingAccess.removeSharedNodeWithMe(nodeUid);

            expect(nodesService.getNode).toHaveBeenCalledWith(nodeUid);
            expect(sharesService.loadEncryptedShare).toHaveBeenCalledWith('shareId');
            expect(apiService.removeMember).toHaveBeenCalledWith('memberUid');
            expect(cache.removeSharedWithMeNodeUid).toHaveBeenCalledWith(nodeUid);
        });

        it('should return early if node is not shared', async () => {
            nodesService.getNode = jest.fn().mockResolvedValue({
                nodeUid,
                shareId: undefined,
                name: { ok: true, value: 'UnsharedFile.txt' }
            });

            await sharingAccess.removeSharedNodeWithMe(nodeUid);

            expect(sharesService.loadEncryptedShare).not.toHaveBeenCalled();
            expect(apiService.removeMember).not.toHaveBeenCalled();
            expect(cache.removeSharedWithMeNodeUid).not.toHaveBeenCalled();
        });

        it('should throw ValidationError if no membership found', async () => {
            sharesService.loadEncryptedShare = jest.fn().mockResolvedValue({
                id: 'shareId',
                membership: undefined,
            });

            await expect(sharingAccess.removeSharedNodeWithMe(nodeUid)).rejects.toThrow(ValidationError);
            expect(apiService.removeMember).not.toHaveBeenCalled();
            expect(cache.removeSharedWithMeNodeUid).not.toHaveBeenCalled();
        });
    });

    describe('iterateInvitations', () => {
        it('should iterate and decrypt invitations', async () => {
            const result = await Array.fromAsync(sharingAccess.iterateInvitations());

            expect(result).toEqual([{
                uid: 'invitationUid',
                inviteeEmail: 'invitee-email',
                role: MemberRole.Viewer,
                node: {
                    uid: 'volumeId~nodeUid',
                    name: { ok: true, value: 'SharedFile.txt' },
                    type: NodeType.File,
                },
            }]);
            expect(apiService.iterateInvitationUids).toHaveBeenCalledWith(undefined);
            expect(apiService.getInvitation).toHaveBeenCalledWith('invitationUid');
            expect(cryptoService.decryptInvitationWithNode).toHaveBeenCalledWith({
                uid: 'invitationUid',
                node: { uid: 'volumeId~nodeUid' },
                inviteeEmail: 'invitee-email',
                role: MemberRole.Viewer,
            });
        });

        it('should load invitations from the node endpoint when a node is given', async () => {
            // Arrange
            const signal = new AbortController().signal;

            // Act
            const result = await Array.fromAsync(sharingAccess.iterateInvitations('volumeId~nodeUid', signal));

            // Assert
            expect(result).toHaveLength(1);
            expect(apiService.iterateNodeInvitationUids).toHaveBeenCalledWith('volumeId~nodeUid', signal);
            expect(apiService.iterateInvitationUids).not.toHaveBeenCalled();
            expect(apiService.getInvitation).toHaveBeenCalledWith('nodeInvitationUid');
        });

        it('should pass the signal to the listing of all invitations when no node is given', async () => {
            // Arrange
            const signal = new AbortController().signal;

            // Act
            await Array.fromAsync(sharingAccess.iterateInvitations(undefined, signal));

            // Assert
            expect(apiService.iterateInvitationUids).toHaveBeenCalledWith(signal);
            expect(apiService.iterateNodeInvitationUids).not.toHaveBeenCalled();
        });

        it('should not iterate all invitations when the given node UID is empty', async () => {
            // Act
            await Array.fromAsync(sharingAccess.iterateInvitations(''));

            // Assert
            expect(apiService.iterateNodeInvitationUids).toHaveBeenCalledWith('', undefined);
            expect(apiService.iterateInvitationUids).not.toHaveBeenCalled();
        });

        it('should yield decryptable invitations before throwing error', async () => {
            const decryptError = new Error('Decryption failed');
            apiService.iterateInvitationUids = jest.fn().mockImplementation(async function* () {
                yield 'invitationUid1';
                yield 'invitationUid2';
                yield 'invitationUid3';
            });
            apiService.getInvitation = jest.fn().mockImplementation((invitationUid: string) =>
                Promise.resolve({
                    uid: invitationUid,
                    node: { uid: 'volumeId~nodeUid' },
                    inviteeEmail: 'invitee-email',
                    role: MemberRole.Viewer,
                }),
            );
            cryptoService.decryptInvitationWithNode = jest.fn().mockImplementation((encryptedInvitation) => {
                if (encryptedInvitation.uid === 'invitationUid2') {
                    return Promise.reject(decryptError);
                }
                return Promise.resolve({
                    uid: encryptedInvitation.uid,
                    inviteeEmail: 'invitee-email',
                    role: MemberRole.Viewer,
                    node: {
                        uid: 'volumeId~nodeUid',
                        name: { ok: true, value: 'SharedFile.txt' },
                        type: NodeType.File,
                    },
                });
            });

            const generator = sharingAccess.iterateInvitations();
            const invitation1 = await generator.next();
            expect(invitation1.value).toMatchObject({ uid: 'invitationUid1' });
            const invitation2 = await generator.next();
            expect(invitation2.value).toMatchObject({ uid: 'invitationUid3' });
            const invitation3 = generator.next();
            await expect(invitation3).rejects.toThrow('Some invitations could not be loaded');
            try {
                await invitation3;
            } catch (error: any) {
                expect(error.cause).toEqual([decryptError]);
            }
        });

        it('should propagate errors thrown into the generator', async () => {
            const consumerError = new Error('Consumer aborted');
            apiService.iterateInvitationUids = jest.fn().mockImplementation(async function* () {
                yield 'invitationUid1';
                yield 'invitationUid2';
            });
            apiService.getInvitation = jest.fn().mockImplementation((invitationUid: string) =>
                Promise.resolve({
                    uid: invitationUid,
                    node: { uid: 'volumeId~nodeUid' },
                    inviteeEmail: 'invitee-email',
                    role: MemberRole.Viewer,
                }),
            );
            cryptoService.decryptInvitationWithNode = jest.fn().mockImplementation((encryptedInvitation) =>
                Promise.resolve({
                    uid: encryptedInvitation.uid,
                    inviteeEmail: 'invitee-email',
                    role: MemberRole.Viewer,
                    node: {
                        uid: 'volumeId~nodeUid',
                        name: { ok: true, value: 'SharedFile.txt' },
                        type: NodeType.File,
                    },
                }),
            );

            const generator = sharingAccess.iterateInvitations();
            await generator.next();
            await expect(generator.throw(consumerError)).rejects.toBe(consumerError);
        });
    });

    describe('acceptInvitation', () => {
        it('should accept invitation and update cache', async () => {
            const invitationUid = 'invitationUid';

            await sharingAccess.acceptInvitation(invitationUid);

            expect(apiService.getInvitation).toHaveBeenCalledWith(invitationUid);
            expect(cryptoService.acceptInvitation).toHaveBeenCalledWith({
                uid: 'invitationUid',
                node: { uid: 'volumeId~nodeUid' },
                inviteeEmail: 'invitee-email',
                role: MemberRole.Viewer,
            });
            expect(apiService.acceptInvitation).toHaveBeenCalledWith(invitationUid, 'mockSignature');
            expect(cache.addSharedWithMeNodeUid).toHaveBeenCalledWith('volumeId~nodeUid');
        });

        it('should not update cache when not loaded', async () => {
            const invitationUid = 'invitationUid';
            cache.hasSharedWithMeNodeUidsLoaded = jest.fn().mockResolvedValue(false);

            await sharingAccess.acceptInvitation(invitationUid);

            expect(apiService.acceptInvitation).toHaveBeenCalledWith(invitationUid, 'mockSignature');
            expect(cache.addSharedWithMeNodeUid).not.toHaveBeenCalled();
        });
    });

    describe('rejectInvitation', () => {
        it('should reject invitation', async () => {
            const invitationUid = 'invitationUid';

            await sharingAccess.rejectInvitation(invitationUid);

            expect(apiService.rejectInvitation).toHaveBeenCalledWith(invitationUid);
        });
    });

    describe('iterateBookmarks', () => {
        it('should return successfully decrypted bookmark', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultOk('https://example.com/file.pdf'),
                customPassword: resultOk('password123'),
                nodeName: resultOk('ImportantDocument.pdf'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultOk({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: 'https://example.com/file.pdf',
                    customPassword: 'password123',
                    node: {
                        name: 'ImportantDocument.pdf',
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });

        it('should return successfully decrypted bookmark with undefined password', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultOk('https://example.com/file.pdf'),
                customPassword: resultOk(undefined),
                nodeName: resultOk('PublicDocument.pdf'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultOk({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: 'https://example.com/file.pdf',
                    customPassword: undefined,
                    node: {
                        name: 'PublicDocument.pdf',
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });

        it('should return degraded bookmark when URL cannot be decrypted', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultError('URL decryption failed'),
                customPassword: resultOk('password123'),
                nodeName: resultOk('Document.pdf'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultError({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: resultError('URL decryption failed'),
                    customPassword: resultOk('password123'),
                    node: {
                        name: resultOk('Document.pdf'),
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });

        it('should return degraded bookmark when custom password cannot be decrypted', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultOk('https://example.com/file.pdf'),
                customPassword: resultError('Password decryption failed'),
                nodeName: resultOk('Document.pdf'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultError({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: resultOk('https://example.com/file.pdf'),
                    customPassword: resultError('Password decryption failed'),
                    node: {
                        name: resultOk('Document.pdf'),
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });

        it('should return degraded bookmark when node name cannot be decrypted', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultOk('https://example.com/file.pdf'),
                customPassword: resultOk(undefined),
                nodeName: resultError('Node name decryption failed'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultError({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: resultOk('https://example.com/file.pdf'),
                    customPassword: resultOk(undefined),
                    node: {
                        name: resultError('Node name decryption failed'),
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });

        it('should return degraded bookmark when all decryption fails', async () => {
            cryptoService.decryptBookmark = jest.fn().mockResolvedValue({
                url: resultError('URL decryption failed'),
                customPassword: resultError('Password decryption failed'),
                nodeName: resultError('Node name decryption failed'),
            });

            const result = await Array.fromAsync(sharingAccess.iterateBookmarks());

            expect(result).toEqual([
                resultError({
                    uid: 'tokenId',
                    creationTime: new Date('2025-01-01'),
                    url: resultError('URL decryption failed'),
                    customPassword: resultError('Password decryption failed'),
                    node: {
                        name: resultError('Node name decryption failed'),
                        type: NodeType.File,
                        mediaType: 'image/jpeg',
                    },
                }),
            ]);
        });
    });

    describe('createBookmark', () => {
        it('should create bookmark with token, url password and custom password', async () => {
            const token = 'abc123token';
            const urlPassword = 'generatedPass';
            const customPassword = 'customPass123';
            const encryptedBookmark = {
                token,
                encryptedUrlPassword: 'encryptedPassword123',
                addressId: 'addressId',
                addressKeyId: 'keyId',
            };

            cryptoService.encryptBookmark = jest.fn().mockResolvedValue(encryptedBookmark);
            apiService.createBookmark = jest.fn().mockResolvedValue(undefined);

            await sharingAccess.createBookmark(token, urlPassword, customPassword);

            expect(cryptoService.encryptBookmark).toHaveBeenCalledWith(token, urlPassword, customPassword);
            expect(apiService.createBookmark).toHaveBeenCalledWith(encryptedBookmark);
        });

        it('should create bookmark without custom password', async () => {
            const token = 'abc123token';
            const urlPassword = 'generatedPass';
            const encryptedBookmark = {
                token,
                encryptedUrlPassword: 'encryptedPassword123',
                addressId: 'addressId',
                addressKeyId: 'keyId',
            };

            cryptoService.encryptBookmark = jest.fn().mockResolvedValue(encryptedBookmark);
            apiService.createBookmark = jest.fn().mockResolvedValue(undefined);

            await sharingAccess.createBookmark(token, urlPassword);

            expect(cryptoService.encryptBookmark).toHaveBeenCalledWith(token, urlPassword, undefined);
            expect(apiService.createBookmark).toHaveBeenCalledWith(encryptedBookmark);
        });
    });

    describe('deleteBookmark', () => {
        it('should delete bookmark using tokenId', async () => {
            const bookmarkUid = 'tokenId123';

            await sharingAccess.deleteBookmark(bookmarkUid);

            expect(apiService.deleteBookmark).toHaveBeenCalledWith(bookmarkUid);
        });
    });
});
