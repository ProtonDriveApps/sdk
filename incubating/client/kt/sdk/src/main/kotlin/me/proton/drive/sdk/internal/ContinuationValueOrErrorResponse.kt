package me.proton.drive.sdk.internal

import kotlinx.coroutines.CancellableContinuation
import me.proton.drive.sdk.converter.AnyConverter
import proton.drive.sdk.ProtonDriveSdk.Response.ResultCase.ERROR
import proton.drive.sdk.ProtonDriveSdk.Response.ResultCase.RESULT_NOT_SET
import proton.drive.sdk.ProtonDriveSdk.Response.ResultCase.VALUE
import java.nio.ByteBuffer
import kotlin.coroutines.Continuation

class ContinuationValueOrErrorResponse<T>(
    continuation: CancellableContinuation<T>,
    private val anyConverter: AnyConverter<T>,
    onDropped: ((T) -> Unit)? = null,
    onFailed: (() -> Unit)? = null,
) : BaseContinuationResponse<T>(continuation, onDropped, onFailed) {

    override fun invoke(data: ByteBuffer) = parse(data) { response ->
        when (response.resultCase) {
            VALUE -> {
                if (response.value.typeUrl != anyConverter.typeUrl) {
                    error("Wrong converter for ${response.value.typeUrl} (${anyConverter.typeUrl})")
                }
                anyConverter.convert(response.value)
            }

            RESULT_NOT_SET -> error("No response (not set)")
            ERROR -> error(response.error)
            null -> error("No response (null)")
        }
    }
}
