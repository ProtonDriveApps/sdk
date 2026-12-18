import { c } from 'ttag';

import { PrivateKey, SessionKey } from '../../crypto';
import { NodeWithSameNameExistsValidationError, ValidationError } from '../../errors';
import { Logger, ProtonDriveTelemetry, ThumbnailType, UploadMetadata } from '../../interface';
import { reduceSizePrecision } from '../../telemetry';
import { ErrorCode } from '../apiService';
import { getErrorMessage } from '../errors';
import { generateFileExtendedAttributes } from '../nodes';
import { makeNodeRevisionUid, makeNodeUid, splitNodeUid } from '../uids';
import { UploadAPIService } from './apiService';
import { UploadCryptoService } from './cryptoService';
import { NodeCrypto, NodeRevisionDraft, NodesService } from './interface';

type ConflictErrorDetails = {
    ConflictLinkID: string;
    ConflictRevisionID: string | null;
    ConflictDraftRevisionID: string | null;
    ConflictDraftClientUID: string | null;
};

/**
 * UploadManager is responsible for creating and deleting draft nodes
 * on the server. It handles the creation of draft nodes, including
 * generating the necessary cryptographic keys and metadata.
 */
export class UploadManager {
    protected logger: Logger;

    constructor(
        telemetry: ProtonDriveTelemetry,
        protected apiService: UploadAPIService,
        protected cryptoService: UploadCryptoService,
        protected nodesService: NodesService,
        protected clientUid: string | undefined,
    ) {
        this.logger = telemetry.getLogger('upload');
        this.apiService = apiService;
        this.cryptoService = cryptoService;
        this.nodesService = nodesService;
        this.clientUid = clientUid;
    }

    async createDraftNode(parentFolderUid: string, name: string, metadata: UploadMetadata): Promise<NodeRevisionDraft> {
        const { parentHashKey, ...generatedNodeCrypto } = await this.generateNewFileCrypto(parentFolderUid, name);

        const { nodeUid, nodeRevisionUid } = await this.createDraftOnAPI(
            parentFolderUid,
            parentHashKey,
            name,
            metadata,
            generatedNodeCrypto,
        );

        return {
            nodeUid,
            nodeRevisionUid,
            nodeKeys: {
                key: generatedNodeCrypto.nodeKeys.decrypted.key,
                contentKeyPacketSessionKey: generatedNodeCrypto.contentKey.decrypted.contentKeyPacketSessionKey,
                signingKeys: generatedNodeCrypto.signingKeys,
            },
            parentNodeKeys: {
                hashKey: parentHashKey,
            },
            newNodeInfo: {
                parentUid: parentFolderUid,
                name,
                encryptedName: generatedNodeCrypto.encryptedNode.encryptedName,
                hash: generatedNodeCrypto.encryptedNode.hash,
            },
        };
    }

    async generateNewFileCrypto(
        parentFolderUid: string,
        name: string,
    ): Promise<NodeCrypto & { parentHashKey: Uint8Array<ArrayBuffer> }> {
        const parentKeys = await this.nodesService.getNodeKeys(parentFolderUid);
        if (!parentKeys.hashKey) {
            throw new ValidationError(c('Error').t`Creating files in non-folders is not allowed`);
        }

        const generatedNodeCrypto = await this.cryptoService.generateFileCrypto(
            parentFolderUid,
            { key: parentKeys.key, hashKey: parentKeys.hashKey },
            name,
        );

        return {
            ...generatedNodeCrypto,
            parentHashKey: parentKeys.hashKey,
        };
    }

    async getExistingFileNodeCrypto(nodeUid: string): Promise<{
        key: PrivateKey;
        contentKeyPacket: Uint8Array<ArrayBuffer>;
        contentKeyPacketSessionKey: SessionKey;
        signingKeys: NodeCrypto['signingKeys'];
    }> {
        const node = await this.nodesService.getNode(nodeUid);
        const nodeKeys = await this.nodesService.getNodeKeys(nodeUid);

        if (!node.activeRevision || !nodeKeys.contentKeyPacketSessionKey) {
            throw new ValidationError(c('Error').t`You can only upload a new version to a file`);
        }

        if (!nodeKeys.contentKeyPacket) {
            throw new ValidationError(c('Error').t`This file version could not be uploaded`);
        }

        const signingKeys = await this.cryptoService.getSigningKeysForExistingNode({
            nodeUid,
            parentNodeUid: node.parentUid,
        });

        return {
            key: nodeKeys.key,
            contentKeyPacket: nodeKeys.contentKeyPacket,
            contentKeyPacketSessionKey: nodeKeys.contentKeyPacketSessionKey,
            signingKeys,
        };
    }

    private async createDraftOnAPI(
        parentFolderUid: string,
        parentHashKey: Uint8Array<ArrayBuffer>,
        name: string,
        metadata: UploadMetadata,
        generatedNodeCrypto: NodeCrypto,
    ): Promise<{
        nodeUid: string;
        nodeRevisionUid: string;
    }> {
        try {
            const result = await this.apiService.createDraft(parentFolderUid, {
                armoredEncryptedName: generatedNodeCrypto.encryptedNode.encryptedName,
                hash: generatedNodeCrypto.encryptedNode.hash,
                mediaType: metadata.mediaType,
                intendedUploadSize:
                    metadata.expectedSize !== null ? reduceSizePrecision(metadata.expectedSize) : undefined,
                armoredNodeKey: generatedNodeCrypto.nodeKeys.encrypted.armoredKey,
                armoredNodePassphrase: generatedNodeCrypto.nodeKeys.encrypted.armoredPassphrase,
                armoredNodePassphraseSignature: generatedNodeCrypto.nodeKeys.encrypted.armoredPassphraseSignature,
                base64ContentKeyPacket: generatedNodeCrypto.contentKey.encrypted.base64ContentKeyPacket,
                armoredContentKeyPacketSignature:
                    generatedNodeCrypto.contentKey.encrypted.armoredContentKeyPacketSignature,
                signatureEmail: generatedNodeCrypto.signingKeys.email,
            });
            return result;
        } catch (error: unknown) {
            return this.handleConflictError(parentFolderUid, metadata, error, async () => {
                return this.createDraftOnAPI(parentFolderUid, parentHashKey, name, metadata, generatedNodeCrypto);
            });
        }
    }

    async uploadFile(
        parentFolderUid: string,
        nodeCrypto: NodeCrypto,
        metadata: UploadMetadata,
        commitPayload: {
            armoredManifestSignature: string;
            armoredExtendedAttributes: string;
            checksumVerified?: boolean;
        },
        encryptedBlock:
            | {
                  encryptedData: Uint8Array<ArrayBuffer>;
                  armoredSignature: string;
                  verificationToken: Uint8Array<ArrayBuffer>;
              }
            | undefined,
        encryptedThumbnails: { type: ThumbnailType; encryptedData: Uint8Array<ArrayBuffer> }[],
        signal?: AbortSignal,
    ): Promise<{ nodeUid: string; nodeRevisionUid: string }> {
        try {
            const result = await this.apiService.uploadSmallFile(
                parentFolderUid,
                {
                    armoredEncryptedName: nodeCrypto.encryptedNode.encryptedName,
                    hash: nodeCrypto.encryptedNode.hash,
                    mediaType: metadata.mediaType ?? 'application/octet-stream',
                    armoredNodeKey: nodeCrypto.nodeKeys.encrypted.armoredKey,
                    armoredNodePassphrase: nodeCrypto.nodeKeys.encrypted.armoredPassphrase,
                    armoredNodePassphraseSignature: nodeCrypto.nodeKeys.encrypted.armoredPassphraseSignature,
                    base64ContentKeyPacket: nodeCrypto.contentKey.encrypted.base64ContentKeyPacket,
                    armoredContentKeyPacketSignature: nodeCrypto.contentKey.encrypted.armoredContentKeyPacketSignature,
                    armoredExtendedAttributes: commitPayload.armoredExtendedAttributes,
                    signatureEmail: nodeCrypto.signingKeys.email ?? null,
                },
                {
                    armoredManifestSignature: commitPayload.armoredManifestSignature,
                    checksumVerified: commitPayload.checksumVerified,
                    block: encryptedBlock
                        ? {
                              encryptedData: encryptedBlock.encryptedData,
                              armoredSignature: encryptedBlock.armoredSignature,
                              verificationToken: encryptedBlock.verificationToken,
                          }
                        : undefined,
                    thumbnails: encryptedThumbnails,
                },
                signal,
            );
            return result;
        } catch (error: unknown) {
            return this.handleConflictError(parentFolderUid, metadata, error, async () => {
                return this.uploadFile(
                    parentFolderUid,
                    nodeCrypto,
                    metadata,
                    commitPayload,
                    encryptedBlock,
                    encryptedThumbnails,
                    signal,
                );
            });
        }
    }

    async uploadSmallRevision(
        nodeUid: string,
        nodeCrypto: Pick<NodeCrypto, 'signingKeys'>,
        metadata: UploadMetadata,
        commitPayload: {
            armoredManifestSignature: string;
            armoredExtendedAttributes: string;
        },
        encryptedBlock:
            | {
                  encryptedData: Uint8Array<ArrayBuffer>;
                  armoredSignature: string;
                  verificationToken: Uint8Array<ArrayBuffer>;
              }
            | undefined,
        encryptedThumbnails: { type: ThumbnailType; encryptedData: Uint8Array<ArrayBuffer> }[],
        signal?: AbortSignal,
    ): Promise<{ nodeUid: string; nodeRevisionUid: string }> {
        const node = await this.nodesService.getNode(nodeUid);
        if (!node.activeRevision) {
            throw new ValidationError(c('Error').t`File has no revision`);
        }
        const currentRevisionUid = node.activeRevision.uid;
        const uploadSmallRevision = () =>
            this.apiService.uploadSmallRevision(
                nodeUid,
                currentRevisionUid,
                {
                    signatureEmail: nodeCrypto.signingKeys.email ?? null,
                    armoredExtendedAttributes: commitPayload.armoredExtendedAttributes,
                },
                {
                    armoredManifestSignature: commitPayload.armoredManifestSignature,
                    block: encryptedBlock,
                    thumbnails: encryptedThumbnails,
                },
                signal,
            );
        let result;
        try {
            result = await uploadSmallRevision();
        } catch (error: unknown) {
            result = await this.handleDraftRevisionConflictError(nodeUid, metadata, error, uploadSmallRevision);
        }
        await this.nodesService.notifyNodeChanged(nodeUid);
        return result;
    }

    private async handleConflictError(
        parentFolderUid: string,
        metadata: UploadMetadata,
        error: unknown,
        onRetryAfterDraftDeleted: () => Promise<{ nodeUid: string; nodeRevisionUid: string }>,
    ): Promise<{ nodeUid: string; nodeRevisionUid: string }> {
        if (error instanceof ValidationError) {
            if (error.code === ErrorCode.ALREADY_EXISTS) {
                this.logger.info(`Node with given name already exists`);

                const typedDetails = error.details as ConflictErrorDetails | undefined;
                const { volumeId } = splitNodeUid(parentFolderUid);

                let draftDeleted = false;
                if (typedDetails?.ConflictDraftRevisionID && this.canDeleteConflictingDraft(metadata, typedDetails)) {
                    if (typedDetails.ConflictRevisionID) {
                        // The node has an active revision, so only the
                        // unfinished revision can be deleted, not the node.
                        draftDeleted = await this.deleteConflictingDraftRevision(
                            makeNodeRevisionUid(
                                volumeId,
                                typedDetails.ConflictLinkID,
                                typedDetails.ConflictDraftRevisionID,
                            ),
                        );
                    } else {
                        draftDeleted = await this.deleteConflictingDraftNode(
                            makeNodeUid(volumeId, typedDetails.ConflictLinkID),
                        );
                    }
                }

                // Only deleting the draft node frees the name. If the node
                // has an active revision, retry would fail again and the
                // application must upload a new revision instead.
                if (draftDeleted && !typedDetails?.ConflictRevisionID) {
                    return onRetryAfterDraftDeleted();
                }

                const existingNodeUid = typedDetails ? makeNodeUid(volumeId, typedDetails.ConflictLinkID) : undefined;

                throw new NodeWithSameNameExistsValidationError(
                    error.message,
                    error.code,
                    existingNodeUid,
                    !!typedDetails?.ConflictDraftRevisionID && !draftDeleted,
                );
            }
        }
        throw error;
    }

    private async handleDraftRevisionConflictError<T>(
        nodeUid: string,
        metadata: UploadMetadata,
        error: unknown,
        onRetryAfterDraftDeleted: () => Promise<T>,
    ): Promise<T> {
        if (error instanceof ValidationError) {
            if (error.code === ErrorCode.ALREADY_EXISTS) {
                this.logger.info(`Node already has draft revision`);

                const typedDetails = error.details as ConflictErrorDetails | undefined;

                if (typedDetails?.ConflictDraftRevisionID && this.canDeleteConflictingDraft(metadata, typedDetails)) {
                    const { volumeId, nodeId } = splitNodeUid(nodeUid);
                    const draftDeleted = await this.deleteConflictingDraftRevision(
                        makeNodeRevisionUid(volumeId, nodeId, typedDetails.ConflictDraftRevisionID),
                    );
                    if (draftDeleted) {
                        return onRetryAfterDraftDeleted();
                    }
                }

                throw new NodeWithSameNameExistsValidationError(
                    error.message,
                    error.code,
                    nodeUid,
                    !!typedDetails?.ConflictDraftRevisionID,
                );
            }
        }
        throw error;
    }

    private canDeleteConflictingDraft(metadata: UploadMetadata, details: ConflictErrorDetails): boolean {
        // If the client doesn't specify the client UID, it should
        // never be considered own draft.
        const isOwnDraft = !!this.clientUid && details.ConflictDraftClientUID === this.clientUid;
        if (isOwnDraft || metadata.overrideExistingDraftByOtherClient) {
            return true;
        }
        this.logger.warn(`Existing draft conflict by another client ${details.ConflictDraftClientUID}`);
        return false;
    }

    private async deleteConflictingDraftNode(nodeUid: string): Promise<boolean> {
        try {
            this.logger.warn(`Deleting existing draft node ${nodeUid}`);
            await this.apiService.deleteDraft(nodeUid);
            return true;
        } catch (error: unknown) {
            // Do not throw, let throw the conflict error.
            this.logger.error('Failed to delete existing draft node', error);
            return false;
        }
    }

    private async deleteConflictingDraftRevision(nodeRevisionUid: string): Promise<boolean> {
        try {
            this.logger.warn(`Deleting existing draft revision ${nodeRevisionUid}`);
            await this.apiService.deleteDraftRevision(nodeRevisionUid);
            return true;
        } catch (error: unknown) {
            // Do not throw, let throw the conflict error.
            this.logger.error('Failed to delete existing draft revision', error);
            return false;
        }
    }

    async deleteDraftNode(nodeUid: string): Promise<void> {
        try {
            await this.apiService.deleteDraft(nodeUid);
        } catch (error: unknown) {
            // Only log the error but do not fail the operation as we are
            // deleting draft only when somethign fails and original error
            // will bubble up.
            this.logger.error('Failed to delete draft node', error);
        }
    }

    async createDraftRevision(nodeUid: string, metadata: UploadMetadata): Promise<NodeRevisionDraft> {
        const node = await this.nodesService.getNode(nodeUid);
        const nodeKeys = await this.nodesService.getNodeKeys(nodeUid);

        if (!node.activeRevision || !nodeKeys.contentKeyPacketSessionKey) {
            throw new ValidationError(c('Error').t`You can only upload a new version to a file`);
        }

        const signingKeys = await this.cryptoService.getSigningKeysForExistingNode({
            nodeUid,
            parentNodeUid: node.parentUid,
        });

        const revision = {
            currentRevisionUid: node.activeRevision.uid,
            intendedUploadSize: metadata.expectedSize !== null ? reduceSizePrecision(metadata.expectedSize) : undefined,
        };
        let nodeRevisionUid: string;
        try {
            ({ nodeRevisionUid } = await this.apiService.createDraftRevision(nodeUid, revision));
        } catch (error: unknown) {
            ({ nodeRevisionUid } = await this.handleDraftRevisionConflictError(nodeUid, metadata, error, async () => {
                return this.apiService.createDraftRevision(nodeUid, revision);
            }));
        }

        return {
            nodeUid,
            nodeRevisionUid,
            nodeKeys: {
                key: nodeKeys.key,
                contentKeyPacketSessionKey: nodeKeys.contentKeyPacketSessionKey,
                signingKeys,
            },
        };
    }

    async deleteDraftRevision(nodeRevisionUid: string): Promise<void> {
        try {
            await this.apiService.deleteDraftRevision(nodeRevisionUid);
        } catch (error: unknown) {
            // Only log the error but do not fail the operation as we are
            // deleting draft only when somethign fails and original error
            // will bubble up.
            this.logger.error('Failed to delete draft node revision', error);
        }
    }

    async commitDraft(
        nodeRevisionDraft: NodeRevisionDraft,
        manifest: Uint8Array<ArrayBuffer>,
        extendedAttributes: {
            modificationTime?: Date | string;
            size: number;
            blockSizes: number[];
            digests: {
                sha1: string;
            };
        },
        additionalExtendedAttributes?: object,
        integrityInfo?: { checksumVerified: boolean },
    ): Promise<void> {
        const generatedExtendedAttributes = generateFileExtendedAttributes(
            extendedAttributes,
            additionalExtendedAttributes,
        );
        const nodeCommitCrypto = await this.cryptoService.commitFile(
            nodeRevisionDraft.nodeKeys,
            manifest,
            generatedExtendedAttributes,
        );
        try {
            await this.apiService.commitDraftRevision(nodeRevisionDraft.nodeRevisionUid, {
                ...nodeCommitCrypto,
                ...integrityInfo,
            });
        } catch (error: unknown) {
            // Commit might be sent but due to network error no response is
            // received. In this case, API service automatically retries the
            // request. If the first attempt passed, it will fail on the second
            // attempt. We need to check if the revision was actually committed.
            let isRevisionUploaded;
            try {
                isRevisionUploaded = await this.apiService.isRevisionUploaded(nodeRevisionDraft.nodeRevisionUid);
            } catch (catchError: unknown) {
                this.logger.warn(`Failed to check if revision was committed: ${getErrorMessage(catchError)}`);
                throw error; // Throw original error, not the checking one.
            }
            if (!isRevisionUploaded) {
                this.logger.debug(`Revision was not committed`);
                throw error;
            }
            this.logger.warn(`Node commit failed but node was committed successfully ${nodeRevisionDraft.nodeUid}`);
        }
        await this.notifyNodeUploaded(nodeRevisionDraft);
    }

    protected async notifyNodeUploaded(nodeRevisionDraft: NodeRevisionDraft): Promise<void> {
        // If new revision to existing node was created, invalidate the node.
        if (!nodeRevisionDraft.newNodeInfo) {
            await this.nodesService.notifyNodeChanged(nodeRevisionDraft.nodeUid);
        }
    }
}
