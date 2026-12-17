using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Search.Abstractions;
using ProtonDriveNodeUid = Proton.Drive.Sdk.Nodes.NodeUid;
using SearchNodeUid = Proton.Drive.Sdk.Search.NodeUid;

namespace Proton.Drive.Sdk.Search;

internal static class SearchExceptionMapper
{
    internal static StorageError ToStorageError(Exception exception, SearchIndexStoreOperation operation)
    {
        if (exception is SearchIndexStoreException storeException)
        {
            return operation switch
            {
                SearchIndexStoreOperation.Load => new StorageError.LoadFailed(storeException.Message ?? "Search index load failed."),
                _ => new StorageError.StoreFailed(storeException.Message ?? "Search index store failed."),
            };
        }

        return new StorageError.CallbackFailed(exception.Message);
    }

    internal static DriveSdkClientError ToDriveSdkError(Exception exception)
    {
        if (exception is SearchNodeProviderException providerException)
        {
            if (providerException.InvalidNodeId is { } invalidNodeId)
            {
                return new DriveSdkClientError.InvalidNode(ParseSearchNodeUidOrOpaque(invalidNodeId));
            }

            return new DriveSdkClientError.IterationFailed(providerException.Message ?? "Node iteration failed.");
        }

        if (exception is OperationCanceledException)
        {
            return new DriveSdkClientError.IterationFailed("Node iteration was canceled.");
        }

        return new DriveSdkClientError.IterationFailed(exception.Message);
    }

    internal static string ToMessage(DriveSdkClientError error)
        => error switch
        {
            DriveSdkClientError.IterationFailed iterationFailed => iterationFailed.Message,
            DriveSdkClientError.InvalidNode invalidNode => SearchNodeUidMapping.ToWireFormat(invalidNode.NodeUid),
            _ => error.ToString(),
        };

    internal static string ToMessage(SearchEngineError error)
        => error switch
        {
            SearchEngineError.Uninitialised => "Search engine is not initialized.",
            SearchEngineError.ReindexRequired => "Search index is incompatible with this version.",
            SearchEngineError.IndexEmpty => "Search index is empty.",
            SearchEngineError.Storage(var storageMessage) => storageMessage,
            SearchEngineError.Http(var httpMessage) => httpMessage,
            SearchEngineError.Search(var searchMessage) => searchMessage,
            SearchEngineError.Serde => "Search index serialization failed.",
            SearchEngineError.NoEntropySource => "Search engine has no entropy source.",
            SearchEngineError.IndexSizeLimit => "Search index reached the configured size limit.",
            _ => error.ToString(),
        };

    internal static string ToMessage(ExtractEngineError error)
        => error switch
        {
            ExtractEngineError.DriveSdkClient(var driveError) => ToMessage(driveError),
            ExtractEngineError.Http(var httpMessage) => httpMessage,
            ExtractEngineError.Callback(var callbackMessage) => callbackMessage,
            ExtractEngineError.Serde => "Search extraction serialization failed.",
            ExtractEngineError.QueueNotRequested => "Search extraction queue has not been requested yet.",
            _ => error.ToString(),
        };

    internal static Exception ToProtonDriveException(Exception exception)
    {
        if (exception is SearchException or NodeNotFoundException or ProtonDriveException)
        {
            return exception;
        }

        if (exception is SearchEngineErrorException searchEngineErrorException)
        {
            return ToProtonDriveException(searchEngineErrorException.Error);
        }

        if (exception is ExtractEngineErrorException extractEngineErrorException)
        {
            return ToProtonDriveException(extractEngineErrorException.Error);
        }

        if (exception is OperationCanceledException)
        {
            return exception;
        }

        return new ProtonDriveException(exception.Message, exception);
    }

    private static Exception ToProtonDriveException(SearchEngineError error)
        => new SearchException(ToMessage(error));

    private static Exception ToProtonDriveException(ExtractEngineError error)
    {
        if (error is ExtractEngineError.DriveSdkClient(DriveSdkClientError.InvalidNode invalidNode)
            && SearchNodeUidMapping.TryParseProtonDriveNodeUid(invalidNode.NodeUid, out var nodeUid))
        {
            return new NodeNotFoundException(nodeUid, $"Node not found: {SearchNodeUidMapping.ToWireFormat(invalidNode.NodeUid)}");
        }

        return new SearchException(ToMessage(error));
    }

    private static SearchNodeUid ParseSearchNodeUidOrOpaque(string invalidNodeId)
    {
        if (ProtonDriveNodeUid.TryParse(invalidNodeId, out var nodeUid))
        {
            return SearchNodeUidMapping.ToSearchNodeUid(nodeUid.Value);
        }

        var separator = invalidNodeId.IndexOf('~', StringComparison.Ordinal);
        return separator < 0
            ? new SearchNodeUid(invalidNodeId, string.Empty)
            : new SearchNodeUid(invalidNodeId[..separator], invalidNodeId[(separator + 1)..]);
    }
}
