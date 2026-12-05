package me.proton.drive.sdk.extension

import me.proton.drive.sdk.entity.NodeUid
import me.proton.drive.sdk.entity.PhotosTimelineItem
import me.proton.drive.sdk.entity.RevisionUid
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.PhotosTimelineItem.toEntity() = PhotosTimelineItem(
    nodeUid = NodeUid(nodeUid),
    captureTime = captureTime.toInstant(),
    activeRevisionUid = RevisionUid(activeRevisionUid),
)
