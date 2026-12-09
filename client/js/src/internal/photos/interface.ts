import { PrivateKey } from '../../crypto';
import { AlbumAttributes, MetricVolumeType, PhotoAttributes, PhotoTag } from '../../interface';
import { DecryptedNode, DecryptedUnparsedNode, EncryptedNode } from '../nodes/interface';
import { EncryptedShare } from '../shares';

export interface SharesService {
    getRootIDs(): Promise<{ volumeId: string; rootNodeId: string }>;
    loadEncryptedShare(shareId: string): Promise<EncryptedShare>;
    getSharePrivateKey(shareId: string): Promise<PrivateKey>;
    getMyFilesShareMemberEmailKey(): Promise<{
        email: string;
        addressId: string;
        addressKey: PrivateKey;
        addressKeyId: string;
    }>;
    getContextShareMemberEmailKey(shareId: string): Promise<{
        email: string;
        addressId: string;
        addressKey: PrivateKey;
        addressKeyId: string;
    }>;
    isOwnVolume(volumeId: string): Promise<boolean>;
    getVolumeMetricContext(volumeId: string): Promise<MetricVolumeType>;
}

export type EncryptedPhotoNode = EncryptedNode & {
    photo?: EncryptedPhotoAttributes;
    album?: AlbumAttributes;
};

export type DecryptedUnparsedPhotoNode = DecryptedUnparsedNode & {
    photo?: PhotoAttributes;
    album?: AlbumAttributes;
};

export type DecryptedPhotoNode = DecryptedNode & {
    photo?: PhotoAttributes;
    album?: AlbumAttributes;
};

export type EncryptedPhotoAttributes = Omit<PhotoAttributes, 'albums'> & {
    contentHash?: string;
    albums: (PhotoAttributes['albums'][0] & {
        nameHash?: string;
        contentHash?: string;
    })[];
};

export type TimelineItem = {
    nodeUid: string;
    captureTime: Date;
    /**
     * Tags of the photo, or undefined when the service did not return them.
     * Tags this version does not know are left out.
     */
    tags?: PhotoTag[];
};

export type AlbumItem = {
    nodeUid: string;
    captureTime: Date;
};

/**
 * Existing photo with the same name hash as a queried photo.
 *
 * `linkState` is the raw API value: 0 is a draft, 1 is active, 2 is
 * trashed, and it is missing for a deleted photo. `clientUid` is set only
 * for a draft.
 */
export type PhotoDuplicate = {
    nameHash: string;
    contentHash?: string;
    nodeUid?: string;
    linkState?: number;
    clientUid?: string;
};
