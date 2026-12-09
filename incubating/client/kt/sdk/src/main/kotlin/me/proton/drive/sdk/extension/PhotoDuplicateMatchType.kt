package me.proton.drive.sdk.extension

import me.proton.drive.sdk.entity.PhotoDuplicateMatchType
import proton.drive.sdk.ProtonDriveSdk

fun PhotoDuplicateMatchType.toProto(): ProtonDriveSdk.PhotoDuplicateMatchType = when (this) {
    PhotoDuplicateMatchType.Timeline -> ProtonDriveSdk.PhotoDuplicateMatchType.PHOTO_DUPLICATE_MATCH_TYPE_TIMELINE
    PhotoDuplicateMatchType.Removed -> ProtonDriveSdk.PhotoDuplicateMatchType.PHOTO_DUPLICATE_MATCH_TYPE_REMOVED
}
