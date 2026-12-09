package me.proton.drive.sdk.extension

import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.entity.PhotoDuplicateMatch
import me.proton.drive.sdk.entity.PhotoDuplicateResult
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.PhotoDuplicateResult.toEntity(): PhotoDuplicateResult = when (status) {
    ProtonDriveSdk.PhotoDuplicateStatus.PHOTO_DUPLICATE_STATUS_DUPLICATE ->
        PhotoDuplicateResult.Duplicate(queryId = queryId, matches = matchesList.map { it.toEntity() })
    ProtonDriveSdk.PhotoDuplicateStatus.PHOTO_DUPLICATE_STATUS_NOT_DUPLICATE ->
        PhotoDuplicateResult.NotDuplicate(queryId = queryId)
    ProtonDriveSdk.PhotoDuplicateStatus.PHOTO_DUPLICATE_STATUS_ERROR ->
        PhotoDuplicateResult.Failure(queryId = queryId, error = error.toException())
    else -> throw IllegalStateException("Invalid photo duplicate status: $status")
}

private fun ProtonDriveSdk.PhotoDuplicateMatch.toEntity(): PhotoDuplicateMatch = when (matchCase) {
    ProtonDriveSdk.PhotoDuplicateMatch.MatchCase.TIMELINE -> PhotoDuplicateMatch.Timeline(
        nodeUid = NodeUid(timeline.nodeUid),
        isUnfinishedUpload = timeline.isUnfinishedUpload,
        clientUid = timeline.clientUid.takeIf { timeline.hasClientUid() },
    )
    ProtonDriveSdk.PhotoDuplicateMatch.MatchCase.REMOVED -> PhotoDuplicateMatch.Removed(
        nodeUid = removed.nodeUid.takeIf { removed.hasNodeUid() }?.let(::NodeUid),
    )
    ProtonDriveSdk.PhotoDuplicateMatch.MatchCase.MATCH_NOT_SET, null ->
        throw IllegalStateException("Invalid photo duplicate match: match not set")
}
