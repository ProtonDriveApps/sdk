package me.proton.drive.sdk.entity

data class Author(
    /** The author's email address, or `null` for an anonymous user or an unverified author with no claimed email. */
    val emailAddress: String?,
)
