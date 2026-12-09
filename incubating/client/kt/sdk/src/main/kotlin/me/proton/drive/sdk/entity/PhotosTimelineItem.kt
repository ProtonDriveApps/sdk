package me.proton.drive.sdk.entity

import java.time.Instant

data class PhotosTimelineItem(
    val nodeUid: NodeUid,
    val captureTime: Instant,
    val activeRevisionUid: RevisionUid,
    /**
     * The tags of the photo, or null when the service did not return them.
     * Tags this version does not know are left out.
     */
    val tags: List<PhotoTag>? = null,
)
