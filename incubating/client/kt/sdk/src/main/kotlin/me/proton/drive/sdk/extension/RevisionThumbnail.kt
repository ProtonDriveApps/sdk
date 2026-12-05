package me.proton.drive.sdk.extension

import me.proton.drive.sdk.ProtonDriveSdkException
import me.proton.drive.sdk.entity.RevisionThumbnail
import me.proton.drive.sdk.entity.RevisionUid
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.RevisionThumbnail.toEntity(): RevisionThumbnail = RevisionThumbnail(
    uid = RevisionUid(revisionUid),
    result = when (resultCase) {
        ProtonDriveSdk.RevisionThumbnail.ResultCase.DATA -> Result.success(data.toByteArray())
        ProtonDriveSdk.RevisionThumbnail.ResultCase.ERROR -> Result.failure(
            error.toException()
        )
        else -> Result.failure(
            ProtonDriveSdkException(
                "Undefined result type for ${ProtonDriveSdk.RevisionThumbnail::class.simpleName}"
            )
        )
    }
)
