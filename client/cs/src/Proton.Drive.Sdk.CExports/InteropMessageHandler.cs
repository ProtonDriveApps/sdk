using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using Proton.Drive.Sdk.CExports.Logging;
using Proton.Drive.Sdk.CExports.Tasks;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropMessageHandler
{
    private static readonly TypeRegistry ResponseTypeRegistry = TypeRegistry.FromMessages(
        Int32Value.Descriptor,
        Int64Value.Descriptor,
        StringValue.Descriptor,
        BytesValue.Descriptor,
        RepeatedBytesValue.Descriptor,
        Address.Descriptor,
        HttpResponse.Descriptor);

    [UnmanagedCallersOnly(EntryPoint = "proton_drive_sdk_handle_request", CallConvs = [typeof(CallConvCdecl)])]
    public static async void OnRequestReceived(InteropArray<byte> requestBytes, nint bindingsHandle, InteropAction<nint, InteropArray<byte>> responseAction)
    {
        try
        {
            var request = Request.Parser.ParseFrom(requestBytes.AsReadOnlySpan());

            var response = request.PayloadCase switch
            {
                Request.PayloadOneofCase.CancellationTokenSourceCreate
                    => InteropCancellationTokenSource.HandleCreate(request.CancellationTokenSourceCreate),

                Request.PayloadOneofCase.CancellationTokenSourceCancel
                    => InteropCancellationTokenSource.HandleCancel(request.CancellationTokenSourceCancel),

                Request.PayloadOneofCase.CancellationTokenSourceFree
                    => InteropCancellationTokenSource.HandleFree(request.CancellationTokenSourceFree),

                Request.PayloadOneofCase.StreamRead
                    => await InteropStream.HandleReadAsync(request.StreamRead).ConfigureAwait(false),

                Request.PayloadOneofCase.LoggerProviderCreate
                    => InteropLoggerProvider.HandleCreate(request.LoggerProviderCreate, bindingsHandle),

                Request.PayloadOneofCase.DriveClientCreate
                    => InteropProtonDriveClient.HandleCreate(request.DriveClientCreate, bindingsHandle),

                Request.PayloadOneofCase.DriveClientFree
                    => await InteropProtonDriveClient.HandleFreeAsync(request.DriveClientFree).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetFileUploader
                    => await InteropProtonDriveClient.HandleGetFileUploaderAsync(request.DriveClientGetFileUploader).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetFileRevisionUploader
                    => await InteropProtonDriveClient.HandleGetFileRevisionUploaderAsync(request.DriveClientGetFileRevisionUploader).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetFileDownloader
                    => await InteropProtonDriveClient.HandleGetFileDownloaderAsync(request.DriveClientGetFileDownloader).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetAvailableName
                    => await InteropProtonDriveClient.HandleGetAvailableNameAsync(request.DriveClientGetAvailableName).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientTrashNodes
                    => await InteropProtonDriveClient.HandleTrashNodesAsync(request.DriveClientTrashNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientMoveNodes
                    => await InteropProtonDriveClient.HandleMoveNodesAsync(request.DriveClientMoveNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientDeleteNodes
                    => await InteropProtonDriveClient.HandleDeleteNodesAsync(request.DriveClientDeleteNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientRestoreNodes
                    => await InteropProtonDriveClient.HandleRestoreNodesAsync(request.DriveClientRestoreNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateTrash
                    => await InteropProtonDriveClient.HandleEnumerateTrashAsync(request.DriveClientEnumerateTrash, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEmptyTrash
                    => await InteropProtonDriveClient.HandleEmptyTrashAsync(request.DriveClientEmptyTrash).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientCreateFolder
                    => await InteropProtonDriveClient.HandleCreateFolderAsync(request.DriveClientCreateFolder).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateThumbnails
                    => await InteropProtonDriveClient.HandleEnumerateThumbnailsAsync(
                        request.DriveClientEnumerateThumbnails,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateFolderChildren
                    => await InteropProtonDriveClient.HandleEnumerateFolderChildrenAsync(
                        request.DriveClientEnumerateFolderChildren,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetMyFilesFolder
                    => await InteropProtonDriveClient.HandleGetMyFilesFolderAsync(request.DriveClientGetMyFilesFolder).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientGetNode
                    => await InteropProtonDriveClient.HandleGetNodeAsync(request.DriveClientGetNode).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientLeaveSharedNode
                    => await InteropProtonDriveClient.HandleLeaveSharedNodeAsync(request.DriveClientLeaveSharedNode).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientReportRecentlyAccessed
                    => await InteropProtonDriveClient.HandleReportRecentlyAccessedAsync(request.DriveClientReportRecentlyAccessed).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateSharedWithMeNodeUids
                    => await InteropProtonDriveClient.HandleEnumerateSharedWithMeNodeUidsAsync(
                        request.DriveClientEnumerateSharedWithMeNodeUids,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateSharedNodeUids
                    => await InteropProtonDriveClient.HandleEnumerateSharedNodeUidsAsync(
                        request.DriveClientEnumerateSharedNodeUids,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateEvents
                    => await InteropProtonDriveClient.HandleEnumerateEventsAsync(request.DriveClientEnumerateEvents, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateNodes
                    => await InteropProtonDriveClient.HandleEnumerateNodesAsync(request.DriveClientEnumerateNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientEnumerateDevices
                    => await InteropProtonDriveClient.HandleEnumerateDevicesAsync(request.DriveClientEnumerateDevices, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientCreateDevice
                    => await InteropProtonDriveClient.HandleCreateDeviceAsync(request.DriveClientCreateDevice).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientRenameDevice
                    => await InteropProtonDriveClient.HandleRenameDeviceAsync(request.DriveClientRenameDevice).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientDeleteDevice
                    => await InteropProtonDriveClient.HandleDeleteDeviceAsync(request.DriveClientDeleteDevice).ConfigureAwait(false),

#if PROTON_DRIVE_SEARCH
                Request.PayloadOneofCase.DriveClientUpdateSearchIndexes
                    => await InteropProtonDriveClientSearch.HandleUpdateSearchIndexesAsync(request.DriveClientUpdateSearchIndexes).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientProcessSearchExtractionQueue
                    => await InteropProtonDriveClientSearch.HandleProcessSearchExtractionQueueAsync(
                        request.DriveClientProcessSearchExtractionQueue).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientRemoveNodeFromSearchIndexes
                    => await InteropProtonDriveClientSearch.HandleRemoveNodeFromSearchIndexesAsync(
                        request.DriveClientRemoveNodeFromSearchIndexes).ConfigureAwait(false),

                Request.PayloadOneofCase.DriveClientQuery
                    => await InteropProtonDriveClientSearch.HandleQueryAsync(request.DriveClientQuery, bindingsHandle).ConfigureAwait(false),
#endif

                Request.PayloadOneofCase.UploadFromStream
                    => InteropFileUploader.HandleUploadFromStream(request.UploadFromStream, bindingsHandle),

                Request.PayloadOneofCase.UploadFromFile
                    => InteropFileUploader.HandleUploadFromFile(request.UploadFromFile, bindingsHandle),

                Request.PayloadOneofCase.FileUploaderFree
                    => InteropFileUploader.HandleFree(request.FileUploaderFree),

                Request.PayloadOneofCase.UploadControllerIsPaused
                    => InteropUploadController.HandleIsPaused(request.UploadControllerIsPaused),

                Request.PayloadOneofCase.UploadControllerAwaitCompletion
                    => await InteropUploadController.HandleAwaitCompletion(request.UploadControllerAwaitCompletion).ConfigureAwait(false),

                Request.PayloadOneofCase.UploadControllerPause
                    => InteropUploadController.HandlePause(request.UploadControllerPause),

                Request.PayloadOneofCase.UploadControllerResume
                    => InteropUploadController.HandleResume(request.UploadControllerResume),

                Request.PayloadOneofCase.UploadControllerDispose
                    => await InteropUploadController.HandleDisposeAsync(request.UploadControllerDispose).ConfigureAwait(false),

                Request.PayloadOneofCase.UploadControllerFree
                    => InteropUploadController.HandleFree(request.UploadControllerFree),

                Request.PayloadOneofCase.DownloadToStream
                    => InteropFileDownloader.HandleDownloadToStream(request.DownloadToStream, bindingsHandle),

                Request.PayloadOneofCase.DownloadToFile
                    => InteropFileDownloader.HandleDownloadToFile(request.DownloadToFile, bindingsHandle),

                Request.PayloadOneofCase.FileDownloaderFree
                    => InteropFileDownloader.HandleFree(request.FileDownloaderFree),

                Request.PayloadOneofCase.FileDownloaderGetSeekableStream
                    => await InteropSeekableStream.HandleGetFromFileDownloaderAsync(request.FileDownloaderGetSeekableStream).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientGetSeekableStream
                    => await InteropSeekableStream.HandleGetFromPhotosDownloaderAsync(request.DrivePhotosClientGetSeekableStream).ConfigureAwait(false),

                Request.PayloadOneofCase.SeekableStreamRead
                    => await InteropSeekableStream.HandleReadAsync(request.SeekableStreamRead).ConfigureAwait(false),

                Request.PayloadOneofCase.SeekableStreamSeek
                    => InteropSeekableStream.HandleSeek(request.SeekableStreamSeek),

                Request.PayloadOneofCase.SeekableStreamGetLength
                    => InteropSeekableStream.HandleGetLength(request.SeekableStreamGetLength),

                Request.PayloadOneofCase.SeekableStreamFree
                    => await InteropSeekableStream.HandleFreeAsync(request.SeekableStreamFree).ConfigureAwait(false),

                Request.PayloadOneofCase.DownloadControllerIsPaused
                    => InteropDownloadController.HandleIsPaused(request.DownloadControllerIsPaused),

                Request.PayloadOneofCase.DownloadControllerIsDownloadCompleteWithVerificationIssue
                    => InteropDownloadController.HandleIsDownloadCompleteWithVerificationIssue(
                        request.DownloadControllerIsDownloadCompleteWithVerificationIssue),

                Request.PayloadOneofCase.DownloadControllerAwaitCompletion
                    => await InteropDownloadController.HandleAwaitCompletion(request.DownloadControllerAwaitCompletion).ConfigureAwait(false),

                Request.PayloadOneofCase.DownloadControllerPause
                    => InteropDownloadController.HandlePause(request.DownloadControllerPause),

                Request.PayloadOneofCase.DownloadControllerResume
                    => InteropDownloadController.HandleResume(request.DownloadControllerResume),

                Request.PayloadOneofCase.DownloadControllerFree
                    => await InteropDownloadController.HandleFree(request.DownloadControllerFree).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientCreate
                    => InteropProtonPhotosClient.HandleCreate(request.DrivePhotosClientCreate, bindingsHandle),

                Request.PayloadOneofCase.DrivePhotosClientFree
                    => InteropProtonPhotosClient.HandleFree(request.DrivePhotosClientFree),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateThumbnails
                    => await InteropProtonPhotosClient.HandleEnumerateThumbnailsAsync(
                        request.DrivePhotosClientEnumerateThumbnails, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateTimeline
                    => await InteropProtonPhotosClient.HandleEnumeratePhotosTimelineAsync(
                        request.DrivePhotosClientEnumerateTimeline, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientGetNode
                    => await InteropProtonPhotosClient.HandleGetNodeAsync(request.DrivePhotosClientGetNode).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientGetPhotoDownloader
                    => await InteropProtonPhotosClient.HandleGetPhotosDownloaderAsync(request.DrivePhotosClientGetPhotoDownloader).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientDownloadToStream
                    => InteropPhotosDownloader.HandleDownloadToStream(request.DrivePhotosClientDownloadToStream, bindingsHandle),

                Request.PayloadOneofCase.DrivePhotosClientDownloadToFile
                    => InteropPhotosDownloader.HandleDownloadToFile(request.DrivePhotosClientDownloadToFile, bindingsHandle),

                Request.PayloadOneofCase.DrivePhotosClientDownloaderFree
                    => InteropPhotosDownloader.HandleFree(request.DrivePhotosClientDownloaderFree),

                Request.PayloadOneofCase.DrivePhotosClientGetPhotoUploader
                    => await InteropProtonPhotosClient.HandleGetFileUploaderAsync(request.DrivePhotosClientGetPhotoUploader).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientFindDuplicates
                    => await InteropProtonPhotosClient.HandleFindDuplicatesAsync(request.DrivePhotosClientFindDuplicates, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientUploadFromStream
                    => InteropPhotosUploader.HandleUploadFromStream(request.DrivePhotosClientUploadFromStream, bindingsHandle),

                Request.PayloadOneofCase.DrivePhotosClientUploadFromFile
                    => InteropPhotosUploader.HandleUploadFromFile(request.DrivePhotosClientUploadFromFile, bindingsHandle),

                Request.PayloadOneofCase.DrivePhotosClientUploaderFree
                    => InteropPhotosUploader.HandleFree(request.DrivePhotosClientUploaderFree),

                Request.PayloadOneofCase.DrivePhotosClientTrashNodes
                    => await InteropProtonPhotosClient.HandleTrashNodesAsync(request.DrivePhotosClientTrashNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientDeleteNodes
                    => await InteropProtonPhotosClient.HandleDeleteNodesAsync(request.DrivePhotosClientDeleteNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientRestoreNodes
                    => await InteropProtonPhotosClient.HandleRestoreNodesAsync(request.DrivePhotosClientRestoreNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateTrash
                    => await InteropProtonPhotosClient.HandleEnumerateTrashAsync(request.DrivePhotosClientEnumerateTrash, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEmptyTrash
                    => await InteropProtonPhotosClient.HandleEmptyTrashAsync(request.DrivePhotosClientEmptyTrash).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientLeaveSharedNode
                    => await InteropProtonPhotosClient.HandleLeaveSharedNodeAsync(request.DrivePhotosClientLeaveSharedNode).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateSharedNodeUids
                    => await InteropProtonPhotosClient.HandleEnumerateSharedNodeUidsAsync(
                        request.DrivePhotosClientEnumerateSharedNodeUids,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientUpdatePhotos
                    => await InteropProtonPhotosClient.HandleUpdatePhotosAsync(request.DrivePhotosClientUpdatePhotos, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientSavePhotosToTimeline
                    => await InteropProtonPhotosClient.HandleSavePhotosToTimelineAsync(
                        request.DrivePhotosClientSavePhotosToTimeline,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientAddPhotosToAlbum
                    => await InteropProtonPhotosClient.HandleAddPhotosToAlbumAsync(
                        request.DrivePhotosClientAddPhotosToAlbum,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientRemovePhotosFromAlbum
                    => await InteropProtonPhotosClient.HandleRemovePhotosFromAlbumAsync(
                        request.DrivePhotosClientRemovePhotosFromAlbum,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientUpdateAlbum
                    => await InteropProtonPhotosClient.HandleUpdateAlbumAsync(request.DrivePhotosClientUpdateAlbum).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientDeleteAlbum
                    => await InteropProtonPhotosClient.HandleDeleteAlbumAsync(request.DrivePhotosClientDeleteAlbum).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientCreateAlbum
                    => await InteropProtonPhotosClient.HandleCreateAlbumAsync(request.DrivePhotosClientCreateAlbum).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateSharedWithMeNodeUids
                    => await InteropProtonPhotosClient.HandleEnumerateSharedWithMeNodeUidsAsync(
                        request.DrivePhotosClientEnumerateSharedWithMeNodeUids,
                        bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateAlbumNodeUids
                    => await InteropProtonPhotosClient.HandleEnumerateAlbumNodeUidsAsync(
                        request.DrivePhotosClientEnumerateAlbumNodeUids, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateAlbum
                    => await InteropProtonPhotosClient.HandleEnumerateAlbumAsync(
                        request.DrivePhotosClientEnumerateAlbum, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateEvents
                    => await InteropProtonPhotosClient.HandleEnumerateEventsAsync(
                        request.DrivePhotosClientEnumerateEvents, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientEnumerateNodes
                    => await InteropProtonPhotosClient.HandleEnumerateNodesAsync(
                        request.DrivePhotosClientEnumerateNodes, bindingsHandle).ConfigureAwait(false),

                Request.PayloadOneofCase.DrivePhotosClientReportRecentlyAccessed
                    => await InteropProtonPhotosClient.HandleReportRecentlyAccessedAsync(
                        request.DrivePhotosClientReportRecentlyAccessed).ConfigureAwait(false),

                Request.PayloadOneofCase.None or _
                    => throw new ArgumentException($"Unknown request type: {request.PayloadCase}", nameof(requestBytes)),
            };

            responseAction.InvokeWithMessage(bindingsHandle, response is not null ? new Response { Value = Any.Pack(response) } : new Response());
        }
        catch (Exception e)
        {
            var error = e.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);

            responseAction.InvokeWithMessage(bindingsHandle, new Response { Error = error });
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "proton_drive_sdk_handle_response", CallConvs = [typeof(CallConvCdecl)])]
    public static void OnResponseReceived(nint sdkHandle, InteropArray<byte> responseBytes)
    {
        var response = Response.Parser.ParseFrom(responseBytes.AsReadOnlySpan());

        if (response.Error is not null)
        {
            SetException(sdkHandle, response.Error);
            return;
        }

        if (response.Value is null)
        {
            SetResult(sdkHandle);
            return;
        }

        var responseValue = response.Value.Unpack(ResponseTypeRegistry);

        switch (responseValue)
        {
            case Int32Value value:
                SetResult(sdkHandle, value);
                break;

            case Int64Value value:
                SetResult(sdkHandle, value);
                break;

            case StringValue value:
                SetResult(sdkHandle, value);
                break;

            case BytesValue value:
                SetResult(sdkHandle, value);
                break;

            case RepeatedBytesValue value:
                SetResult(sdkHandle, value);
                break;

            case Address value:
                SetResult(sdkHandle, value);
                break;

            case HttpResponse value:
                SetResult(sdkHandle, value);
                break;

            default:
                throw new ArgumentException($"Unknown response value type: {responseValue.Descriptor.Name}", nameof(responseBytes));
        }
    }

    private static void SetResult<T>(nint tcsHandle, T value)
    {
        var tcs = Interop.GetFromHandleAndFree<ValueTaskCompletionSource<T>>(tcsHandle);

        tcs.SetResult(value);
    }

    private static void SetResult(nint tcsHandle)
    {
        var tcs = Interop.GetFromHandleAndFree<ValueTaskCompletionSource>(tcsHandle);

        tcs.SetResult();
    }

    private static void SetException(nint tcsHandle, Error error)
    {
        var tfs = Interop.GetFromHandleAndFree<IValueTaskFaultingSource>(tcsHandle);

        if (error.Domain == ErrorDomain.SuccessfulCancellation)
        {
            tfs.SetException(new OperationCanceledException(
                "The operation was canceled by the client",
                new InteropErrorException(error)));
        }
        else
        {
            tfs.SetException(new InteropErrorException(error));
        }
    }
}
