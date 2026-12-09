package me.proton.drive.sdk.entity

/**
 * The kinds of existing photos that count as duplicates of a queried photo.
 * The caller chooses them for each lookup, and each [PhotoDuplicateMatch] case has the name of the kind it reports.
 */
enum class PhotoDuplicateMatchType {
    /**
     * Active photos and unfinished uploads. An active photo needs the same name and the same content. An unfinished
     * upload needs only the same name, so its content is not compared.
     */
    Timeline,

    /** Trashed and deleted photos. A match needs the same name and the same content. */
    Removed,
}
