package me.proton.drive.sdk

import kotlinx.coroutines.flow.Flow
import me.proton.drive.sdk.entity.AlbumItem
import me.proton.drive.sdk.entity.AlbumNode
import me.proton.drive.sdk.entity.DriveEvent
import me.proton.drive.sdk.entity.DriveEventId
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.entity.PhotoDuplicateMatchType
import me.proton.drive.sdk.entity.PhotoDuplicateQuery
import me.proton.drive.sdk.entity.PhotoDuplicateResult
import me.proton.drive.sdk.entity.PhotoTagsUpdate
import me.proton.drive.sdk.entity.PhotosDownloaderRequest
import me.proton.drive.sdk.entity.PhotosTimelineItem
import me.proton.drive.sdk.entity.PhotosUploaderRequest
import me.proton.drive.sdk.entity.ScopeId

interface ProtonPhotosClient : ProtonSdkClient {
    fun enumerateTimeline(): Flow<PhotosTimelineItem>
    fun enumerateEvents(scopeId: ScopeId, cursorEventId: DriveEventId? = null): Flow<DriveEvent>
    fun enumerateAlbumNodeUids(): Flow<NodeUid>
    fun enumerateAlbum(albumUid: NodeUid): Flow<AlbumItem>
    fun enumerateSharedWithMeNodeUids(): Flow<NodeUid>
    /**
     * The SDK returns a [SeekableDownloader]. Check for that capability before requesting partial reads.
     * Close any open content before the downloader, then close this client.
     * @throws IllegalStateException once this client is closed.
     */
    suspend fun downloader(request: PhotosDownloaderRequest): Downloader
    /**
     * Close it before this client.
     * @throws IllegalStateException once this client is closed.
     */
    suspend fun uploader(request: PhotosUploaderRequest): Uploader
    fun findPhotoDuplicates(
        queries: List<PhotoDuplicateQuery>,
        matchTypes: Set<PhotoDuplicateMatchType>,
        generateSha1: suspend (queryId: String) -> ByteArray,
    ): Flow<PhotoDuplicateResult>
    fun updatePhotos(updates: List<PhotoTagsUpdate>): Flow<IdentifiedResult<NodeUid, Unit>>
    fun savePhotosToTimeline(photoUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    fun addPhotosToAlbum(albumUid: NodeUid, photoUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    suspend fun deleteAlbum(albumUid: NodeUid, force: Boolean = false, saveToTimeline: Boolean = false)
    suspend fun createAlbum(name: String): AlbumNode
    fun removePhotosFromAlbum(albumUid: NodeUid, photoUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    suspend fun updateAlbum(albumUid: NodeUid, name: String? = null, coverPhotoUid: NodeUid? = null): AlbumNode
}

