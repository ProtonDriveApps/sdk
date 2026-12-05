package me.proton.drive.sdk.entity

data class RevisionThumbnail(
    val uid: RevisionUid,
    val result: Result<ByteArray>
)
