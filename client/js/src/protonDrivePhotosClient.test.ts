import { MemoryCache } from './cache';
import { PhotoTag } from './interface';
import { ProtonDrivePhotosClient } from './protonDrivePhotosClient';
import { getMockTelemetry } from './tests/telemetry';

describe('ProtonDrivePhotosClient', () => {
    describe('iterateTimeline', () => {
        const items = [{ nodeUid: 'volumeId~node1', captureTime: new Date(0), tags: [PhotoTag.Favorites] }];
        let client: ProtonDrivePhotosClient;
        let iterateTimeline: jest.SpyInstance;

        beforeEach(() => {
            client = new ProtonDrivePhotosClient({
                // @ts-expect-error No need to implement all methods for mocking
                httpClient: {},
                entitiesCache: new MemoryCache(),
                cryptoCache: new MemoryCache(),
                // @ts-expect-error No need to implement all methods for mocking
                account: {},
                // @ts-expect-error No need to implement all methods for mocking
                openPGPCryptoModule: {},
                // @ts-expect-error No need to implement all methods for mocking
                srpModule: {},
                telemetry: getMockTelemetry(),
            });
            iterateTimeline = jest
                .spyOn(client['photos'].timeline, 'iterateTimeline')
                .mockImplementation(async function* () {
                    yield* items;
                });
        });

        it('should carry the tags of timeline items', async () => {
            const signal = new AbortController().signal;

            const result = await Array.fromAsync(client.iterateTimeline(signal));

            expect(result).toEqual(items);
            expect(iterateTimeline).toHaveBeenCalledWith(signal);
        });
    });
});
