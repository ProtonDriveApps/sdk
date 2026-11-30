import { getMockLogger } from '../../tests/logger';
import { DriveAPIService } from '../apiService';
import { ShareTargetType } from '../shares';
import { SharingAPIService } from './apiService';

describe('SharingAPIService', () => {
    let apiMock: DriveAPIService;
    let api: SharingAPIService;

    beforeEach(() => {
        // @ts-expect-error Mocking for testing purposes
        apiMock = {
            get: jest.fn(),
        };

        api = new SharingAPIService(getMockLogger(), apiMock, [
            ShareTargetType.Root,
            ShareTargetType.Folder,
            ShareTargetType.File,
        ]);
    });

    describe('iterateNodeInvitationUids', () => {
        it('should request link access of the node and yield its invitation UIDs', async () => {
            // Arrange
            const signal = new AbortController().signal;
            apiMock.get = jest.fn().mockResolvedValue({
                ContextShare: { VolumeID: 'volumeId', ShareID: 'shareId', LinkID: 'nodeId' },
                Invitations: [
                    { VolumeID: 'volumeId', ShareID: 'shareId1', InvitationID: 'invitationId1', ShareTargetType: 2 },
                    { VolumeID: 'volumeId', ShareID: 'shareId2', InvitationID: 'invitationId2', ShareTargetType: 1 },
                ],
                Code: 1000,
            });

            // Act
            const result = await Array.fromAsync(api.iterateNodeInvitationUids('volumeId~nodeId', signal));

            // Assert
            expect(result).toEqual(['shareId1~invitationId1', 'shareId2~invitationId2']);
            expect(apiMock.get).toHaveBeenCalledWith(
                'drive/v2/user-link-access?VolumeID=volumeId&LinkID=nodeId',
                signal,
            );
        });

        it('should yield nothing when there are no invitations', async () => {
            // Arrange
            apiMock.get = jest.fn().mockResolvedValue({
                ContextShare: { VolumeID: 'volumeId', ShareID: 'shareId', LinkID: 'nodeId' },
                Invitations: null,
                Code: 1000,
            });

            // Act
            const result = await Array.fromAsync(api.iterateNodeInvitationUids('volumeId~nodeId'));

            // Assert
            expect(result).toEqual([]);
        });

        it('should skip invitations of unsupported share target types', async () => {
            // Arrange
            apiMock.get = jest.fn().mockResolvedValue({
                ContextShare: null,
                Invitations: [
                    { VolumeID: 'volumeId', ShareID: 'shareId1', InvitationID: 'invitationId1', ShareTargetType: 3 },
                    { VolumeID: 'volumeId', ShareID: 'shareId2', InvitationID: 'invitationId2', ShareTargetType: 2 },
                ],
                Code: 1000,
            });

            // Act
            const result = await Array.fromAsync(api.iterateNodeInvitationUids('volumeId~nodeId'));

            // Assert
            expect(result).toEqual(['shareId2~invitationId2']);
        });
    });
});
