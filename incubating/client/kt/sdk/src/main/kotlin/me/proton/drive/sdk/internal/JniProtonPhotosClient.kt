package me.proton.drive.sdk.internal

import com.google.protobuf.Any
import com.google.protobuf.StringValue
import com.google.protobuf.kotlin.toByteString
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.channels.ProducerScope
import me.proton.drive.sdk.converter.ListValueConverter
import me.proton.drive.sdk.converter.NodeConverter
import me.proton.drive.sdk.converter.NodeResultListResponseConverter
import me.proton.drive.sdk.entity.ClientCreateRequest
import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.extension.UnitResponseCallback
import me.proton.drive.sdk.extension.asCallback
import me.proton.drive.sdk.extension.asNullableCallback
import me.proton.drive.sdk.extension.toAlbum
import me.proton.drive.sdk.extension.toLongResponse
import proton.drive.sdk.ProtonDriveSdk
import proton.drive.sdk.ProtonDriveSdk.HttpRequest
import proton.drive.sdk.ProtonDriveSdk.HttpResponse
import proton.drive.sdk.ProtonDriveSdk.MetricEvent
import proton.drive.sdk.drivePhotosClientCreateRequest
import proton.drive.sdk.drivePhotosClientFindDuplicatesRequest
import proton.drive.sdk.drivePhotosClientFreeRequest
import proton.drive.sdk.drivePhotosClientSavePhotosToTimelineRequest
import proton.drive.sdk.httpClient
import proton.drive.sdk.protonDriveClientOptions
import proton.drive.sdk.request
import proton.drive.sdk.secondLevelCacheConfiguration
import proton.drive.sdk.telemetry

class JniProtonPhotosClient internal constructor() : JniBaseProtonDriveSdk() {

    suspend fun create(
        coroutineScope: CoroutineScope,
        request: ClientCreateRequest,
        httpResponseReadPointer: Long,
        onHttpClientRequest: suspend (HttpRequest) -> HttpResponse,
        onAccountRequest: suspend (ProtonDriveSdk.AccountRequest) -> Any,
        onRecordMetric: suspend (MetricEvent) -> Unit,
        onFeatureEnabled: suspend (String) -> Boolean,
    ) = executePersistent(name = "create", clientBuilder = { continuation ->
        ProtonDriveSdkNativeClient(
            name = method("create"),
            response = continuation.toLongResponse().asClientResponseCallback(),
            httpClientRequest = onHttpClientRequest,
            accountRequest = onAccountRequest,
            logger = internalLogger,
            recordMetric = onRecordMetric,
            featureEnabled = onFeatureEnabled,
            coroutineScopeProvider = { coroutineScope },
        )
    }, requestBuilder = { _ ->
        request {
            drivePhotosClientCreate = drivePhotosClientCreateRequest {
                baseUrl = request.baseUrl
                httpClient = httpClient {
                    requestFunction = ProtonDriveSdkNativeClient.getHttpClientRequestPointer()
                    responseContentReadAction = httpResponseReadPointer
                    responseContentDisposeAction = ProtonDriveSdkNativeClient.getDisposePointer()
                    cancellationAction = JniJob.getCancelPointer()
                }
                accountRequestAction = ProtonDriveSdkNativeClient.getAccountRequestPointer()
                request.secondLevelCache?.let { cache ->
                    secondLevelCache = secondLevelCacheConfiguration {
                        cachePath = cache.cachePath
                        secretsEncryptionKey = cache.secretsEncryptionKey.toByteString()
                    }
                }
                telemetry = telemetry {
                    loggerProviderHandle = request.loggerProvider.handle
                    recordMetricAction = ProtonDriveSdkNativeClient.getRecordMetricPointer()
                }
                featureEnabledFunction = ProtonDriveSdkNativeClient.getFeatureEnabledPointer()
                clientOptions = protonDriveClientOptions {
                    request.bindingsLanguage?.let { bindingsLanguage = it }
                    request.uid?.let { uid = it }
                    request.apiCallTimeout?.let { apiCallTimeout = it }
                    request.storageCallTimeout?.let { storageCallTimeout = it }
                    request.blockTransferParallelism?.let { blockTransferParallelism = it }
                }
            }
        }
    })

    suspend fun enumerateThumbnails(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateThumbnailsRequest,
        yield: suspend (ProtonDriveSdk.RevisionThumbnail) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateThumbnails",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.RevisionThumbnail::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientEnumerateThumbnails = request
    }

    suspend fun enumerateTimeline(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateTimelineRequest,
        yield: suspend (ProtonDriveSdk.PhotosTimelineItem) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateTimeline",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.PhotosTimelineItem::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientEnumerateTimeline = request
    }

    suspend fun enumerateEvents(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateEventsRequest,
        yield: suspend (ProtonDriveSdk.DriveEvent) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateEvents",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.DriveEvent::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientEnumerateEvents = request
    }

    suspend fun enumerateAlbumNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateAlbumNodeUidsRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateAlbumNodeUids",
        callback = UnitResponseCallback,
        yield = yield,
        parser = StringValue::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        drivePhotosClientEnumerateAlbumNodeUids = request
    }

    suspend fun enumerateAlbum(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateAlbumRequest,
        yield: suspend (ProtonDriveSdk.AlbumItem) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateAlbum",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.AlbumItem::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientEnumerateAlbum = request
    }

    suspend fun getNode(
        request: ProtonDriveSdk.DrivePhotosClientGetNodeRequest,
    ): ProtonDriveSdk.Node? =
        executeOnce("getNode", NodeConverter().asNullableCallback) {
            drivePhotosClientGetNode = request
        }

    suspend fun trashNodes(
        coroutineScope: ProducerScope<me.proton.drive.sdk.entity.NodeResultPair>,
        request: ProtonDriveSdk.DrivePhotosClientTrashNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "trashNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientTrashNodes = request
    }

    suspend fun updatePhotos(
        coroutineScope: ProducerScope<me.proton.drive.sdk.entity.NodeResultPair>,
        request: ProtonDriveSdk.DrivePhotosClientUpdatePhotosRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
            name = "updatePhotos",
            callback = UnitResponseCallback,
            yield = yield,
            parser = ProtonDriveSdk.NodeResultPair::parseFrom,
            coroutineScopeProvider = { coroutineScope }
        ) {
            drivePhotosClientUpdatePhotos = request
        }

    suspend fun deleteNodes(
        coroutineScope: ProducerScope<me.proton.drive.sdk.entity.NodeResultPair>,
        request: ProtonDriveSdk.DrivePhotosClientDeleteNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "deleteNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientDeleteNodes = request
    }

    suspend fun restoreNodes(
        coroutineScope: ProducerScope<me.proton.drive.sdk.entity.NodeResultPair>,
        request: ProtonDriveSdk.DrivePhotosClientRestoreNodesRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "restoreNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientRestoreNodes = request
    }

    suspend fun enumerateTrashNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateTrashRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
            name = "enumerateTrashNodeUids",
            callback = UnitResponseCallback,
            yield = yield,
            parser = StringValue::parseFrom,
            coroutineScopeProvider = { coroutineScope }
        ) {
            drivePhotosClientEnumerateTrash = request
        }

    suspend fun emptyTrash(
        request: ProtonDriveSdk.DrivePhotosClientEmptyTrashRequest,
    ): Unit = executeOnce("emptyTrash", UnitResponseCallback) {
        drivePhotosClientEmptyTrash = request
    }

    suspend fun enumerateSharedNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateSharedNodeUidsRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
            name = "enumerateSharedNodeUids",
            callback = UnitResponseCallback,
            yield = yield,
            parser = StringValue::parseFrom,
            coroutineScopeProvider = { coroutineScope }
        ) {
            drivePhotosClientEnumerateSharedNodeUids = request
        }

    suspend fun enumerateSharedWithMeNodeUids(
        coroutineScope: ProducerScope<NodeUid>,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateSharedWithMeNodeUidsRequest,
        yield: suspend (StringValue) -> Unit,
    ): Unit = executeEnumerate(
            name = "enumerateSharedWithMeNodeUids",
            callback = UnitResponseCallback,
            yield = yield,
            parser = StringValue::parseFrom,
            coroutineScopeProvider = { coroutineScope }
        ) {
            drivePhotosClientEnumerateSharedWithMeNodeUids = request
        }

    suspend fun leaveSharedNode(
        request: ProtonDriveSdk.DrivePhotosClientLeaveSharedNodeRequest,
    ): Unit = executeOnce("leaveSharedNode", UnitResponseCallback) {
        drivePhotosClientLeaveSharedNode = request
    }

    suspend fun deleteAlbum(
        request: ProtonDriveSdk.DrivePhotosClientDeleteAlbumRequest,
    ): Unit = executeOnce("deleteAlbum", UnitResponseCallback) {
        drivePhotosClientDeleteAlbum = request
    }

    suspend fun reportRecentlyAccessed(
        request: ProtonDriveSdk.DrivePhotosClientReportRecentlyAccessedRequest,
    ): Unit = executeOnce("reportRecentlyAccessed", UnitResponseCallback) {
        drivePhotosClientReportRecentlyAccessed = request
    }

    suspend fun findPhotoDuplicates(
        name: String,
        clientHandle: Long,
        cancellationTokenSourceHandle: Long,
        sha1Provider: suspend () -> ByteArray,
        coroutineScopeProvider: CoroutineScopeProvider,
    ): List<String> = executeOnce(
        name = "findPhotoDuplicates",
        clientBuilder = { continuation, asClientResponseCallback ->
            ProtonDriveSdkNativeClient(
                name = method("findPhotoDuplicates"),
                response = ListValueConverter().asCallback(continuation).asClientResponseCallback(),
                sha1Provider = sha1Provider,
                logger = internalLogger,
                coroutineScopeProvider = coroutineScopeProvider,
            )
        },
        requestBuilder = {
            request {
                drivePhotosClientFindDuplicates = drivePhotosClientFindDuplicatesRequest {
                    this.name = name
                    this.clientHandle = clientHandle
                    this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                    generateSha1Function = ProtonDriveSdkNativeClient.getSha1Pointer()
                }
            }
        },
    )

    suspend fun savePhotosToTimeline(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientSavePhotosToTimelineRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "savePhotosToTimeline",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        drivePhotosClientSavePhotosToTimeline = request
    }

    suspend fun addPhotosToAlbum(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientAddPhotosToAlbumRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "addPhotosToAlbum",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        drivePhotosClientAddPhotosToAlbum = request
    }

    suspend fun removePhotosFromAlbum(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientRemovePhotosFromAlbumRequest,
        yield: suspend (ProtonDriveSdk.NodeResultPair) -> Unit,
    ): Unit = executeEnumerate(
        name = "removePhotosFromAlbum",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.NodeResultPair::parseFrom,
        coroutineScopeProvider = { coroutineScope }
    ) {
        drivePhotosClientRemovePhotosFromAlbum = request
    }

    suspend fun updateAlbum(
        request: ProtonDriveSdk.DrivePhotosClientUpdateAlbumRequest,
    ): ProtonDriveSdk.AlbumNode = executeOnce("updateAlbum", NodeConverter().asCallback) {
        drivePhotosClientUpdateAlbum = request
    }.toAlbum()

    suspend fun createAlbum(
        request: ProtonDriveSdk.DrivePhotosClientCreateAlbumRequest,
    ): ProtonDriveSdk.AlbumNode = executeOnce("createAlbum", NodeConverter().asCallback) {
        drivePhotosClientCreateAlbum = request
    }.toAlbum()

    suspend fun enumerateNodes(
        coroutineScope: CoroutineScope,
        request: ProtonDriveSdk.DrivePhotosClientEnumerateNodesRequest,
        yield: suspend (ProtonDriveSdk.Node) -> Unit,
    ): Unit = executeEnumerate(
        name = "enumerateNodes",
        callback = UnitResponseCallback,
        yield = yield,
        parser = ProtonDriveSdk.Node::parseFrom,
        coroutineScopeProvider = { coroutineScope },
    ) {
        drivePhotosClientEnumerateNodes = request
    }

    fun free(handle: Long) {
        dispatchAndRelease("free") {
            drivePhotosClientFree = drivePhotosClientFreeRequest {
                clientHandle = handle
            }
        }
    }
}
