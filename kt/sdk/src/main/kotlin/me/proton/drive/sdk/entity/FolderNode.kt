package me.proton.drive.sdk.entity

data class FolderNode(
    override val uid: String,
    override val parentUid: String?,
    override val treeEventScopeId: String,
    override val name: String,
    override val creationTime: Long,
    override val trashTime: Long?,
    override val nameAuthor: Result<Author>,
    override val author: Result<Author>,
) : Node

