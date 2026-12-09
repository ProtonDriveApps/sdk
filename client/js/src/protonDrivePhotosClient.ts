import { getConfig } from './config';
import { DriveCrypto } from './crypto';
import { NullFeatureFlagProvider } from './featureFlags';
import {
    DriveEvent,
    FileDownloader,
    FileUploader,
    Logger,
    MaybeMissingPhotoNode,
    NodeEntity,
    NodeOrUid,
    NodeResult,
    NodeType,
    NonProtonInvitationOrUid,
    PhotoDuplicateMatchType,
    PhotoDuplicateQuery,
    PhotoDuplicateResult,
    PhotoDuplicateStatus,
    PhotoNode,
    PhotoTag,
    ProtonDriveClientContructorParameters,
    ProtonInvitation,
    ProtonInvitationOrUid,
    ProtonInvitationWithNode,
    ReportDirectShareAbuseSettings,
    SDKEvent,
    ShareNodeSettings,
    ShareResult,
    ThumbnailResult,
    ThumbnailType,
    UnshareNodeSettings,
    UploadMetadata,
} from './interface';
import { DriveAPIService } from './internal/apiService';
import { initDownloadModule } from './internal/download';
import {
    CoreApiEvent,
    DriveEventsService,
    DriveListener,
    EventScheduler,
    EventSubscription,
    InternalDriveEvent,
} from './internal/events';
import {
    AlbumItem,
    initPhotoSharesModule,
    initPhotosModule,
    initPhotosNodesModule,
    initPhotoUploadModule,
    PHOTOS_SHARE_TARGET_TYPES,
    TimelineItem,
} from './internal/photos';
import { SDKEvents } from './internal/sdkEvents';
import { initSharesModule } from './internal/shares';
import { initSharingModule } from './internal/sharing';
import { makeNodeUid } from './internal/uids';
import { Telemetry } from './telemetry';
import {
    convertInternalMissingPhotoNodeIterator,
    convertInternalNodePromise,
    convertInternalPhotoNode,
    convertInternalPhotoNodeIterator,
    convertInternalPhotoNodePromise,
    getUid,
    getUids,
} from './transformers';

/**
 * ProtonDrivePhotosClient is the interface to access Photos functionality.
 *
 * The client provides high-level operations for managing photos, albums, sharing,
 * and downloading/uploading photos.
 *
 * @deprecated This is an experimental feature that might change without a warning.
 */
export class ProtonDrivePhotosClient {
    private logger: Logger;
    private sdkEvents: SDKEvents;
    private events: DriveEventsService;
    private photoShares: ReturnType<typeof initPhotoSharesModule>;
    private nodes: ReturnType<typeof initPhotosNodesModule>;
    private sharing: ReturnType<typeof initSharingModule>;
    private download: ReturnType<typeof initDownloadModule>;
    private upload: ReturnType<typeof initPhotoUploadModule>;
    private photos: ReturnType<typeof initPhotosModule>;

    public experimental: {
        /**
         * Experimental feature to return the URL of the node.
         *
         * See `ProtonDriveClient.experimental.getNodeUrl` for more information.
         */
        getNodeUrl: (nodeUid: NodeOrUid) => Promise<string>;
        /**
         * Iterates albums sorted by last activity time (most recent first).
         *
         * @param signal - An optional abort signal to cancel the operation.
         */
        iterateAlbumUids: (signal?: AbortSignal) => AsyncGenerator<string>;
        /**
         * Feed a raw core API event response into the SDK.
         *
         * See `ProtonDriveClient.experimental.processCoreEvent` for more information.
         */
        processCoreEvent: (rawEvent: CoreApiEvent) => Promise<DriveEvent[]>;
    };

    constructor({
        httpClient,
        entitiesCache,
        cryptoCache,
        account,
        openPGPCryptoModule,
        srpModule,
        config,
        telemetry,
        featureFlagProvider,
        latestEventIdProvider,
    }: ProtonDriveClientContructorParameters) {
        if (!telemetry) {
            telemetry = new Telemetry();
        }
        if (!featureFlagProvider) {
            featureFlagProvider = new NullFeatureFlagProvider();
        }
        this.logger = telemetry.getLogger('photos-interface');

        const fullConfig = getConfig(config);
        this.sdkEvents = new SDKEvents(telemetry);
        const cryptoModule = new DriveCrypto(telemetry, openPGPCryptoModule, srpModule);
        const apiService = new DriveAPIService(
            telemetry,
            this.sdkEvents,
            httpClient,
            fullConfig.baseUrl,
            fullConfig.language,
        );
        const coreShares = initSharesModule(telemetry, apiService, entitiesCache, cryptoCache, account, cryptoModule);
        this.photoShares = initPhotoSharesModule(
            telemetry,
            apiService,
            entitiesCache,
            cryptoCache,
            account,
            cryptoModule,
            coreShares,
        );
        this.nodes = initPhotosNodesModule(
            telemetry,
            apiService,
            entitiesCache,
            cryptoCache,
            account,
            cryptoModule,
            this.photoShares,
            fullConfig.clientUid,
        );
        this.photos = initPhotosModule(telemetry, apiService, cryptoModule, this.photoShares, this.nodes.access);
        this.sharing = initSharingModule(
            telemetry,
            apiService,
            entitiesCache,
            account,
            cryptoModule,
            this.photoShares,
            this.nodes.access,
            PHOTOS_SHARE_TARGET_TYPES,
        );
        this.download = initDownloadModule(
            telemetry,
            apiService,
            cryptoModule,
            account,
            this.photoShares,
            this.nodes.access,
            this.nodes.revisions,
        );
        this.upload = initPhotoUploadModule(
            telemetry,
            apiService,
            cryptoModule,
            this.photoShares,
            this.nodes.access,
            fullConfig.clientUid,
        );

        // These are used to keep the internal cache up to date.
        // Listeners receive both public DriveEvents and SDK-only
        // InternalDriveEvents and should filter on event.type.
        const cacheEventListeners: ((event: DriveEvent | InternalDriveEvent) => Promise<void>)[] = [
            this.nodes.eventHandler.updateNodesCacheOnEvent.bind(this.nodes.eventHandler),
            this.sharing.eventHandler.handleDriveEvent.bind(this.sharing.eventHandler),
        ];
        this.events = new DriveEventsService(
            telemetry,
            apiService,
            this.photoShares,
            cacheEventListeners,
            latestEventIdProvider,
        );

        this.experimental = {
            getNodeUrl: async (nodeUid: NodeOrUid) => {
                this.logger.debug(`Getting node URL for ${getUid(nodeUid)}`);
                return this.nodes.access.getNodeUrl(getUid(nodeUid));
            },
            iterateAlbumUids: (signal?: AbortSignal) => {
                this.logger.debug('Iterating album UIDs');
                return this.photos.albums.iterateAlbumUids(signal);
            },
            processCoreEvent: async (rawEvent: CoreApiEvent) => {
                this.logger.debug(`Processing core event ${rawEvent.EventID}`);
                return this.events.processCoreEvent(rawEvent);
            },
        };
    }

    /**
     * Subscribes to the general SDK events.
     *
     * See `ProtonDriveClient.onMessage` for more information.
     */
    onMessage(eventName: SDKEvent, callback: () => void): () => void {
        this.logger.debug(`Subscribing to event ${eventName}`);
        return this.sdkEvents.addListener(eventName, callback);
    }

    /**
     * Provides the remote data updates for all files and folders in a given
     * tree scope.
     *
     * See `ProtonDriveClient.iterateEvents` for more information.
     */
    async *iterateEvents(
        treeEventScopeId: string,
        lastEventId?: string,
        signal?: AbortSignal,
    ): AsyncGenerator<DriveEvent> {
        this.logger.info(`Iterating events for tree scope ${treeEventScopeId}`);
        yield* this.events.iterateEvents(treeEventScopeId, lastEventId, signal);
    }

    /**
     * Provides a scheduler that invokes the callback on a timer for each
     * registered tree event scope.
     *
     * See `ProtonDriveClient.getEventScheduler` for more information.
     */
    async getEventScheduler(callback: (eventTreeScopeId: string) => Promise<void>): Promise<EventScheduler> {
        this.logger.info('Getting event scheduler');
        return this.events.getEventScheduler(callback);
    }

    /**
     * Subscribes to the remote data updates for all files in a tree.
     *
     * See `ProtonDriveClient.subscribeToTreeEvents` for more information.
     *
     * @deprecated Use `iterateEvents` instead.
     */
    async subscribeToTreeEvents(treeEventScopeId: string, callback: DriveListener): Promise<EventSubscription> {
        this.logger.debug('Subscribing to node updates');
        return this.events.subscribeToTreeEvents(treeEventScopeId, callback);
    }

    /**
     * Subscribes to the remote general data updates.
     *
     * See `ProtonDriveClient.subscribeToDriveEvents` for more information.
     *
     * @deprecated Use `experimental.processCoreEvent` instead.
     */
    async subscribeToDriveEvents(callback: DriveListener): Promise<EventSubscription> {
        this.logger.debug('Subscribing to core updates');
        return this.events.subscribeToCoreEvents(callback);
    }

    /**
     * Provides the node UID for the given raw share and node IDs.
     *
     * This is required only for the internal implementation to provide
     * backward compatibility with the old Drive web setup.
     *
     * If you are having volume ID, use `generateNodeUid` instead.
     *
     * @deprecated This method is not part of the public API.
     * @param shareId - Context share of the node.
     * @param nodeId - Node/link ID (not UID).
     * @returns The node UID.
     */
    async getNodeUid(shareId: string, nodeId: string): Promise<string> {
        this.logger.info(`Getting node UID for share ${shareId} and node ${nodeId}`);
        const share = await this.photoShares.loadEncryptedShare(shareId);
        return makeNodeUid(share.volumeId, nodeId);
    }

    /**
     * @returns The root folder to Photos section of the user.
     */
    async getMyPhotosRootFolder(): Promise<NodeEntity> {
        this.logger.info('Getting my photos root folder');
        return convertInternalNodePromise(this.nodes.access.getVolumeRootFolder());
    }

    /**
     * Iterates all the photos for the timeline view.
     *
     * The output includes only necessary information to quickly prepare
     * the whole timeline view with the break-down per month/year and fast
     * scrollbar.
     *
     * Individual photos details must be loaded separately based on what
     * is visible in the UI.
     *
     * The output is sorted by the capture time, starting from the
     * the most recent photos.
     */
    async *iterateTimeline(signal?: AbortSignal): AsyncGenerator<TimelineItem> {
        yield* this.photos.timeline.iterateTimeline(signal);
    }

    /**
     * Iterates the UIDs of the trashed nodes.
     *
     * See `ProtonDriveClient.iterateTrashedNodeUids` for more information.
     */
    async *iterateTrashedNodeUids(signal?: AbortSignal): AsyncGenerator<string> {
        this.logger.info('Iterating trashed node UIDs');
        yield* this.nodes.access.iterateTrashedNodeUids(signal);
    }

    /**
     * Iterates the trashed nodes.
     *
     * See `ProtonDriveClient.iterateTrashedNodes` for more information.
     *
     * @deprecated Use `iterateTrashedNodeUids` instead.
     */
    async *iterateTrashedNodes(signal?: AbortSignal): AsyncGenerator<PhotoNode> {
        this.logger.info('Iterating trashed nodes');
        yield* convertInternalPhotoNodeIterator(this.nodes.access.iterateTrashedNodes(signal));
    }

    /**
     * Iterates the nodes by their UIDs.
     *
     * See `ProtonDriveClient.iterateNodes` for more information.
     */
    async *iterateNodes(nodeUids: NodeOrUid[], signal?: AbortSignal): AsyncGenerator<MaybeMissingPhotoNode> {
        this.logger.info(`Iterating ${nodeUids.length} nodes`);
        // TODO: expose photo type
        yield* convertInternalMissingPhotoNodeIterator(this.nodes.access.iterateNodes(getUids(nodeUids), signal));
    }

    /**
     * Get the node by its UID.
     *
     * See `ProtonDriveClient.getNode` for more information.
     */
    async getNode(nodeUid: NodeOrUid): Promise<PhotoNode> {
        this.logger.info(`Getting node ${getUid(nodeUid)}`);
        return convertInternalPhotoNodePromise(this.nodes.access.getNode(getUid(nodeUid)));
    }

    /**
     * Rename the node.
     *
     * See `ProtonDriveClient.renameNode` for more information.
     */
    async renameNode(nodeUid: NodeOrUid, newName: string): Promise<PhotoNode> {
        this.logger.info(`Renaming node ${getUid(nodeUid)}`);
        return convertInternalPhotoNodePromise(this.nodes.management.renameNode(getUid(nodeUid), newName));
    }

    /**
     * Trash the nodes.
     *
     * See `ProtonDriveClient.trashNodes` for more information.
     */
    async *trashNodes(nodeUids: NodeOrUid[], signal?: AbortSignal): AsyncGenerator<NodeResult> {
        this.logger.info(`Trashing ${nodeUids.length} nodes`);
        yield* this.nodes.management.trashNodes(getUids(nodeUids), signal);
    }

    /**
     * Restore the nodes from the trash to their original place.
     *
     * See `ProtonDriveClient.restoreNodes` for more information.
     */
    async *restoreNodes(nodeUids: NodeOrUid[], signal?: AbortSignal): AsyncGenerator<NodeResult> {
        this.logger.info(`Restoring ${nodeUids.length} nodes`);
        yield* this.nodes.management.restoreNodes(getUids(nodeUids), signal);
    }

    /**
     * Delete the nodes permanently.
     *
     * See `ProtonDriveClient.deleteNodes` for more information.
     */
    async *deleteNodes(nodeUids: NodeOrUid[], signal?: AbortSignal): AsyncGenerator<NodeResult> {
        this.logger.info(`Deleting ${nodeUids.length} nodes`);
        yield* this.nodes.management.deleteTrashedNodes(getUids(nodeUids), signal);
    }

    /**
     * Empty the trash for the photos volume.
     */
    async emptyTrash(): Promise<void> {
        this.logger.info('Emptying photo volume trash');
        return this.nodes.management.emptyTrash();
    }

    /**
     * Iterates the UIDs of the nodes shared by the user.
     *
     * See `ProtonDriveClient.iterateSharedNodeUids` for more information.
     */
    async *iterateSharedNodeUids(signal?: AbortSignal): AsyncGenerator<string> {
        this.logger.info('Iterating shared nodes by me');
        yield* this.sharing.access.iterateSharedNodeUids(signal);
    }

    /**
     * Iterates the UIDs of the nodes shared with the user.
     *
     * See `ProtonDriveClient.iterateSharedWithMeNodeUids` for more information.
     */
    async *iterateSharedWithMeNodeUids(signal?: AbortSignal): AsyncGenerator<string> {
        this.logger.info('Iterating shared nodes with me');
        yield* this.sharing.access.iterateSharedWithMeNodeUids(signal);
    }

    /**
     * Iterates the nodes shared by the user.
     *
     * See `ProtonDriveClient.iterateSharedNodes` for more information.
     *
     * @deprecated Use `iterateSharedNodeUids` instead.
     */
    async *iterateSharedNodes(signal?: AbortSignal): AsyncGenerator<PhotoNode> {
        this.logger.info('Iterating shared nodes by me');
        yield* convertInternalPhotoNodeIterator(this.sharing.access.iterateSharedNodes(signal));
    }

    /**
     * Iterates the nodes shared with the user.
     *
     * See `ProtonDriveClient.iterateSharedNodesWithMe` for more information.
     *
     * @deprecated Use `iterateSharedWithMeNodeUids` instead.
     */
    async *iterateSharedNodesWithMe(signal?: AbortSignal): AsyncGenerator<PhotoNode> {
        this.logger.info('Iterating shared nodes with me');

        for await (const node of this.sharing.access.iterateSharedNodesWithMe(signal)) {
            yield convertInternalPhotoNode(node);
        }
    }

    /**
     * Leave shared node that was previously shared with the user.
     *
     * See `ProtonDriveClient.leaveSharedNode` for more information.
     */
    async leaveSharedNode(nodeUid: NodeOrUid): Promise<void> {
        this.logger.info(`Leaving shared node with me ${getUid(nodeUid)}`);
        await this.sharing.access.removeSharedNodeWithMe(getUid(nodeUid));
    }

    /**
     * Iterates the invitations to shared nodes.
     *
     * See `ProtonDriveClient.iterateInvitations` for more information.
     */
    async *iterateInvitations(signal?: AbortSignal): AsyncGenerator<ProtonInvitationWithNode> {
        this.logger.info('Iterating invitations');
        yield* this.sharing.access.iterateInvitations(undefined, signal);
    }

    /**
     * Accept the invitation to the shared node.
     *
     * See `ProtonDriveClient.acceptInvitation` for more information.
     */
    async acceptInvitation(invitationUid: ProtonInvitationOrUid): Promise<void> {
        this.logger.info(`Accepting invitation ${getUid(invitationUid)}`);
        await this.sharing.access.acceptInvitation(getUid(invitationUid));
    }

    /**
     * Reject the invitation to the shared node.
     *
     * See `ProtonDriveClient.rejectInvitation` for more information.
     */
    async rejectInvitation(invitationUid: ProtonInvitationOrUid): Promise<void> {
        this.logger.info(`Rejecting invitation ${getUid(invitationUid)}`);
        await this.sharing.access.rejectInvitation(getUid(invitationUid));
    }

    /**
     * Get sharing info of the node.
     *
     * See `ProtonDriveClient.getSharingInfo` for more information.
     */
    async getSharingInfo(nodeUid: NodeOrUid): Promise<ShareResult | undefined> {
        this.logger.info(`Getting sharing info for ${getUid(nodeUid)}`);
        return this.sharing.management.getSharingInfo(getUid(nodeUid));
    }

    /**
     * Share or update sharing of the node.
     *
     * See `ProtonDriveClient.shareNode` for more information.
     */
    async shareNode(nodeUid: NodeOrUid, settings: ShareNodeSettings): Promise<ShareResult> {
        this.logger.info(`Sharing node ${getUid(nodeUid)}`);
        return this.sharing.management.shareNode(getUid(nodeUid), settings);
    }

    /**
     * Unshare the node, completely or partially.
     *
     * See `ProtonDriveClient.unshareNode` for more information.
     */
    async unshareNode(nodeUid: NodeOrUid, settings?: UnshareNodeSettings): Promise<ShareResult | undefined> {
        if (!settings) {
            this.logger.info(`Unsharing node ${getUid(nodeUid)}`);
        } else {
            this.logger.info(`Partially unsharing ${getUid(nodeUid)}`);
        }
        return this.sharing.management.unshareNode(getUid(nodeUid), settings);
    }

    /**
     * Convert a non-Proton invitation to an internal invitation.
     * This is called automatically in the background when the SDK receives
     * a metadata update event, but can also be triggered manually.
     *
     * @param nodeUid - Node entity or its UID string.
     * @param invitationOrUid - Non-Proton invitation entity or its UID string.
     */
    async convertNonProtonInvitation(
        nodeUid: NodeOrUid,
        invitationOrUid: NonProtonInvitationOrUid,
    ): Promise<ProtonInvitation> {
        this.logger.info(`Converting non-Proton invitation ${getUid(invitationOrUid)} for node ${getUid(nodeUid)}`);
        return this.sharing.management.convertNonProtonInvitation(getUid(nodeUid), getUid(invitationOrUid));
    }

    /**
     * Resend the invitation email to shared node.
     *
     * See `ProtonDriveClient.resendInvitation` for more information.
     */
    async resendInvitation(
        nodeUid: NodeOrUid,
        invitationUid: ProtonInvitationOrUid | NonProtonInvitationOrUid,
    ): Promise<void> {
        this.logger.info(`Resending invitation ${getUid(invitationUid)}`);
        return this.sharing.management.resendInvitationEmail(getUid(nodeUid), getUid(invitationUid));
    }

    /**
     * Get the file downloader to download the node content.
     *
     * See `ProtonDriveClient.getFileDownloader` for more information.
     */
    async getFileDownloader(nodeUid: NodeOrUid, signal?: AbortSignal): Promise<FileDownloader> {
        this.logger.info(`Getting file downloader for ${getUid(nodeUid)}`);
        return this.download.getFileDownloader(getUid(nodeUid), signal);
    }

    /**
     * Iterates the thumbnails of the given nodes.
     *
     * See `ProtonDriveClient.iterateThumbnails` for more information.
     */
    async *iterateThumbnails(
        nodeUids: NodeOrUid[],
        thumbnailType?: ThumbnailType,
        signal?: AbortSignal,
    ): AsyncGenerator<ThumbnailResult> {
        this.logger.info(`Iterating ${nodeUids.length} thumbnails`);
        yield* this.download.iterateThumbnails(getUids(nodeUids), thumbnailType, signal);
    }

    /**
     * Get the file uploader to upload a new file.
     *
     * See `ProtonDriveClient.getFileUploader` for more information.
     */
    async getFileUploader(
        name: string,
        metadata: UploadMetadata & {
            captureTime?: Date;
            mainPhotoNodeUid?: string;
            tags?: PhotoTag[];
        },
        signal?: AbortSignal,
    ): Promise<FileUploader> {
        this.logger.info(`Getting file uploader`);
        const parentFolderUid = await this.nodes.access.getVolumeRootFolder();
        return this.upload.getFileUploader(getUid(parentFolderUid), name, metadata, signal);
    }

    /**
     * Returns an available name for a new node in the given parent folder.
     *
     * See `ProtonDriveClient.getAvailableName` for more information.
     */
    async getAvailableName(parentFolderUid: NodeOrUid, name: string, nodeType: NodeType): Promise<string> {
        this.logger.info(`Getting available name in photos folder ${getUid(parentFolderUid)}`);
        return this.nodes.management.findAvailableName(getUid(parentFolderUid), name, nodeType);
    }

    /**
     * Check if the photo is a duplicate.
     *
     * For given photo name, find existing photos with the same name
     * in the timeline and check if the photo content is also the same.
     * Only the same name is not considered as duplicate photo because
     * it is expected that there are photos with the same name (e.g.,
     * date as a name from multiple cameras, or rolling number).
     * Only active photos count: trashed, deleted and unfinished photos
     * are not duplicates.
     *
     * The function accepts a callback to generate the SHA1 and it is
     * called only when there is any matching node name hash to avoid
     * computation for every node if its not necessary.
     *
     * @param name - The name of the photo to check for duplicates.
     * @param generateSha1 - A callback to generate the hex string representation of the SHA1 of the photo content.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns True if the photo already exists in the timeline, false otherwise.
     * @deprecated Use `findPhotoDuplicates` with `PhotoDuplicateMatchType.Timeline` instead to look up many photos at once,
     * and ignore the matches with `isUnfinishedUpload` to keep the same behavior.
     */
    async isDuplicatePhoto(name: string, generateSha1: () => Promise<string>, signal?: AbortSignal): Promise<boolean> {
        this.logger.info(`Checking if photo is a duplicate`);
        const results = this.photos.timeline.findPhotoDuplicates(
            [{ queryId: name, name }],
            [PhotoDuplicateMatchType.Timeline],
            generateSha1,
            signal,
        );
        for await (const result of results) {
            if (result.status === PhotoDuplicateStatus.Error) {
                throw result.error;
            }
            return (
                result.status === PhotoDuplicateStatus.Duplicate &&
                result.matches.some(
                    (match) => match.type === PhotoDuplicateMatchType.Timeline && !match.isUnfinishedUpload,
                )
            );
        }
        return false;
    }

    /**
     * Find duplicate photos by name and content.
     *
     * For each queried photo name, find existing photos with the same name
     * and check if the photo content is also the same.
     * Only the same name is not considered as duplicate photo because
     * it is expected that there are photos with the same name (e.g.,
     * date as a name from multiple cameras, or rolling number).
     *
     * The caller chooses which kinds of existing photos count as duplicates
     * with `matchTypes`. A photo of any other kind is ignored. At least one
     * match type is required.
     *
     * - `PhotoDuplicateMatchType.Timeline`: active photos, matched by name and
     *   content, and unfinished uploads (their upload is still in progress, or
     *   it failed and was left behind), matched by name only. The match of an
     *   unfinished upload has `isUnfinishedUpload` and the `clientUid` of the
     *   client that started it, so the caller can know whether it is its own
     *   upload and decide what to do.
     * - `PhotoDuplicateMatchType.Removed`: trashed and deleted photos. Match by name and content.
     *
     * A web upload uses `[Timeline]`, as the user can upload a trashed or
     * deleted photo again. A background sync uses `[Timeline, Removed]`, as it
     * must not upload again what the user trashed or deleted.
     *
     * The names are looked up in batches, and the operation can be
     * cancelled with the abort signal.
     *
     * The function accepts a callback to generate the SHA1 of a queried
     * photo and it is called with the query ID only when an existing
     * active, trashed or deleted photo with the same name remains to compare
     * with, to avoid computation for every photo if its not necessary.
     *
     * One result is yielded per query as soon as it is known, not in the
     * order of the queries. If the SHA1 callback fails, the error is
     * yielded for that query only.
     *
     * @param queries - The photos to check for duplicates, each with a caller-defined query ID and its name.
     * @param matchTypes - The kinds of existing photos that count as duplicates. It cannot be empty.
     * @param generateSha1 - A callback to generate the hex string representation of the SHA1 of the content of the photo with the given query ID.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns An async generator of the result of each query, with its status and, for a duplicate, its matches.
     * @throws Error - When `matchTypes` is empty.
     */
    async *findPhotoDuplicates(
        queries: PhotoDuplicateQuery[],
        matchTypes: PhotoDuplicateMatchType[],
        generateSha1: (queryId: string) => Promise<string>,
        signal?: AbortSignal,
    ): AsyncGenerator<PhotoDuplicateResult> {
        this.logger.info(`Checking if ${queries.length} photo(s) have duplicates`);
        yield* this.photos.timeline.findPhotoDuplicates(queries, matchTypes, generateSha1, signal);
    }

    /**
     * Creates a new album with the given name.
     *
     * @param name - The name for the new album.
     * @returns The created album node.
     */
    async createAlbum(name: string): Promise<PhotoNode> {
        this.logger.info('Creating album');
        return convertInternalPhotoNodePromise(this.photos.albums.createAlbum(name));
    }

    /**
     * Updates an existing album.
     *
     * Updates can include a new name and/or a cover photo.
     *
     * @param nodeUid - The UID of the album to edit.
     * @param updates - The updates to apply.
     * @returns The updated album node.
     */
    async updateAlbum(
        nodeUid: NodeOrUid,
        updates: {
            name?: string;
            coverPhotoNodeUid?: NodeOrUid;
        },
    ): Promise<PhotoNode> {
        this.logger.info(`Updating album ${getUid(nodeUid)}`);
        const coverPhotoNodeUid = updates.coverPhotoNodeUid ? getUid(updates.coverPhotoNodeUid) : undefined;
        return convertInternalPhotoNodePromise(
            this.photos.albums.updateAlbum(getUid(nodeUid), {
                name: updates.name,
                coverPhotoNodeUid,
            }),
        );
    }

    /**
     * Deletes an album.
     *
     * Photos in the timeline will not be deleted. If the album has photos
     * that are not in the timeline (uploaded by another user), the method
     * will throw an error. Then, either the photos must be saved to the
     * timelines with `saveToTimeline` option, or the album must be deleted
     * with `force` option that deletes the photos not in the timeline as well.
     *
     * This operation is irreversible. Both the album and the photos will be
     * permanently deleted, skipping the trash.
     *
     * @param nodeUid - The UID of the album to delete.
     * @param force - Whether to force the deletion.
     */
    async deleteAlbum(nodeUid: NodeOrUid, options: { force?: boolean; saveToTimeline?: boolean } = {}): Promise<void> {
        this.logger.info(`Deleting album ${getUid(nodeUid)}`);
        await this.photos.albums.deleteAlbum(getUid(nodeUid), options);
    }

    /**
     * Iterates the albums.
     *
     * The output is not sorted and the order of the nodes is not guaranteed.
     */
    async *iterateAlbums(signal?: AbortSignal): AsyncGenerator<PhotoNode> {
        this.logger.info('Iterating albums');
        // TODO: expose album type
        yield* convertInternalPhotoNodeIterator(this.photos.albums.iterateAlbums(signal));
    }

    /**
     * Iterates the photo placeholders of the given album.
     *
     * The output is sorted by the capture time, starting from the
     * the most recent photos.
     *
     * @param albumNodeUid - The UID of the album.
     * @param signal - An optional abort the operation.
     */
    async *iterateAlbum(albumNodeUid: NodeOrUid, signal?: AbortSignal): AsyncGenerator<AlbumItem> {
        this.logger.info(`Iterating photos of album ${getUid(albumNodeUid)}`);
        yield* this.photos.albums.iterateAlbum(getUid(albumNodeUid), signal);
    }

    /**
     * Adds photos to an album.
     *
     * Photos are added in batches. Each photo's related photos (e.g., live
     * photo components) are always included with the main photo.
     *
     * The album has a limit of 10,000 photos. If the limit is reached,
     * a `ValidationError` is thrown.
     *
     * @param albumNodeUid - The UID of the album to add photos to.
     * @param photoNodeUids - The UIDs of the photos to add to the album.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns An async generator of the added photo results.
     */
    async *addPhotosToAlbum(
        albumNodeUid: NodeOrUid,
        photoNodeUids: NodeOrUid[],
        signal?: AbortSignal,
    ): AsyncGenerator<NodeResult> {
        this.logger.info(`Adding ${photoNodeUids.length} photos to album ${getUid(albumNodeUid)}`);
        yield* this.photos.albums.addPhotos(getUid(albumNodeUid), getUids(photoNodeUids), signal);
    }

    /**
     * Removes photos from an album.
     *
     * Photos are not deleted, they are just removed from the album.
     * If a photo was added to the timeline by the user, it will remain
     * in the timeline after being removed from the album.
     *
     * @param albumNodeUid - The UID of the album to remove photos from.
     * @param photoNodeUids - The UIDs of the photos to remove from the album.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns An async generator of the removed photo results.
     */
    async *removePhotosFromAlbum(
        albumNodeUid: NodeOrUid,
        photoNodeUids: NodeOrUid[],
        signal?: AbortSignal,
    ): AsyncGenerator<NodeResult> {
        this.logger.info(`Removing ${photoNodeUids.length} photos from album ${getUid(albumNodeUid)}`);
        yield* this.photos.albums.removePhotos(getUid(albumNodeUid), getUids(photoNodeUids), signal);
    }

    /**
     * Saves photos to the timeline.
     *
     * @param photoNodeUids - The UIDs of the photos to save to the timeline.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns An async generator of per-photo results.
     */
    async *savePhotosToTimeline(photoNodeUids: NodeOrUid[], signal?: AbortSignal): AsyncGenerator<NodeResult> {
        this.logger.info(`Saving ${photoNodeUids.length} photos to timeline`);
        yield* this.photos.photos.saveToTimeline(getUids(photoNodeUids), signal);
    }

    /**
     * Updates photos with the given settings: add or remove tags.
     *
     * Assigning a favorite tag to a photo that is not in the timeline will
     * result in a move operation to the timeline. The photo will stay in
     * the album.
     *
     * @param nodeUids - The UIDs of the photos to update.
     * @param settings - addTags: tags to add, removeTags: tags to remove.
     * @param signal - An optional abort signal to cancel the operation.
     * @returns An async generator of per-photo results.
     */
    async *updatePhotos(
        photos: {
            nodeUid: NodeOrUid;
            tagsToAdd?: PhotoTag[];
            tagsToRemove?: PhotoTag[];
        }[],
        signal?: AbortSignal,
    ): AsyncGenerator<NodeResult> {
        this.logger.info(`Updating ${photos.length} photos`);
        yield* this.photos.photos.updatePhotos(
            photos.map((p) => ({
                nodeUid: getUid(p.nodeUid),
                tagsToAdd: p.tagsToAdd || [],
                tagsToRemove: p.tagsToRemove || [],
            })),
            signal,
        );
    }

    /**
     * Report a directly shared node or pending invitation for abuse.
     *
     * See `ProtonDriveClient.reportAbuse` for full documentation.
     */
    async reportAbuse(settings: ReportDirectShareAbuseSettings): Promise<void> {
        this.logger.info(`Reporting abuse for ${settings.invitationUid ? `invitation ${settings.invitationUid}` : `node ${settings.nodeUid}`}`);
        await this.sharing.management.reportAbuse(settings);
    }

    /**
     * Reports that photo nodes were recently accessed by the user.
     *
     * See `ProtonDriveClient.reportRecentlyAccessed` for full documentation.
     */
    async reportRecentlyAccessed(items: { nodeUid: NodeOrUid; accessTime?: Date }[]): Promise<void> {
        this.logger.info(`Reporting ${items.length} recently accessed nodes`);
        await this.photos.photos.reportRecentlyAccessed(
            items.map(({ nodeUid, accessTime }) => ({ nodeUid: getUid(nodeUid), accessTime })),
        );
    }
}
