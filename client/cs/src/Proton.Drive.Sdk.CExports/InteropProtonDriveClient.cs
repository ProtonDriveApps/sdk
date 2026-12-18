using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Sdk.Configuration;
using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropProtonDriveClient
{
    public static IMessage HandleCreate(DriveClientCreateRequest request, nint bindingsHandle)
    {
        if (!request.BaseUrl.EndsWith('/'))
        {
            throw new UriFormatException("Base URL must end with a '/'");
        }

        InteropSecondLevelCache.EnsureComplete(request.SecondLevelCache);

        var protonDriveClientOptions = new Sdk.ProtonDriveClientOptions(
            request.ClientOptions.HasUid ? request.ClientOptions.Uid : null,
            request.ClientOptions.HasBindingsLanguage ? request.ClientOptions.BindingsLanguage : null,
            request.ClientOptions.HasApiCallTimeout ? request.ClientOptions.ApiCallTimeout : null,
            request.ClientOptions.HasStorageCallTimeout ? request.ClientOptions.StorageCallTimeout : null,
            request.ClientOptions.HasBlockTransferParallelism ? request.ClientOptions.BlockTransferParallelism : null);

        var httpClientFactory = new InteropHttpClientFactory(
            bindingsHandle,
            request.BaseUrl,
            protonDriveClientOptions.BindingsLanguage,
            new InteropFunction<nint, InteropArray<byte>, nint, nint>(request.HttpClient.RequestFunction),
            new InteropFunction<nint, InteropArray<byte>, nint, nint>(request.HttpClient.ResponseContentReadAction),
            new InteropAction<nint>(request.HttpClient.ResponseContentDisposeAction),
            new InteropAction<nint>(request.HttpClient.CancellationAction));

        var accountClient = new InteropProtonAccountClient(bindingsHandle, new InteropAction<nint, InteropArray<byte>, nint>(request.AccountRequestAction));

        ITelemetry telemetry = request.Telemetry.ToTelemetry(bindingsHandle) is { } interopTelemetry
            ? new DriveInteropTelemetryDecorator(interopTelemetry)
            : NullTelemetry.Instance;

        var featureFlagProvider = request.HasFeatureEnabledFunction
            ? new InteropFeatureFlagProvider(bindingsHandle, new InteropFunction<nint, InteropArray<byte>, int>(request.FeatureEnabledFunction))
            : AlwaysDisabledFeatureFlagProvider.Instance;

        // Opened last, and closed with the search index store if anything below fails.
        protonDriveClientOptions.SecondLevelCache = InteropSecondLevelCache.Open(request.SecondLevelCache);

        ProtonDriveClient client;

        try
        {
#if PROTON_DRIVE_SEARCH
            if (request.HasSearchIndexPath)
            {
                protonDriveClientOptions.SearchIndexStore = Proton.Sdk.Storage.SqliteBinaryKeyValueStore.OpenFile(request.SearchIndexPath);
            }

#endif
            client = new ProtonDriveClient(httpClientFactory, accountClient, featureFlagProvider, telemetry, protonDriveClientOptions);
        }
        catch
        {
            InteropSecondLevelCache.Close(protonDriveClientOptions.SecondLevelCache);
#if PROTON_DRIVE_SEARCH
            (protonDriveClientOptions.SearchIndexStore as IDisposable)?.Dispose();
#endif

            throw;
        }

        return new Int64Value
        {
            Value = Interop.AllocHandle(client),
        };
    }

    public static async ValueTask<IMessage> HandleCreateFolderAsync(DriveClientCreateFolderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var createdFolder = await client.CreateFolderAsync(
            NodeUid.Parse(request.ParentFolderUid),
            request.FolderName,
            request.HasLastModificationTime ? Iso8601DateTimeOffsetParser.Parse(request.LastModificationTime) : null,
            cancellationToken).ConfigureAwait(false);

        return createdFolder.ToInterop();
    }

    public static async ValueTask<IMessage> HandleGetFileUploaderAsync(DriveClientGetFileUploaderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var additionalMetadata = request.AdditionalMetadata is { Count: > 0 }
            ? request.AdditionalMetadata.Select(x =>
                new Nodes.AdditionalMetadataProperty(x.Name, JsonDocument.Parse(x.Utf8JsonValue.Memory).RootElement))
            : null;

        var metadata = new FileUploadMetadata
        {
            LastModificationTime = request.HasLastModificationTime ? Iso8601DateTimeOffsetParser.Parse(request.LastModificationTime) : null,
            AdditionalMetadata = additionalMetadata,
        };

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        FileUploader? fileUploader;
        if (request is { HasNoWaiting: true, NoWaiting: true })
        {
#pragma warning disable TryTransferQueuing
            fileUploader = client.TryGetFileUploader(
                NodeUid.Parse(request.ParentFolderUid),
                request.Name,
                request.MediaType,
                request.Size,
                metadata,
                request.OverrideExistingDraftByOtherClient);
#pragma warning restore TryTransferQueuing
        }
        else
        {
            fileUploader = await client.GetFileUploaderAsync(
                NodeUid.Parse(request.ParentFolderUid),
                request.Name,
                request.MediaType,
                request.Size,
                metadata,
                request.OverrideExistingDraftByOtherClient,
                cancellationToken).ConfigureAwait(false);
        }

        return new Int64Value { Value = fileUploader is null ? 0 : Interop.AllocHandle(fileUploader) };
    }

    public static async ValueTask<IMessage> HandleGetFileRevisionUploaderAsync(DriveClientGetFileRevisionUploaderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var additionalMetadata = request.AdditionalMetadata.Count > 0
            ? request.AdditionalMetadata.Select(x =>
                new Nodes.AdditionalMetadataProperty(x.Name, JsonDocument.Parse(x.Utf8JsonValue.Memory).RootElement))
            : null;

        var metadata = new FileUploadMetadata
        {
            LastModificationTime = request.HasLastModificationTime ? Iso8601DateTimeOffsetParser.Parse(request.LastModificationTime) : null,
            AdditionalMetadata = additionalMetadata,
        };

        FileUploader? fileUploader;
        if (request is { HasNoWaiting: true, NoWaiting: true })
        {
#pragma warning disable TryTransferQueuing
            fileUploader = client.TryGetFileRevisionUploader(
                RevisionUid.Parse(request.CurrentActiveRevisionUid),
                request.Size,
                metadata);
#pragma warning restore TryTransferQueuing
        }
        else
        {
            fileUploader = await client.GetFileRevisionUploaderAsync(
            RevisionUid.Parse(request.CurrentActiveRevisionUid),
            request.Size,
            metadata,
            cancellationToken).ConfigureAwait(false);
        }

        return new Int64Value { Value = fileUploader is null ? 0 : Interop.AllocHandle(fileUploader) };
    }

    public static async ValueTask<IMessage> HandleGetAvailableNameAsync(DriveClientGetAvailableNameRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var availableName = await client.GetAvailableNameAsync(
            NodeUid.Parse(request.ParentFolderUid),
            request.Name,
            (Nodes.AvailableNameTarget)request.Target,
            cancellationToken).ConfigureAwait(false);

        return new StringValue { Value = availableName };
    }

    public static async ValueTask<IMessage?> HandleEnumerateThumbnailsAsync(DriveClientEnumerateThumbnailsRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var thumbnailsEnumerable = client.EnumerateThumbnailsAsync(
            request.RevisionUids.Select(RevisionUid.Parse),
            (Nodes.ThumbnailType)request.Type,
            cancellationToken);

        await foreach (var x in thumbnailsEnumerable.ConfigureAwait(false))
        {
            var thumbnail = new RevisionThumbnail { RevisionUid = x.RevisionUid.ToString() };

            if (x.Result.TryGetValueElseError(out var data, out var error))
            {
                thumbnail.Data = ByteString.CopyFrom(data.Span);
            }
            else
            {
                thumbnail.Error = error.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);
            }

            yieldAction.InvokeWithMessage(bindingsHandle, thumbnail);
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateFolderChildrenAsync(DriveClientEnumerateFolderChildrenRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateFolderChildrenNodeUidsAsync(NodeUid.Parse(request.FolderUid), cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage> HandleGetMyFilesFolderAsync(DriveClientGetMyFilesFolderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var folderNode = await client.GetMyFilesFolderAsync(cancellationToken).ConfigureAwait(false);

        return folderNode.ToInterop();
    }

    public static async ValueTask<IMessage> HandleGetFileDownloaderAsync(DriveClientGetFileDownloaderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);
        var revisionUid = RevisionUid.Parse(request.RevisionUid);

        FileDownloader? fileDownloader;
        if (request is { HasNoWaiting: true, NoWaiting: true })
        {
#pragma warning disable TryTransferQueuing
            fileDownloader = client.TryGetFileDownloader(revisionUid);
#pragma warning restore TryTransferQueuing
        }
        else
        {
            fileDownloader = await client.GetFileDownloaderAsync(revisionUid, cancellationToken).ConfigureAwait(false);
        }

        return new Int64Value { Value = fileDownloader is null ? 0 : Interop.AllocHandle(fileDownloader) };
    }

    public static async ValueTask<IMessage?> HandleTrashNodesAsync(DriveClientTrashNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var results = client.TrashNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleMoveNodesAsync(DriveClientMoveNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var results = client.MoveNodesAsync(
            request.Items.Select(item => new Nodes.Move.NodeMoveItem(
                NodeUid.Parse(item.NodeUid),
                NodeUid.Parse(item.CurrentParentUid),
                item.CurrentName,
                item.TargetName,
                item.HasNewMediaType ? item.NewMediaType : null)),
            NodeUid.Parse(request.TargetParentFolderUid),
            cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleDeleteNodesAsync(DriveClientDeleteNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var results = client.DeleteNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleRestoreNodesAsync(DriveClientRestoreNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var results = client.RestoreNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateTrashAsync(DriveClientEnumerateTrashRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateTrashNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleGetNodeAsync(DriveClientGetNodeRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var node = await client.GetNodeAsync(
            NodeUid.Parse(request.NodeUid),
            cancellationToken).ConfigureAwait(false);

        return node?.ToInterop();
    }

    public static async ValueTask<IMessage?> HandleEnumerateSharedWithMeNodeUidsAsync(
        DriveClientEnumerateSharedWithMeNodeUidsRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateSharedWithMeNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateSharedNodeUidsAsync(
        DriveClientEnumerateSharedNodeUidsRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateSharedNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateEventsAsync(DriveClientEnumerateEventsRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var eventScopeId = new Events.DriveEventScopeId(new Volumes.VolumeId(request.TreeEventScopeId));
        Events.DriveEventId? cursorEventId = request.HasCursorEventId
            ? (Events.DriveEventId)request.CursorEventId
            : null;

        await foreach (var driveEvent in client.EnumerateEventsAsync(eventScopeId, cursorEventId, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, driveEvent.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateNodesAsync(DriveClientEnumerateNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var nodeUids = request.NodeUids.Select(NodeUid.Parse).ToAsyncEnumerable();

        await foreach (var nodeResult in client.EnumerateNodesAsync(nodeUids, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, nodeResult.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleLeaveSharedNodeAsync(DriveClientLeaveSharedNodeRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await client.LeaveSharedNodeAsync(NodeUid.Parse(request.NodeUid), cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleReportRecentlyAccessedAsync(DriveClientReportRecentlyAccessedRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var items = request.Items.Select(item => new Sdk.Nodes.RecentlyAccessedReportItem(
            NodeUid.Parse(item.NodeUid),
            item.AccessTime is null ? null : new DateTimeOffset(item.AccessTime.ToDateTimeFixed(), TimeSpan.Zero)));

        await client.ReportRecentlyAccessedAsync(items, cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleEmptyTrashAsync(DriveClientEmptyTrashRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await client.EmptyTrashAsync(cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateDevicesAsync(DriveClientEnumerateDevicesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await foreach (var device in client.EnumerateDevicesAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, device.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage> HandleCreateDeviceAsync(DriveClientCreateDeviceRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var device = await client.CreateDeviceAsync(
            request.Name,
            (Devices.DeviceType)(int)request.DeviceType,
            cancellationToken).ConfigureAwait(false);

        return device.ToInterop();
    }

    public static async ValueTask<IMessage> HandleRenameDeviceAsync(DriveClientRenameDeviceRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        var device = await client.RenameDeviceAsync(
            Devices.DeviceUid.Parse(request.DeviceUid),
            request.Name,
            cancellationToken).ConfigureAwait(false);

        return device.ToInterop();
    }

    public static async ValueTask<IMessage?> HandleDeleteDeviceAsync(DriveClientDeleteDeviceRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonDriveClient>(request.ClientHandle);

        await client.DeleteDeviceAsync(Devices.DeviceUid.Parse(request.DeviceUid), cancellationToken).ConfigureAwait(false);

        return null;
    }

#if PROTON_DRIVE_SEARCH
    public static async ValueTask<IMessage?> HandleFreeAsync(DriveClientFreeRequest request)
    {
        var client = Interop.FreeHandle<ProtonDriveClient>(request.ClientHandle);

        // The engines are released before the store they persist to.
        client.DisposeSearchClient();

        if (client.SearchIndexStore is IAsyncDisposable searchIndexStore)
        {
            await searchIndexStore.DisposeAsync().ConfigureAwait(false);
        }

        return null;
    }
#else
    public static ValueTask<IMessage?> HandleFreeAsync(DriveClientFreeRequest request)
    {
        Interop.FreeHandle<ProtonDriveClient>(request.ClientHandle);

        return ValueTask.FromResult<IMessage?>(null);
    }
#endif
}
