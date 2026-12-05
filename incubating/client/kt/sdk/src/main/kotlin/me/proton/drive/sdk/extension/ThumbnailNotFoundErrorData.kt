package me.proton.drive.sdk.extension

import me.proton.drive.sdk.ProtonSdkError
import me.proton.drive.sdk.entity.RevisionUid
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.ThumbnailNotFoundErrorData.toEntity() = ProtonSdkError.Data.ThumbnailNotFound(
    revisionUid = takeIf { hasRevisionUid() }?.let { RevisionUid(revisionUid) },
)
