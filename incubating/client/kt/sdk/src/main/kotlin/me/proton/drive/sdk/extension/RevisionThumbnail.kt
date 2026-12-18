package me.proton.drive.sdk.extension

import me.proton.drive.sdk.ProtonDriveSdkException
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.RevisionUid
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.RevisionThumbnail.toEntity(): IdentifiedResult<RevisionUid, ByteArray> {
    val uid = RevisionUid(revisionUid)
    return when (resultCase) {
        ProtonDriveSdk.RevisionThumbnail.ResultCase.DATA -> IdentifiedResult.Success(uid, data.toByteArray())
        ProtonDriveSdk.RevisionThumbnail.ResultCase.ERROR -> IdentifiedResult.Failure(uid, error.toException())
        else -> IdentifiedResult.Failure(
            uid,
            ProtonDriveSdkException("Undefined result type for ${ProtonDriveSdk.RevisionThumbnail::class.simpleName}"),
        )
    }
}
