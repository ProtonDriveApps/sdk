package me.proton.drive.sdk.entity

import me.proton.drive.sdk.ProtonDriveSdkException

/**
 * The result of an operation on an item identified by a UID: a value, or the failure that prevented it.
 */
sealed interface IdentifiedResult<out Uid, out Value> {
    val uid: Uid

    data class Success<out Uid, out Value>(
        override val uid: Uid,
        val value: Value,
    ) : IdentifiedResult<Uid, Value>

    data class Failure<out Uid>(
        override val uid: Uid,
        val error: ProtonDriveSdkException,
    ) : IdentifiedResult<Uid, Nothing>
}
