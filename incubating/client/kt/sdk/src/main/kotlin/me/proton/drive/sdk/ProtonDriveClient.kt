package me.proton.drive.sdk

import kotlinx.coroutines.flow.Flow
import me.proton.drive.sdk.entity.Device
import me.proton.drive.sdk.entity.DeviceType
import me.proton.drive.sdk.entity.DeviceUid
import me.proton.drive.sdk.entity.DriveSearchLogicalIndex
import me.proton.drive.sdk.entity.DriveSearchWorkSchedule
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.SearchHit
import me.proton.drive.sdk.entity.DriveEvent
import me.proton.drive.sdk.entity.DriveEventId
import me.proton.drive.sdk.entity.FileDownloaderRequest
import me.proton.drive.sdk.entity.FileRevisionUploaderRequest
import me.proton.drive.sdk.entity.AvailableNameTarget
import me.proton.drive.sdk.entity.FileUploaderRequest
import me.proton.drive.sdk.entity.FolderNode
import me.proton.drive.sdk.entity.NodeMoveItem
import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.entity.ScopeId
import java.time.OffsetDateTime

interface ProtonDriveClient : ProtonSdkClient {
    suspend fun getAvailableName(parentFolderUid: NodeUid, name: String, target: AvailableNameTarget): String
    fun moveNodes(items: List<NodeMoveItem>, targetParentFolderUid: NodeUid): Flow<IdentifiedResult<NodeUid, Unit>>
    suspend fun createFolder(
        parentFolderUid: NodeUid,
        name: String,
        lastModificationTime: OffsetDateTime? = null,
    ): FolderNode
    suspend fun getMyFilesFolder(): FolderNode
    fun enumerateFolderChildrenNodeUids(folderUid: NodeUid): Flow<NodeUid>
    fun enumerateEvents(scopeId: ScopeId, cursorEventId: DriveEventId? = null): Flow<DriveEvent>
    /**
     * The SDK returns a [SeekableDownloader]. Check for that capability before requesting partial reads.
     * Close any open content before the downloader, then close this client.
     * @throws IllegalStateException once this client is closed.
     */
    suspend fun downloader(request: FileDownloaderRequest): Downloader
    /**
     * Close it before this client.
     * @throws IllegalStateException once this client is closed.
     */
    suspend fun uploader(request: FileUploaderRequest): Uploader
    /**
     * Close it before this client.
     * @throws IllegalStateException once this client is closed.
     */
    suspend fun uploader(request: FileRevisionUploaderRequest): Uploader
    fun enumerateSharedWithMeNodeUids(): Flow<NodeUid>
    fun enumerateDevices(): Flow<Device>
    suspend fun createDevice(name: String, type: DeviceType): Device
    suspend fun renameDevice(deviceUid: DeviceUid, name: String): Device
    suspend fun deleteDevice(deviceUid: DeviceUid)

    @ExperimentalSearchApi
    suspend fun updateSearchIndexes(): DriveSearchWorkSchedule

    @ExperimentalSearchApi
    suspend fun processSearchExtractionQueue(): DriveSearchWorkSchedule

    @ExperimentalSearchApi
    suspend fun removeNodeFromSearchIndexes(nodeUids: List<NodeUid>)

    @ExperimentalSearchApi
    fun query(index: DriveSearchLogicalIndex, query: String): Flow<SearchHit>
}

