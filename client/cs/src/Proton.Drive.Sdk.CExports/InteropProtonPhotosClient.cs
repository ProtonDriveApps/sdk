using System.Security.Cryptography;
using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Sdk.Configuration;
using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropProtonPhotosClient
{
    public static IMessage HandleCreate(DrivePhotosClientCreateRequest request, nint bindingsHandle)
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

        // Opened last, so that a failed creation leaves nothing but the repository to close.
        protonDriveClientOptions.SecondLevelCache = InteropSecondLevelCache.Open(request.SecondLevelCache);

        ProtonPhotosClient client;

        try
        {
            client = new ProtonPhotosClient(httpClientFactory, accountClient, featureFlagProvider, telemetry, protonDriveClientOptions);
        }
        catch
        {
            InteropSecondLevelCache.Close(protonDriveClientOptions.SecondLevelCache);

            throw;
        }

        return new Int64Value
        {
            Value = Interop.AllocHandle(client),
        };
    }

    public static async ValueTask<IMessage?> HandleUpdatePhotosAsync(DrivePhotosClientUpdatePhotosRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var updates = request.Updates.Select(update => new Nodes.PhotoTagsUpdate
        {
            NodeUid = NodeUid.Parse(update.NodeUid),
            TagsToAdd = update.TagsToAdd.Select(tag => (Nodes.PhotoTag)tag).ToList(),
            TagsToRemove = update.TagsToRemove.Select(tag => (Nodes.PhotoTag)tag).ToList(),
        }).ToList();

        await foreach (var result in client.UpdatePhotosAsync(updates, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleSavePhotosToTimelineAsync(
        DrivePhotosClientSavePhotosToTimelineRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var result in client.SavePhotosToTimelineAsync([.. request.PhotoUids.Select(NodeUid.Parse)], cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleAddPhotosToAlbumAsync(
        DrivePhotosClientAddPhotosToAlbumRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var albumUid = NodeUid.Parse(request.AlbumUid);
        var photoUids = request.PhotoUids.Select(NodeUid.Parse).ToList();

        await foreach (var result in client.AddPhotosToAlbumAsync(albumUid, photoUids, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleRemovePhotosFromAlbumAsync(
        DrivePhotosClientRemovePhotosFromAlbumRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var albumUid = NodeUid.Parse(request.AlbumUid);
        var photoUids = request.PhotoUids.Select(NodeUid.Parse).ToList();

        await foreach (var result in client.RemovePhotosFromAlbumAsync(albumUid, photoUids, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleDeleteAlbumAsync(DrivePhotosClientDeleteAlbumRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await client.DeleteAlbumAsync(NodeUid.Parse(request.AlbumUid), request.Force, request.SaveToTimeline, cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleTrashNodesAsync(DrivePhotosClientTrashNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var results = client.TrashNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleDeleteNodesAsync(DrivePhotosClientDeleteNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var results = client.DeleteNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleRestoreNodesAsync(DrivePhotosClientRestoreNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var results = client.RestoreNodesAsync(request.NodeUids.Select(NodeUid.Parse), cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateEventsAsync(DrivePhotosClientEnumerateEventsRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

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

    public static async ValueTask<IMessage?> HandleEnumerateNodesAsync(DrivePhotosClientEnumerateNodesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var nodeUids = request.NodeUids.Select(NodeUid.Parse).ToAsyncEnumerable();

        await foreach (var nodeResult in client.EnumerateNodesAsync(nodeUids, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, nodeResult.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateTrashAsync(DrivePhotosClientEnumerateTrashRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateTrashNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEmptyTrashAsync(DrivePhotosClientEmptyTrashRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await client.EmptyTrashAsync(cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleLeaveSharedNodeAsync(DrivePhotosClientLeaveSharedNodeRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await client.LeaveSharedNodeAsync(NodeUid.Parse(request.NodeUid), cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage> HandleUpdateAlbumAsync(DrivePhotosClientUpdateAlbumRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var updatedAlbum = await client.UpdateAlbumAsync(
            NodeUid.Parse(request.AlbumUid),
            request.HasName ? request.Name : null,
            request.HasCoverPhotoUid ? NodeUid.Parse(request.CoverPhotoUid) : null,
            cancellationToken).ConfigureAwait(false);

        return updatedAlbum.ToInterop();
    }

    public static async ValueTask<IMessage> HandleCreateAlbumAsync(DrivePhotosClientCreateAlbumRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var createdAlbum = await client.CreateAlbumAsync(request.Name, cancellationToken).ConfigureAwait(false);

        return createdAlbum.ToInterop();
    }

    public static async ValueTask<IMessage?> HandleReportRecentlyAccessedAsync(DrivePhotosClientReportRecentlyAccessedRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var items = request.Items.Select(item => new Sdk.Nodes.RecentlyAccessedReportItem(
            NodeUid.Parse(item.NodeUid),
            item.AccessTime is null ? null : new DateTimeOffset(item.AccessTime.ToDateTimeFixed(), TimeSpan.Zero)));

        await client.ReportRecentlyAccessedAsync(items, cancellationToken).ConfigureAwait(false);

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateSharedNodeUidsAsync(
        DrivePhotosClientEnumerateSharedNodeUidsRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateSharedNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateSharedWithMeNodeUidsAsync(
        DrivePhotosClientEnumerateSharedWithMeNodeUidsRequest request,
        nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateSharedWithMeNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static IMessage? HandleFree(DrivePhotosClientFreeRequest request)
    {
        Interop.FreeHandle<ProtonPhotosClient>(request.ClientHandle);

        return null;
    }

    public static async ValueTask<IMessage?> HandleGetNodeAsync(DrivePhotosClientGetNodeRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var node = await client.GetNodeAsync(NodeUid.Parse(request.NodeUid), cancellationToken).ConfigureAwait(false);

        return node?.ToInterop();
    }

    public static async ValueTask<IMessage?> HandleEnumeratePhotosTimelineAsync(DrivePhotosClientEnumerateTimelineRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var x in client.EnumerateTimelineAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, x.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateAlbumNodeUidsAsync(DrivePhotosClientEnumerateAlbumNodeUidsRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        await foreach (var nodeUid in client.EnumerateAlbumNodeUidsAsync(cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, new StringValue { Value = nodeUid.ToString() });
        }

        return null;
    }

    public static async ValueTask<IMessage?> HandleEnumerateAlbumAsync(DrivePhotosClientEnumerateAlbumRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);
        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var albumUid = NodeUid.Parse(request.AlbumUid);

        await foreach (var x in client.EnumerateAlbumAsync(albumUid, cancellationToken).ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, x.ToInterop());
        }

        return null;
    }

    public static async ValueTask<IMessage> HandleGetPhotosDownloaderAsync(DrivePhotosClientGetPhotoDownloaderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var photoUid = NodeUid.Parse(request.PhotoUid);

        PhotosFileDownloader? downloader;
        if (request is { HasNoWaiting: true, NoWaiting: true })
        {
#pragma warning disable TryTransferQueuing
            downloader = client.TryGetPhotosDownloader(photoUid);
#pragma warning restore TryTransferQueuing
        }
        else
        {
            downloader = await client.GetPhotosDownloaderAsync(photoUid, cancellationToken).ConfigureAwait(false);
        }

        return new Int64Value { Value = downloader is null ? 0 : Interop.AllocHandle(downloader) };
    }

    public static async ValueTask<IMessage?> HandleEnumerateThumbnailsAsync(DrivePhotosClientEnumerateThumbnailsRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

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

    public static async ValueTask<IMessage> HandleGetFileUploaderAsync(DrivePhotosClientGetPhotoUploaderRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var tags = request.Metadata.Tags is { Count: > 0 }
            ? request.Metadata.Tags.Select(t => (Nodes.PhotoTag)t)
            : null;

        var additionalMetadata = request.Metadata.AdditionalMetadata is { Count: > 0 }
            ? request.Metadata.AdditionalMetadata.Select(x =>
                new Nodes.AdditionalMetadataProperty(x.Name, JsonDocument.Parse(x.Utf8JsonValue.Memory).RootElement))
            : null;

        var metadata = new Nodes.PhotosFileUploadMetadata
        {
            AdditionalMetadata = additionalMetadata,
            LastModificationTime = request.Metadata.HasLastModificationTime ? Iso8601DateTimeOffsetParser.Parse(request.Metadata.LastModificationTime) : null,
            CaptureTime = request.Metadata.CaptureTime?.ToDateTimeFixed(),
            MainPhotoUid = request.Metadata.HasMainPhotoUid ? NodeUid.Parse(request.Metadata.MainPhotoUid) : null,
            Tags = tags,
        };

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        FileUploader? uploader;
        if (request is { HasNoWaiting: true, NoWaiting: true })
        {
#pragma warning disable TryTransferQueuing
            uploader = await client.TryGetFileUploaderAsync(
                request.Name,
                request.MediaType,
                request.Size,
                metadata,
                request.OverrideExistingDraftByOtherClient,
                cancellationToken).ConfigureAwait(false);
#pragma warning restore TryTransferQueuing
        }
        else
        {
            uploader = await client.GetFileUploaderAsync(
                request.Name,
                request.MediaType,
                request.Size,
                metadata,
                request.OverrideExistingDraftByOtherClient,
                cancellationToken).ConfigureAwait(false);
        }

        return new Int64Value { Value = uploader is null ? 0 : Interop.AllocHandle(uploader) };
    }

    public static async ValueTask<IMessage?> HandleFindDuplicatesAsync(DrivePhotosClientFindDuplicatesRequest request, nint bindingsHandle)
    {
        var yieldAction = new InteropAction<nint, InteropArray<byte>>(request.YieldAction);
        var generateSha1Action = new InteropAction<nint, InteropArray<byte>, nint>(request.GenerateSha1Action);
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var client = Interop.GetFromHandle<ProtonPhotosClient>(request.ClientHandle);

        var queries = request.Queries.Select(query => new Nodes.PhotoDuplicateQuery(query.QueryId, query.Name)).ToList();

        var matchTypes = request.MatchTypes.Select(ToMatchType).ToHashSet();

        var results = client.FindDuplicatesAsync(
            queries,
            matchTypes,
            (queryId, token) => GenerateSha1Async(generateSha1Action, bindingsHandle, queryId, token),
            cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yieldAction.InvokeWithMessage(bindingsHandle, result.ToInterop());
        }

        return null;
    }

    private static Nodes.PhotoDuplicateMatchType ToMatchType(PhotoDuplicateMatchType matchType)
    {
        return matchType switch
        {
            PhotoDuplicateMatchType.Timeline => Nodes.PhotoDuplicateMatchType.Timeline,
            PhotoDuplicateMatchType.Removed => Nodes.PhotoDuplicateMatchType.Removed,
            _ => throw new ArgumentOutOfRangeException(nameof(matchType), matchType, "Unknown photo duplicate match type."),
        };
    }

    private static async ValueTask<ReadOnlyMemory<byte>> GenerateSha1Async(
        InteropAction<nint, InteropArray<byte>, nint> generateSha1Action,
        nint bindingsHandle,
        string queryId,
        CancellationToken cancellationToken)
    {
        // The bindings may keep computing after a cancellation, so stop waiting for them instead of holding up the operation.
        var response = await generateSha1Action
            .SendRequestAsync<BytesValue>(bindingsHandle, new StringValue { Value = queryId })
            .AsTask()
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        if (response.Value.Length != SHA1.HashSizeInBytes)
        {
            throw new InvalidOperationException($"Expected a {SHA1.HashSizeInBytes}-byte SHA-1 digest, got {response.Value.Length} bytes");
        }

        return response.Value.Memory;
    }
}
