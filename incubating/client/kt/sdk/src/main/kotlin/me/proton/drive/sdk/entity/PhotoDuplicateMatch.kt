package me.proton.drive.sdk.entity

/**
 * An existing photo that is a duplicate of a queried photo. The case is the [PhotoDuplicateMatchType] of the photo.
 */
sealed interface PhotoDuplicateMatch {
    /**
     * An active photo with the same name and content, or an unfinished upload with the same name: its upload was
     * started but not finished.
     *
     * @property isUnfinishedUpload Whether the photo is an unfinished upload, which matches on its name alone.
     * @property clientUid The client UID of the client that started the unfinished upload, `null` for an active photo
     * and when that client did not set one.
     */
    data class Timeline(
        val nodeUid: NodeUid,
        val isUnfinishedUpload: Boolean,
        val clientUid: String?,
    ) : PhotoDuplicateMatch

    /**
     * A trashed or deleted photo with the same name and content.
     *
     * @property nodeUid `null` when the photo is deleted.
     */
    data class Removed(val nodeUid: NodeUid?) : PhotoDuplicateMatch
}
