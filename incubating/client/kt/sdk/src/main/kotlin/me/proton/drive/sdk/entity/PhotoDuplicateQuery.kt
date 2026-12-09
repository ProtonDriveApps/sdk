package me.proton.drive.sdk.entity

/**
 * A local photo to look up in the timeline.
 *
 * @property queryId Caller-defined identifier, unique within a call. It is passed to the SHA-1 callback and back in the result.
 * @property name Name of the local photo, as it would be uploaded.
 */
data class PhotoDuplicateQuery(
    val queryId: String,
    val name: String,
)
