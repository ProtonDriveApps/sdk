package me.proton.drive.sdk.extension

import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.NodeUid
import proton.drive.sdk.ProtonDriveSdk

fun ProtonDriveSdk.NodeResultListResponse.toEntity(): List<IdentifiedResult<NodeUid, Unit>> =
    resultsList.map { it.toEntity() }

fun ProtonDriveSdk.NodeResultPair.toEntity(): IdentifiedResult<NodeUid, Unit> =
    if (hasError()) {
        IdentifiedResult.Failure(uid = NodeUid(nodeUid), error = error.toException())
    } else {
        IdentifiedResult.Success(uid = NodeUid(nodeUid), value = Unit)
    }
