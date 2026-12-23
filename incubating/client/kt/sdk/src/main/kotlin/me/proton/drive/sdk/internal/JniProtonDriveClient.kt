package me.proton.drive.sdk.internal

import com.google.protobuf.Any
import com.google.protobuf.StringValue
import com.google.protobuf.kotlin.toByteString
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.channels.ProducerScope
import me.proton.drive.sdk.converter.DeviceConverter
import me.proton.drive.sdk.converter.DriveSearchWorkScheduleConverter
import me.proton.drive.sdk.converter.NodeConverter
import me.proton.drive.sdk.converter.NodeResultListResponseConverter
import me.proton.drive.sdk.extension.asCallback
import me.proton.drive.sdk.entity.ClientCreateRequest
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.extension.LongResponseCallback
import me.proton.drive.sdk.extension.StringResponseCallback
import me.proton.drive.sdk.extension.UnitResponseCallback
import me.proton.drive.sdk.extension.asCallback
import me.proton.drive.sdk.extension.asNullableCallback
import me.proton.drive.sdk.extension.toFolder
import proton.drive.sdk.ProtonDriveSdk
import proton.drive.sdk.ProtonDriveSdk.HttpRequest
import proton.drive.sdk.ProtonDriveSdk.HttpResponse
import proton.drive.sdk.ProtonDriveSdk.MetricEvent
import proton.drive.sdk.driveClientCreateRequest
import proton.drive.sdk.driveClientFreeRequest
import proton.drive.sdk.httpClient
import proton.drive.sdk.protonDriveClientOptions
import proton.drive.sdk.request
import proton.drive.sdk.secondLevelCacheConfiguration
import proton.drive.sdk.telemetry

class JniProtonDriveClient internal constructor() : JniBaseProtonDriveSdk() {

    suspend fun create(
        coroutineScope: CoroutineScope,
        request: ClientCreateRequest,
        httpResponseReadPointer: Long,
        onHttpClientRequest: suspend (HttpRequest) -> HttpResponse,
        onAccountRequest: suspend (ProtonDriveSdk.AccountRequest) -> Any,
        onRecordMetric: suspend (MetricEvent) -> Unit,
        onFeatureEnabled: suspend (String) -> Boolean,
    ) = executePersistent(name = "create", callback = LongResponseCallback, clientBuilder = { response ->
        ProtonDriveSdkNativeClient(
            name = method("create"),
            response = response,
            httpClientRequest = onHttpClientRequest,
            accountRequest = onAccountRequest,
            logger = internalLogger,
            recordMetric = onRecordMetric,
            featureEnabled = onFeatureEnabled,
            coroutineScopeProvider = { coroutineScope },
        )
    }, requestBuilder = { _ ->
        request {
            driveClientCreate = driveClientCreateRequest {
                baseUrl = request.baseUrl
                httpClient = httpClient {
                    requestFunction = ProtonDriveSdkNativeClient.getHttpClientRequestPointer()
                    responseContentReadAction = httpResponseReadPointer
                    responseContentDisposeAction = ProtonDriveSdkNativeClient.getDisposePointer()
                    cancellationAction = JniJob.getCancelPointer()
                }
                accountRequestAction = ProtonDriveSdkNativeClient.getAccountRequestPointer()
                telemetry = telemetry {
                    loggerProviderHandle = request.loggerProvider.handle
                    recordMetricAction = ProtonDriveSdkNativeClient.getRecordMetricPointer()
                }
                featureEnabledFunction = ProtonDriveSdkNativeClient.getFeatureEnabledPointer()
                request.secondLevelCache?.let { cache ->
                    secondLevelCache = secondLevelCacheConfiguration {
                        cachePath = cache.cachePath
                        secretsEncryptionKey = cache.secretsEncryptionKey.toByteString()
                    }
                }
                request.searchIndexPath?.let { searchIndexPath = it }
                clientOptions = protonDriveClientOptions {
                    request.bindingsLanguage?.let { bindingsLanguage = it }
                    request.uid?.let { uid = it }
                    request.apiCallTimeout?.let { apiCallTimeout = it }
                    request.storageCallTimeout?.let { storageCallTimeout = it }
                    request.blockTransferParallelism?.let { blockTransferParallelism = it }
                    request.firstLevelCacheMaxEntryCount?.let { firstLevelCacheMaxEntryCount = it }
                }
            }
        }
    })

    suspend fun getAvailableName(
        request: ProtonDriveSdk.DriveClientGetAvailableNameRequest,
    ): String = executeOnce("getAvailableName", StringResponseCallback) {
        driveClientGetAvailableName = request
    }

    suspend fun enumerateNodes(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientEnumerateNodesRequest,
        yield: suspend (ProtonDriveSdk.IdentifiedNodeResult) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.IdentifiedNodeResult::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientEnumerateNodes = request
    }

    suspend fun moveNodes(
        coroutineScope: ProducerScope<IdentifiedResult<NodeUid, Unit>>,
        request: ProtonDriveSdk.DriveClientMoveNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "moveNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientMoveNodes = request
    }

    suspend fun enumerateThumbnails(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientEnumerateThumbnailsRequest,
        yield: suspend (ProtonDriveSdk.RevisionThumbnail) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateThumbnails",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.RevisionThumbnail::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientEnumerateThumbnails = request
    }

    suspend fun createFolder(
        request: ProtonDriveSdk.DriveClientCreateFolderRequest,
    ): ProtonDriveSdk.FolderNode = executeOnce("createFolder", NodeConverter().asCallback) {
        driveClientCreateFolder = request
    }.toFolder()

    suspend fun getMyFilesFolder(
        request: ProtonDriveSdk.DriveClientGetMyFilesFolderRequest,
    ): ProtonDriveSdk.FolderNode = executeOnce("getMyFilesFolder", NodeConverter().asCallback) {
        driveClientGetMyFilesFolder = request
    }.toFolder()

    suspend fun getNode(
        request: ProtonDriveSdk.DriveClientGetNodeRequest,
    ): ProtonDriveSdk.Node? =
        executeOnce("getNode", NodeConverter().asNullableCallback) {
            driveClientGetNode = request
        }

    suspend fun enumerateFolderChildrenNodeUids(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientEnumerateFolderChildrenRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateFolderChildrenNodeUids",
        callback = UnitResponseCallback,
        yield = yield,
        parser = StringValue::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientEnumerateFolderChildren = request
    }

    suspend fun enumerateEvents(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientEnumerateEventsRequest,
        yield: suspend (ProtonDriveSdk.DriveEvent) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateEvents",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.DriveEvent::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientEnumerateEvents = request
    }

    suspend fun trashNodes(
        coroutineScope: ProducerScope<IdentifiedResult<NodeUid, Unit>>,
        request: ProtonDriveSdk.DriveClientTrashNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "trashNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientTrashNodes = request
    }

    suspend fun deleteNodes(
        coroutineScope: ProducerScope<IdentifiedResult<NodeUid, Unit>>,
        request: ProtonDriveSdk.DriveClientDeleteNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "deleteNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientDeleteNodes = request
    }

    suspend fun restoreNodes(
        coroutineScope: ProducerScope<IdentifiedResult<NodeUid, Unit>>,
        request: ProtonDriveSdk.DriveClientRestoreNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "restoreNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientRestoreNodes = request
    }

    suspend fun enumerateTrash(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DriveClientEnumerateTrashRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateTrash",
        callback = UnitResponseCallback,
        yield = yield,
        parser = StringValue::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        driveClientEnumerateTrash = request
    }

    suspend fun enumerateSharedNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DriveClientEnumerateSharedNodeUidsRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateSharedNodeUids",
        callback = UnitResponseCallback,
        yield = yield,
        parser = StringValue::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        driveClientEnumerateSharedNodeUids = request
    }

    suspend fun enumerateSharedWithMeNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DriveClientEnumerateSharedWithMeNodeUidsRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateSharedWithMeNodeUids",
        callback = UnitResponseCallback,
        yield = yield,
        parser = StringValue::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        driveClientEnumerateSharedWithMeNodeUids = request
    }

    suspend fun emptyTrash(
        request: ProtonDriveSdk.DriveClientEmptyTrashRequest,
    ): Unit = executeOnce("emptyTrash", UnitResponseCallback) {
        driveClientEmptyTrash = request
    }

    suspend fun leaveSharedNode(
        request: ProtonDriveSdk.DriveClientLeaveSharedNodeRequest,
    ): Unit = executeOnce("leaveSharedNode", UnitResponseCallback) {
        driveClientLeaveSharedNode = request
    }

    suspend fun reportRecentlyAccessed(
        request: ProtonDriveSdk.DriveClientReportRecentlyAccessedRequest,
    ): Unit = executeOnce("reportRecentlyAccessed", UnitResponseCallback) {
        driveClientReportRecentlyAccessed = request
    }

    suspend fun enumerateDevices(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientEnumerateDevicesRequest,
        yield: suspend (ProtonDriveSdk.Device) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateDevices",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.Device::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientEnumerateDevices = request
    }

    suspend fun createDevice(
        request: ProtonDriveSdk.DriveClientCreateDeviceRequest,
    ): ProtonDriveSdk.Device = executeOnce("createDevice", DeviceConverter().asCallback) {
        driveClientCreateDevice = request
    }

    suspend fun renameDevice(
        request: ProtonDriveSdk.DriveClientRenameDeviceRequest,
    ): ProtonDriveSdk.Device = executeOnce("renameDevice", DeviceConverter().asCallback) {
        driveClientRenameDevice = request
    }

    suspend fun deleteDevice(
        request: ProtonDriveSdk.DriveClientDeleteDeviceRequest,
    ): Unit = executeOnce("deleteDevice", UnitResponseCallback) {
        driveClientDeleteDevice = request
    }

    suspend fun updateSearchIndexes(
        request: ProtonDriveSdk.DriveClientUpdateSearchIndexesRequest,
    ): ProtonDriveSdk.DriveSearchWorkSchedule = executeOnce(
        "updateSearchIndexes",
        DriveSearchWorkScheduleConverter().asCallback,
    ) {
        driveClientUpdateSearchIndexes = request
    }

    suspend fun processSearchExtractionQueue(
        request: ProtonDriveSdk.DriveClientProcessSearchExtractionQueueRequest,
    ): ProtonDriveSdk.DriveSearchWorkSchedule = executeOnce(
        "processSearchExtractionQueue",
        DriveSearchWorkScheduleConverter().asCallback,
    ) {
        driveClientProcessSearchExtractionQueue = request
    }

    suspend fun removeNodeFromSearchIndexes(
        request: ProtonDriveSdk.DriveClientRemoveNodeFromSearchIndexesRequest,
    ): Unit = executeOnce("removeNodeFromSearchIndexes", UnitResponseCallback) {
        driveClientRemoveNodeFromSearchIndexes = request
    }

    suspend fun query(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DriveClientQueryRequest,
        yield: suspend (ProtonDriveSdk.SearchHit) -> Unit,
    ): Unit = executeEnumerate(
        name = "query",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.SearchHit::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        driveClientQuery = request
    }

    fun free(handle: Long) {
        dispatchAndRelease("free") {
            driveClientFree = driveClientFreeRequest {
                clientHandle = handle
            }
        }
    }
}
