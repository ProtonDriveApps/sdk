import { ProtonDriveHTTPClient, ThumbnailType } from '../../interface';
import { getMockTelemetry } from '../../tests/telemetry';
import { DriveAPIService, ErrorCode } from '../apiService';
import { SDKEvents } from '../sdkEvents';
import { UnauthDriveAPIService } from '../sharingPublic/unauthApiService';
import { makeNodeRevisionUid } from '../uids';
import { DownloadAPIService } from './apiService';

const baseUrl = 'https://drive.proton.me/api';

type ThumbnailsRequestBody = { RevisionIDs: string[]; Type: number };
type FetchJsonRequest = { url: string; method: string; json: ThumbnailsRequestBody };

function mockHttpClient(revisionIdsWithoutThumbnail: string[] = []): ProtonDriveHTTPClient {
    return {
        fetchJson: jest.fn(async (request: Parameters<ProtonDriveHTTPClient['fetchJson']>[0]) => {
            const { RevisionIDs } = request.json as ThumbnailsRequestBody;
            const thumbnails: { RevisionID: string; BareURL: string; Token: string }[] = [];
            const errors: { RevisionID: string; Error: string; Code: number }[] = [];
            for (const revisionId of RevisionIDs) {
                if (revisionIdsWithoutThumbnail.includes(revisionId)) {
                    errors.push({ RevisionID: revisionId, Error: 'Thumbnail not found', Code: 2501 });
                } else {
                    const token = `token-${revisionId}`;
                    thumbnails.push({ RevisionID: revisionId, BareURL: `url-${revisionId}`, Token: token });
                }
            }
            const body = { Code: ErrorCode.OK, Thumbnails: thumbnails, Errors: errors };
            return new Response(JSON.stringify(body), { status: 200 });
        }),
        fetchBlob: jest.fn(),
    };
}

function getRequests(httpClient: ProtonDriveHTTPClient): FetchJsonRequest[] {
    return (httpClient.fetchJson as jest.Mock).mock.calls.map(([request]) => request);
}

function getMockSDKEvents(): SDKEvents {
    // @ts-expect-error No need to implement all methods for mocking
    return {
        transfersPaused: jest.fn(),
        transfersResumed: jest.fn(),
        requestsThrottled: jest.fn(),
        requestsUnthrottled: jest.fn(),
    };
}

describe('DownloadAPIService.iterateThumbnails', () => {
    it('should request thumbnails by revisions per volume in the signed-in context', async () => {
        // Arrange
        const httpClient = mockHttpClient();
        const api = new DownloadAPIService(
            new DriveAPIService(getMockTelemetry(), getMockSDKEvents(), httpClient, baseUrl, 'en'),
        );
        const nodeRevisionUids = [
            makeNodeRevisionUid('volume1', 'node1', 'rev1'),
            makeNodeRevisionUid('volume2', 'node2', 'rev2'),
            makeNodeRevisionUid('volume1', 'node3', 'rev3'),
        ];

        // Act
        const results = await Array.fromAsync(api.iterateThumbnails(nodeRevisionUids, ThumbnailType.Type1));

        // Assert
        expect(getRequests(httpClient).map(({ url, method, json }) => ({ url, method, json }))).toEqual([
            {
                url: `${baseUrl}/drive/volumes/volume1/revisions/thumbnails`,
                method: 'POST',
                json: { RevisionIDs: ['rev1', 'rev3'], Type: 1 },
            },
            {
                url: `${baseUrl}/drive/volumes/volume2/revisions/thumbnails`,
                method: 'POST',
                json: { RevisionIDs: ['rev2'], Type: 1 },
            },
        ]);
        expect(results).toEqual([
            { uid: nodeRevisionUids[0], ok: true, bareUrl: 'url-rev1', token: 'token-rev1' },
            { uid: nodeRevisionUids[2], ok: true, bareUrl: 'url-rev3', token: 'token-rev3' },
            { uid: nodeRevisionUids[1], ok: true, bareUrl: 'url-rev2', token: 'token-rev2' },
        ]);
    });

    it('should request thumbnails through the unauth endpoint in the public link context', async () => {
        // Arrange
        const httpClient = mockHttpClient();
        const api = new DownloadAPIService(
            new UnauthDriveAPIService(getMockTelemetry(), getMockSDKEvents(), httpClient, baseUrl, 'en'),
        );
        const nodeRevisionUids = [makeNodeRevisionUid('volume1', 'node1', 'rev1')];

        // Act
        const results = await Array.fromAsync(api.iterateThumbnails(nodeRevisionUids, ThumbnailType.Type2));

        // Assert
        expect(getRequests(httpClient).map(({ url, method, json }) => ({ url, method, json }))).toEqual([
            {
                url: `${baseUrl}/drive/unauth/volumes/volume1/revisions/thumbnails`,
                method: 'POST',
                json: { RevisionIDs: ['rev1'], Type: 2 },
            },
        ]);
        expect(results).toEqual([{ uid: nodeRevisionUids[0], ok: true, bareUrl: 'url-rev1', token: 'token-rev1' }]);
    });

    it('should report revisions without thumbnail as errors', async () => {
        // Arrange
        const httpClient = mockHttpClient(['rev2']);
        const api = new DownloadAPIService(
            new DriveAPIService(getMockTelemetry(), getMockSDKEvents(), httpClient, baseUrl, 'en'),
        );
        const nodeRevisionUids = [
            makeNodeRevisionUid('volume1', 'node1', 'rev1'),
            makeNodeRevisionUid('volume1', 'node2', 'rev2'),
        ];

        // Act
        const results = await Array.fromAsync(api.iterateThumbnails(nodeRevisionUids, ThumbnailType.Type1));

        // Assert
        expect(results).toEqual([
            { uid: nodeRevisionUids[0], ok: true, bareUrl: 'url-rev1', token: 'token-rev1' },
            { uid: nodeRevisionUids[1], ok: false, error: 'Thumbnail not found' },
        ]);
    });

    it('should split revisions of one volume into batches of at most 150', async () => {
        // Arrange
        const httpClient = mockHttpClient();
        const api = new DownloadAPIService(
            new DriveAPIService(getMockTelemetry(), getMockSDKEvents(), httpClient, baseUrl, 'en'),
        );
        const nodeRevisionUids = Array.from({ length: 151 }, (_, index) =>
            makeNodeRevisionUid('volume1', `node${index}`, `rev${index}`),
        );

        // Act
        const results = await Array.fromAsync(api.iterateThumbnails(nodeRevisionUids, ThumbnailType.Type1));

        // Assert
        expect(getRequests(httpClient).map(({ json }) => json.RevisionIDs.length)).toEqual([150, 1]);
        expect(results).toHaveLength(151);
    });
});
