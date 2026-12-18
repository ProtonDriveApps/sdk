package me.proton.drive.sdk.extension

import me.proton.drive.sdk.ProtonDriveSdkException
import me.proton.drive.sdk.entity.IdentifiedResult
import me.proton.drive.sdk.entity.Node
import me.proton.drive.sdk.entity.NodeUid
import proton.drive.sdk.ProtonDriveSdk

@Suppress("TooGenericExceptionCaught")
fun ProtonDriveSdk.IdentifiedNodeResult.toEntity(): IdentifiedResult<NodeUid, Node> {
    val uid = NodeUid(nodeUid)
    return when (resultCase) {
        ProtonDriveSdk.IdentifiedNodeResult.ResultCase.NODE -> try {
            IdentifiedResult.Success(uid, node.toEntity())
        } catch (exception: Exception) {
            IdentifiedResult.Failure(
                uid,
                exception as? ProtonDriveSdkException
                    ?: ProtonDriveSdkException("Invalid node ${nodeUid}: ${exception.message}", exception),
            )
        }
        ProtonDriveSdk.IdentifiedNodeResult.ResultCase.ERROR -> IdentifiedResult.Failure(uid, error.toException())
        else -> IdentifiedResult.Failure(
            uid,
            ProtonDriveSdkException(
                "Undefined result type for ${ProtonDriveSdk.IdentifiedNodeResult::class.simpleName}"
            ),
        )
    }
}
