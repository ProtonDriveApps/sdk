import { getMockTelemetry } from '../../tests/telemetry';
import { DriveAPIService } from '../apiService';
import { ErrorCode } from '../apiService/errorCodes';
import { SDKEvents } from '../sdkEvents';
import { UploadAPIService } from './apiService';

describe('UploadAPIService', () => {
    it('deletes a draft revision at the right URL', async () => {
        const telemetry = getMockTelemetry();
        const httpClient = {
            fetchJson: jest.fn(async () => new Response(JSON.stringify({ Code: ErrorCode.OK }))),
            fetchBlob: jest.fn(),
        };
        const driveApi = new DriveAPIService(telemetry, new SDKEvents(telemetry), httpClient, 'https://api', 'en');
        const api = new UploadAPIService(driveApi, undefined);

        await api.deleteDraftRevision('volumeId~nodeId~revisionId');

        expect(httpClient.fetchJson).toHaveBeenCalledWith(
            expect.objectContaining({
                method: 'DELETE',
                url: 'https://api/drive/v2/volumes/volumeId/files/nodeId/revisions/revisionId',
            }),
        );
    });
});
