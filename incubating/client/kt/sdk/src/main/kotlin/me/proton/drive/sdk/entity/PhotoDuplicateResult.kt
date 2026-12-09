package me.proton.drive.sdk.entity

import me.proton.drive.sdk.ProtonDriveSdkException

sealed interface PhotoDuplicateResult {
    val queryId: String

    /** [matches] holds every existing photo of the requested [PhotoDuplicateMatchType] that is a duplicate. Never empty. */
    data class Duplicate(override val queryId: String, val matches: List<PhotoDuplicateMatch>) : PhotoDuplicateResult
    data class NotDuplicate(override val queryId: String) : PhotoDuplicateResult
    data class Failure(override val queryId: String, val error: ProtonDriveSdkException) : PhotoDuplicateResult
}
