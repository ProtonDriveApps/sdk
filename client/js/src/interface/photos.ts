import { MissingNode, NodeEntity, NodeType } from './nodes';

/**
 * Node representing a photo or album, or missing node for Photos SDK.
 *
 * See `MaybeMissingNode` for more information.
 */
export type MaybeMissingPhotoNode = PhotoNode | MissingNode;

/**
 * Node representing a photo or album for Photos SDK.
 *
 * See `NodeEntity` for more information.
 */
export type PhotoNode = NodeEntity & {
    type: NodeType.Photo | NodeType.Album | NodeType.Folder;
    photo?: PhotoAttributes;
    album?: AlbumAttributes;
};

/**
 * Attributes of a photo.
 *
 * Only nodes of type `NodeType.Photo` have property of this type.
 */
export type PhotoAttributes = {
    /**
     * Date used for sorting in the photo timeline.
     */
    captureTime: Date;
    /**
     * Photo can consist of multiple photos or vidoes (e.g., live photo).
     * Only the main photos are iterated and each main photo will have
     * set the list of related photo UIDs that client can use to load
     * the related photos. All the related photos will have set the
     * main photo UID.
     */
    mainPhotoNodeUid?: string;
    relatedPhotoNodeUids: string[];
    /**
     * List of albums in which the photo is included.
     */
    albums: {
        nodeUid: string;
        additionTime: Date;
    }[];
    /**
     * List of tags assigned to the photo.
     */
    tags: PhotoTag[];
};

export enum PhotoTag {
    Favorites = 0,
    Screenshots = 1,
    Videos = 2,
    LivePhotos = 3,
    MotionPhotos = 4,
    Selfies = 5,
    Portraits = 6,
    Bursts = 7,
    Panoramas = 8,
    Raw = 9,
}

/**
 * Local photo to look up in the timeline by `findPhotoDuplicates`.
 */
export type PhotoDuplicateQuery = {
    /**
     * Caller-defined identifier, unique within a call. It is passed to
     * the SHA1 callback and back in the result.
     */
    queryId: string;
    /**
     * Name of the local photo, as it would be uploaded.
     */
    name: string;
};

/**
 * Kinds of existing photos that count as duplicates of a queried photo.
 *
 * The caller chooses them for each lookup, and each `PhotoDuplicateMatch`
 * has the `type` of the kind it reports.
 */
export enum PhotoDuplicateMatchType {
    /**
     * Active photos and unfinished uploads. An active photo needs the same
     * name and the same content. An unfinished upload needs only the same
     * name, so the content is not compared and the SHA1 is not generated
     * for it.
     */
    Timeline = 'timeline',
    /**
     * Trashed and deleted photos. A match needs the same name and the same
     * content.
     */
    Removed = 'removed',
}

/**
 * Existing photo that is a duplicate of a queried photo.
 */
export type PhotoDuplicateMatch =
    | {
          /**
           * Active photo with the same name and content, or unfinished upload
           * with the same name. An unfinished upload is still in progress, or
           * it failed and was left behind. The caller decides what to do with
           * it, for example skip, wait or replace it.
           */
          type: PhotoDuplicateMatchType.Timeline;
          nodeUid: string;
          /**
           * Whether the photo is an unfinished upload, which matches on its
           * name alone.
           */
          isUnfinishedUpload: boolean;
          /**
           * UID of the client that started the unfinished upload. Missing for
           * an active photo, and when that client did not set one. The caller
           * compares it with its own client UID to know whether it started
           * the upload.
           */
          clientUid?: string;
      }
    | {
          /**
           * Trashed or deleted photo with the same name and content.
           */
          type: PhotoDuplicateMatchType.Removed;
          /**
           * UID of the photo. Missing when the photo is deleted.
           */
          nodeUid?: string;
      };

/**
 * Outcome of looking up one queried photo by `findPhotoDuplicates`.
 */
export enum PhotoDuplicateStatus {
    Duplicate = 'duplicate',
    NotDuplicate = 'notDuplicate',
    Error = 'error',
}

/**
 * Result of looking up one queried photo by `findPhotoDuplicates`.
 *
 * When the photo is a duplicate, `matches` holds all existing photos of the
 * requested match types that are duplicates of the queried photo. It is never
 * empty.
 */
export type PhotoDuplicateResult =
    | { queryId: string; status: PhotoDuplicateStatus.Duplicate; matches: PhotoDuplicateMatch[] }
    | { queryId: string; status: PhotoDuplicateStatus.NotDuplicate }
    | { queryId: string; status: PhotoDuplicateStatus.Error; error: Error };

/**
 * Attributes of an album.
 *
 * Only nodes of type `NodeType.Album` have property of this type.
 */
export type AlbumAttributes = {
    /**
     * Number of photos in the album.
     */
    photoCount: number;
    /**
     * UID of the cover photo node of the album.
     */
    coverPhotoNodeUid?: string;
    /**
     * Timestamp of the last activity in the album.
     */
    lastActivityTime: Date;
};
