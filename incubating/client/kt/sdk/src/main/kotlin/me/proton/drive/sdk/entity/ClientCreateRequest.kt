package me.proton.drive.sdk.entity

import me.proton.drive.sdk.LoggerProvider

data class ClientCreateRequest(
    val baseUrl: String,
    val loggerProvider: LoggerProvider,
    val bindingsLanguage: String? = null,
    val uid: String? = null,
    val apiCallTimeout: Int? = null,
    val storageCallTimeout: Int? = null,
    val blockTransferParallelism: Int? = null,
    val firstLevelCacheMaxEntryCount: Int? = null,
    val secondLevelCache: SecondLevelCacheConfiguration? = null,
    val searchIndexPath: String? = null,
) {
    init {
        require(baseUrl.isNotBlank()) { "The base URL must not be blank" }
    }
}
