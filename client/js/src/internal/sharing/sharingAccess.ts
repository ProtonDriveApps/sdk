import { c } from 'ttag';

import { ProtonDriveError, ValidationError } from '../../errors';
import { MaybeBookmark, ProtonInvitationWithNode, resultError, resultOk } from '../../interface';
import { BatchLoading } from '../batchLoading';
import { DecryptedNode } from '../nodes';
import { SharingAPIService } from './apiService';
import { SharingCache } from './cache';
import { SharingCryptoService } from './cryptoService';
import { NodesService, SharesService } from './interface';

// This is the number of nodes that are loaded in parallel.
// It is a trade-off between initial wait time and overhead of API calls.
export const BATCH_LOADING_SIZE = 30;

/**
 * Provides high-level actions for access shared nodes.
 *
 * The manager is responsible for listing shared by me, shared with me,
 * invitations, bookmarks, etc., including API communication, encryption,
 * decryption, and caching.
 */
export class SharingAccess {
    constructor(
        private apiService: SharingAPIService,
        private cache: SharingCache,
        private cryptoService: SharingCryptoService,
        private sharesService: SharesService,
        private nodesService: NodesService,
    ) {
        this.apiService = apiService;
        this.cache = cache;
        this.cryptoService = cryptoService;
        this.sharesService = sharesService;
        this.nodesService = nodesService;
    }

    async *iterateSharedNodeUids(signal?: AbortSignal): AsyncGenerator<string> {
        const { volumeId } = await this.sharesService.getRootIDs();
        yield* this.apiService.iterateSharedNodeUids(volumeId, signal);
    }

    async *iterateSharedWithMeNodeUids(signal?: AbortSignal): AsyncGenerator<string> {
        yield* this.apiService.iterateSharedWithMeNodeUids(signal);
    }

    /**
     * @deprecated Use `iterateSharedNodeUids` instead.
     */
    async *iterateSharedNodes(signal?: AbortSignal): AsyncGenerator<DecryptedNode> {
        try {
            const nodeUids = await this.cache.getSharedByMeNodeUids();
            yield* this.iterateSharedNodesFromCache(nodeUids, signal);
        } catch {
            const { volumeId } = await this.sharesService.getRootIDs();
            const nodeUidsIterator = this.apiService.iterateSharedNodeUids(volumeId, signal);
            yield* this.iterateSharedNodesFromAPI(
                nodeUidsIterator,
                (nodeUids) => this.cache.setSharedByMeNodeUids(nodeUids),
                signal,
            );
        }
    }

    /**
     * @deprecated Use `iterateSharedWithMeNodeUids` instead.
     */
    async *iterateSharedNodesWithMe(signal?: AbortSignal): AsyncGenerator<DecryptedNode> {
        try {
            const nodeUids = await this.cache.getSharedWithMeNodeUids();
            yield* this.iterateSharedNodesFromCache(nodeUids, signal);
        } catch {
            const nodeUidsIterator = this.apiService.iterateSharedWithMeNodeUids(signal);
            yield* this.iterateSharedNodesFromAPI(
                nodeUidsIterator,
                (nodeUids) => this.cache.setSharedWithMeNodeUids(nodeUids),
                signal,
            );
        }
    }

    private async *iterateSharedNodesFromCache(
        nodeUids: string[],
        signal?: AbortSignal,
    ): AsyncGenerator<DecryptedNode> {
        const batchLoading = new BatchLoading<string, DecryptedNode>({
            iterateItems: (nodeUids) => this.iterateNodesAndIgnoreMissingOnes(nodeUids, signal),
            batchSize: BATCH_LOADING_SIZE,
        });
        for (const nodeUid of nodeUids) {
            yield* batchLoading.load(nodeUid);
        }
        yield* batchLoading.loadRest();
    }

    private async *iterateSharedNodesFromAPI(
        nodeUidsIterator: AsyncGenerator<string>,
        setCache: (nodeUids: string[]) => Promise<void>,
        signal?: AbortSignal,
    ): AsyncGenerator<DecryptedNode> {
        const loadedNodeUids: string[] = [];
        const batchLoading = new BatchLoading<string, DecryptedNode>({
            iterateItems: (nodeUids) => this.iterateNodesAndIgnoreMissingOnes(nodeUids, signal),
            batchSize: BATCH_LOADING_SIZE,
        });
        for await (const nodeUid of nodeUidsIterator) {
            loadedNodeUids.push(nodeUid);
            yield* batchLoading.load(nodeUid);
        }
        yield* batchLoading.loadRest();
        // Set cache only at the end. Once there is anything in the cache,
        // it will be used instead of requesting the data from the API.
        await setCache(loadedNodeUids);
    }

    private async *iterateNodesAndIgnoreMissingOnes(
        nodeUids: string[],
        signal?: AbortSignal,
    ): AsyncGenerator<DecryptedNode> {
        const nodeGenerator = this.nodesService.iterateNodes(nodeUids, signal);
        for await (const node of nodeGenerator) {
            if ('missingUid' in node) {
                continue;
            }
            yield node;
        }
    }

    async removeSharedNodeWithMe(nodeUid: string): Promise<void> {
        const node = await this.nodesService.getNode(nodeUid);
        if (!node.shareId) {
            return;
        }

        const share = await this.sharesService.loadEncryptedShare(node.shareId);
        const memberUid = share.membership?.memberUid;
        if (!memberUid) {
            throw new ValidationError(c('Error').t`You can only leave items that are shared with you`);
        }

        await this.apiService.removeMember(memberUid);
        if (await this.cache.hasSharedWithMeNodeUidsLoaded()) {
            await this.cache.removeSharedWithMeNodeUid(nodeUid);
        }
    }

    async *iterateInvitations(nodeUid?: string, signal?: AbortSignal): AsyncGenerator<ProtonInvitationWithNode> {
        const invitationUids =
            nodeUid !== undefined
                ? this.apiService.iterateNodeInvitationUids(nodeUid, signal)
                : this.apiService.iterateInvitationUids(signal);

        const errors: unknown[] = [];
        for await (const invitationUid of invitationUids) {
            let invitation: ProtonInvitationWithNode;
            try {
                const encryptedInvitation = await this.apiService.getInvitation(invitationUid);
                invitation = await this.cryptoService.decryptInvitationWithNode(encryptedInvitation);
            } catch (error: unknown) {
                errors.push(error);
                continue;
            }
            yield invitation;
        }

        if (errors.length > 0) {
            throw new ProtonDriveError(c('Error').t`Some invitations could not be loaded`, { cause: errors });
        }
    }

    async acceptInvitation(invitationUid: string): Promise<void> {
        const encryptedInvitation = await this.apiService.getInvitation(invitationUid);
        const { base64SessionKeySignature } = await this.cryptoService.acceptInvitation(encryptedInvitation);
        await this.apiService.acceptInvitation(invitationUid, base64SessionKeySignature);
        if (await this.cache.hasSharedWithMeNodeUidsLoaded()) {
            await this.cache.addSharedWithMeNodeUid(encryptedInvitation.node.uid);
        }
    }

    async rejectInvitation(invitationUid: string): Promise<void> {
        await this.apiService.rejectInvitation(invitationUid);
    }

    async *iterateBookmarks(signal?: AbortSignal): AsyncGenerator<MaybeBookmark> {
        for await (const bookmark of this.apiService.iterateBookmarks(signal)) {
            const { url, customPassword, nodeName } = await this.cryptoService.decryptBookmark(bookmark);

            if (!url.ok || !customPassword.ok || !nodeName.ok) {
                yield resultError({
                    uid: bookmark.tokenId,
                    creationTime: bookmark.creationTime,
                    url: url,
                    customPassword,
                    node: {
                        name: nodeName,
                        type: bookmark.node.type,
                        mediaType: bookmark.node.mediaType,
                    },
                });
            } else {
                yield resultOk({
                    uid: bookmark.tokenId,
                    creationTime: bookmark.creationTime,
                    url: url.value,
                    customPassword: customPassword.value,
                    node: {
                        name: nodeName.value,
                        type: bookmark.node.type,
                        mediaType: bookmark.node.mediaType,
                    },
                });
            }
        }
    }

    async createBookmark(token: string, urlPassword: string, customPassword?: string): Promise<void> {
        const encryptedBookmark = await this.cryptoService.encryptBookmark(token, urlPassword, customPassword);
        await this.apiService.createBookmark(encryptedBookmark);
    }

    async deleteBookmark(bookmarkUid: string): Promise<void> {
        const tokenId = bookmarkUid;
        await this.apiService.deleteBookmark(tokenId);
    }
}
