package me.proton.drive.sdk

import kotlinx.coroutines.flow.Flow
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.Node
import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.entity.RecentlyAccessedReportItem
import me.proton.drive.sdk.entity.RevisionUid
import me.proton.drive.sdk.entity.ThumbnailType

interface ProtonSdkClient : AutoCloseable {
    /**
     * Emits one [IdentifiedResult] per distinct revision UID, in no guaranteed order.
     *
     * An [IdentifiedResult.Success] holds the decrypted thumbnail data and an [IdentifiedResult.Failure] holds
     * the exception that prevented it. A revision with no thumbnail available is a failure whose
     * `error.error?.additionalData` is [ProtonSdkError.Data.ThumbnailNotFound]. Check the failure itself,
     * not its cause, and not only its error code, which other API errors can carry too.
     * The failure of one revision does not stop the flow.
     */
    fun enumerateThumbnails(revisionUids: List<RevisionUid>, type: ThumbnailType): Flow<IdentifiedResult<RevisionUid, ByteArray>>
    suspend fun getNode(nodeUid: NodeUid): Node?
    fun trashNodes(nodeUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    fun deleteNodes(nodeUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    fun restoreNodes(nodeUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Unit>>
    fun enumerateTrashNodeUids(): Flow<NodeUid>
    suspend fun emptyTrash()
    fun enumerateSharedNodeUids(): Flow<NodeUid>
    suspend fun leaveSharedNode(nodeUid: NodeUid)
    suspend fun reportRecentlyAccessed(items: List<RecentlyAccessedReportItem>)

    /**
     * Emits one [IdentifiedResult] per requested UID, in no guaranteed order.
     *
     * A node that does not exist or is not accessible to the user is an [IdentifiedResult.Failure] whose
     * `error.error?.additionalData` is [ProtonSdkError.Data.NodeNotFound]. Check the failure itself,
     * not its cause, and not only its error code, which other API errors can carry too.
     * Any other failure means that the node may still exist, so do not treat it as deleted.
     * The failure of one node does not stop the flow.
     */
    fun enumerateNodes(nodeUids: List<NodeUid>): Flow<IdentifiedResult<NodeUid, Node>>
}
