import Foundation

// MARK: - Swift Types (hiding protobuf implementation)

public struct SDKNodeUid: Sendable {
    public let volumeID: String
    public let nodeID: String
    public let sdkCompatibleIdentifier: String

    public init(volumeID: String, nodeID: String) {
        self.volumeID = volumeID
        self.nodeID = nodeID
        self.sdkCompatibleIdentifier = "\(volumeID)~\(nodeID)"
    }

    public init?(sdkCompatibleIdentifier: String) {
        guard let match = sdkCompatibleIdentifier.firstMatch(of: #/(.+)~(.+)/#) else { return nil }
        self.volumeID = String(match.output.1)
        self.nodeID = String(match.output.2)
        self.sdkCompatibleIdentifier = sdkCompatibleIdentifier
    }
}

public struct NodeMoveItem: Sendable {
    public let nodeUid: SDKNodeUid
    public let currentParentUid: SDKNodeUid
    public let currentName: String
    public let targetName: String
    public let newMediaType: String?

    public init(
        nodeUid: SDKNodeUid,
        currentParentUid: SDKNodeUid,
        currentName: String,
        targetName: String,
        newMediaType: String? = nil
    ) {
        self.nodeUid = nodeUid
        self.currentParentUid = currentParentUid
        self.currentName = currentName
        self.targetName = targetName
        self.newMediaType = newMediaType
    }
}

public struct RecentlyAccessedReportItem: Sendable {
    public let nodeUid: SDKNodeUid
    public let accessTime: Date?

    public init(nodeUid: SDKNodeUid, accessTime: Date? = nil) {
        self.nodeUid = nodeUid
        self.accessTime = accessTime
    }
}

public struct SDKRevisionUid: Sendable {
    public let volumeID: String
    public let nodeID: String
    public let revisionID: String
    public let sdkCompatibleIdentifier: String

    public init(sdkNodeUid: SDKNodeUid, revisionID: String) {
        self.init(volumeID: sdkNodeUid.volumeID, nodeID: sdkNodeUid.nodeID, revisionID: revisionID)
    }

    public init(volumeID: String, nodeID: String, revisionID: String) {
        self.volumeID = volumeID
        self.nodeID = nodeID
        self.revisionID = revisionID
        self.sdkCompatibleIdentifier = "\(volumeID)~\(nodeID)~\(revisionID)"
    }

    public init?(sdkCompatibleIdentifier: String) {
        guard let match = sdkCompatibleIdentifier.firstMatch(of: #/(.+)~(.+)~(.+)/#) else { return nil }
        self.volumeID = String(match.output.1)
        self.nodeID = String(match.output.2)
        self.revisionID = String(match.output.3)
        self.sdkCompatibleIdentifier = sdkCompatibleIdentifier
    }
}

/// TLS policy for Proton client connections
public enum TlsPolicy: Sendable {
    case strict
    case noCertificatePinning
    case noCertificateValidation
}

/// Session tokens for authentication
public struct SessionTokens {
    public let accessToken: String
    public let refreshToken: String

    public init(accessToken: String, refreshToken: String) {
        self.accessToken = accessToken
        self.refreshToken = refreshToken
    }
}

/// Proton client configuration options
public struct ClientOptions: Sendable {
    public let baseUrl: String?
    public let userAgent: String?
    public let bindingsLanguage: String?
    public let tlsPolicy: TlsPolicy?
    public let loggerProviderHandle: Int?
    public let entityCachePath: String?
    public let secretCachePath: String?

    public init(baseUrl: String? = nil,
                userAgent: String? = nil,
                bindingsLanguage: String? = nil,
                tlsPolicy: TlsPolicy? = nil,
                loggerProviderHandle: Int? = nil,
                entityCachePath: String? = nil,
                secretCachePath: String? = nil
    ) {
        self.baseUrl = baseUrl
        self.userAgent = userAgent
        self.bindingsLanguage = bindingsLanguage
        self.tlsPolicy = tlsPolicy
        self.loggerProviderHandle = loggerProviderHandle
        self.entityCachePath = entityCachePath
        self.secretCachePath = secretCachePath
    }
}

/// Thumbnail data for file uploads
public struct ThumbnailData: Sendable {
    public enum ThumbnailType: Sendable {
        case thumbnail
        case preview
    }

    public let type: ThumbnailType
    public let data: Data

    public init(type: ThumbnailType, data: Data) {
        self.type = type
        self.data = data
    }
}

/// Extended attribute for photo upload
public struct AdditionalMetadata: Sendable {
    public let name: String
    public let utf8JsonValue: Data

    var toSDK: Proton_Drive_Sdk_AdditionalMetadataProperty {
        Proton_Drive_Sdk_AdditionalMetadataProperty.with {
            $0.name = name
            $0.utf8JsonValue = utf8JsonValue
        }
    }

    public init(name: String, utf8JsonValue: Data) {
        self.name = name
        self.utf8JsonValue = utf8JsonValue
    }

    init(result: Proton_Drive_Sdk_AdditionalMetadataProperty) {
        self.name = result.name
        self.utf8JsonValue = result.utf8JsonValue
    }
}

private struct StringResultParser {
    func parse(_ result: Proton_Drive_Sdk_StringResult) -> Result<String, ProtonDriveSDKDriveError> {
        switch result.result {
        case .value(let string):
            return .success(string)
        case .error(let error):
            return .failure(.init(error: error))
        case .none:
            assertionFailure("Unexpected case")
            return .failure(.init(message: "no value or error set"))
        }
    }
}

public struct FolderNode: Sendable {
    public let uid: SDKNodeUid
    public let parentUid: SDKNodeUid?
    /// Event scope of the node's tree; pass it to the events API
    public let treeEventScopeId: String
    public let name: Result<String, ProtonDriveSDKDriveError>
    /// Created on server
    public let creationTime: TimeInterval
    /// When the node was moved to trash
    public let trashTime: TimeInterval?
    /// Person who named the file
    public let nameAuthor: Author
    public let keyAuthor: Author
    /// Owner of the node, either email or organization
    public let ownedBy: OwnedBy
    /// Whether the node is shared with at least one user or via public link
    public let isShared: Bool
    /// Whether the node is shared by URL
    public let isSharedByUrl: Bool
    /// Highest role the user has on the node; `.inherited` when not shared directly with the user.
    public let directRole: MemberRole
    /// Membership information when the node is shared directly with the user; `nil` otherwise.
    public let membership: Membership?
    public let errors: [ProtonDriveSDKDriveError]

    public init(uid: SDKNodeUid,
                parentUid: SDKNodeUid?,
                name: Result<String, ProtonDriveSDKDriveError>,
                creationTime: TimeInterval,
                trashTime: TimeInterval?,
                nameAuthor: Author,
                keyAuthor: Author,
                ownedBy: OwnedBy,
                isShared: Bool,
                isSharedByUrl: Bool,
                directRole: MemberRole,
                membership: Membership?,
                errors: [ProtonDriveSDKDriveError])
    {
        self.uid = uid
        self.parentUid = parentUid
        self.treeEventScopeId = uid.volumeID
        self.name = name
        self.creationTime = creationTime
        self.trashTime = trashTime
        self.nameAuthor = nameAuthor
        self.keyAuthor = keyAuthor
        self.ownedBy = ownedBy
        self.isShared = isShared
        self.isSharedByUrl = isSharedByUrl
        self.directRole = directRole
        self.membership = membership
        self.errors = errors
    }

    init(sdkFolderNode: Proton_Drive_Sdk_FolderNode) throws {
        guard let uid = SDKNodeUid(sdkCompatibleIdentifier: sdkFolderNode.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkFolderNode.uid))
        }
        self.uid = uid
        self.parentUid = sdkFolderNode.hasParentUid ? .init(sdkCompatibleIdentifier: sdkFolderNode.parentUid) : nil
        self.treeEventScopeId = sdkFolderNode.treeEventScopeID
        self.name = StringResultParser().parse(sdkFolderNode.name)
        self.creationTime = sdkFolderNode.creationTime.timeIntervalSince1970
        self.trashTime = sdkFolderNode.hasTrashTime ? sdkFolderNode.trashTime.timeIntervalSince1970 : nil
        self.nameAuthor = Author(result: sdkFolderNode.nameAuthor)
        self.keyAuthor = Author(result: sdkFolderNode.keyAuthor)
        self.ownedBy = OwnedBy(result: sdkFolderNode.ownedBy)
        self.isShared = sdkFolderNode.isShared
        self.isSharedByUrl = sdkFolderNode.isSharedByURL
        self.directRole = try MemberRole(sdkType: sdkFolderNode.directRole)
        self.membership = sdkFolderNode.hasMembership ? try Membership(membership: sdkFolderNode.membership) : nil
        self.errors = sdkFolderNode.errors.map { ProtonDriveSDKDriveError(error: $0) }
    }
}

public struct AlbumNode: Sendable {
    public let uid: SDKNodeUid
    public let parentUid: SDKNodeUid?
    /// Event scope of the node's tree; pass it to the events API
    public let treeEventScopeId: String
    public let name: Result<String, ProtonDriveSDKDriveError>
    /// Created on server
    public let creationTime: TimeInterval
    /// When the node was moved to trash
    public let trashTime: TimeInterval?
    /// Person who named the album
    public let nameAuthor: Author
    public let keyAuthor: Author
    /// Owner of the node, either email or organization
    public let ownedBy: OwnedBy
    /// Whether the node is shared with at least one user or via public link
    public let isShared: Bool
    /// Whether the node is shared by URL
    public let isSharedByUrl: Bool
    /// Highest role the user has on the node; `.inherited` when not shared directly with the user.
    public let directRole: MemberRole
    /// Membership information when the node is shared directly with the user; `nil` otherwise.
    public let membership: Membership?
    public let errors: [ProtonDriveSDKDriveError]
    /// Number of photos in the album
    public let photoCount: Int64
    /// UID of the cover photo node of the album
    public let coverPhotoNodeUid: SDKNodeUid?
    /// Timestamp of the last activity in the album
    public let lastActivityTime: TimeInterval?

    public init(uid: SDKNodeUid,
                parentUid: SDKNodeUid?,
                name: Result<String, ProtonDriveSDKDriveError>,
                creationTime: TimeInterval,
                trashTime: TimeInterval?,
                nameAuthor: Author,
                keyAuthor: Author,
                ownedBy: OwnedBy,
                isShared: Bool,
                isSharedByUrl: Bool,
                directRole: MemberRole,
                membership: Membership?,
                errors: [ProtonDriveSDKDriveError],
                photoCount: Int64,
                coverPhotoNodeUid: SDKNodeUid?,
                lastActivityTime: TimeInterval?)
    {
        self.uid = uid
        self.parentUid = parentUid
        self.treeEventScopeId = uid.volumeID
        self.name = name
        self.creationTime = creationTime
        self.trashTime = trashTime
        self.nameAuthor = nameAuthor
        self.keyAuthor = keyAuthor
        self.ownedBy = ownedBy
        self.isShared = isShared
        self.isSharedByUrl = isSharedByUrl
        self.directRole = directRole
        self.membership = membership
        self.errors = errors
        self.photoCount = photoCount
        self.coverPhotoNodeUid = coverPhotoNodeUid
        self.lastActivityTime = lastActivityTime
    }

    init(sdkAlbumNode: Proton_Drive_Sdk_AlbumNode) throws {
        guard let uid = SDKNodeUid(sdkCompatibleIdentifier: sdkAlbumNode.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkAlbumNode.uid))
        }
        self.uid = uid
        self.parentUid = sdkAlbumNode.hasParentUid ? .init(sdkCompatibleIdentifier: sdkAlbumNode.parentUid) : nil
        self.treeEventScopeId = sdkAlbumNode.treeEventScopeID
        self.name = StringResultParser().parse(sdkAlbumNode.name)
        self.creationTime = sdkAlbumNode.creationTime.timeIntervalSince1970
        self.trashTime = sdkAlbumNode.hasTrashTime ? sdkAlbumNode.trashTime.timeIntervalSince1970 : nil
        self.nameAuthor = Author(result: sdkAlbumNode.nameAuthor)
        self.keyAuthor = Author(result: sdkAlbumNode.keyAuthor)
        self.ownedBy = OwnedBy(result: sdkAlbumNode.ownedBy)
        self.isShared = sdkAlbumNode.isShared
        self.isSharedByUrl = sdkAlbumNode.isSharedByURL
        self.directRole = try MemberRole(sdkType: sdkAlbumNode.directRole)
        self.membership = sdkAlbumNode.hasMembership ? try Membership(membership: sdkAlbumNode.membership) : nil
        self.errors = sdkAlbumNode.errors.map { ProtonDriveSDKDriveError(error: $0) }
        self.photoCount = sdkAlbumNode.photoCount
        self.coverPhotoNodeUid = sdkAlbumNode.hasCoverPhotoNodeUid
            ? .init(sdkCompatibleIdentifier: sdkAlbumNode.coverPhotoNodeUid)
            : nil
        self.lastActivityTime = sdkAlbumNode.hasLastActivityTime ? sdkAlbumNode.lastActivityTime.timeIntervalSince1970 : nil
    }
}

// FIXME: Preserve distinction between verified and claimed email addresses to match original interface.
public struct Author: Sendable {
    /// `nil` for an anonymous user or an unverified author with no claimed email.
    public let emailAddress: String?
    /// Non-nil when the signature could not be verified; the message can be empty.
    public let signatureVerificationError: String?

    public init(emailAddress: String?, signatureVerificationError: String?) {
        self.emailAddress = emailAddress
        self.signatureVerificationError = signatureVerificationError
    }

    init(result: Proton_Drive_Sdk_AuthorResult) {
        switch result.result {
        case .value(let author):
            self.emailAddress = author.hasEmailAddress ? author.emailAddress : nil
            self.signatureVerificationError = nil
        case .error(let error):
            self.emailAddress = error.hasClaimedAuthor && error.claimedAuthor.hasEmailAddress ? error.claimedAuthor.emailAddress : nil
            self.signatureVerificationError = error.message
        case .none:
            self.emailAddress = nil
            self.signatureVerificationError = "Invalid AuthorResult: no value or error set"
        }
    }
}

/// Owner of the node (who owns the volume where the node is located).
public struct OwnedBy: Sendable {
    /// Email of the owner for regular and photo volumes, nil otherwise
    public let email: String?
    /// Organization name for org. volumes, nil otherwise
    public let organization: String?

    init(result: Proton_Drive_Sdk_OwnedBy) {
        self.email = result.hasEmail ? result.email : nil
        self.organization = result.hasOrganization ? result.organization : nil
    }

    public init(email: String?, organization: String?) {
        self.email = email
        self.organization = organization
    }
}

/// Role of the user on a node, granting a set of permissions.
public enum MemberRole: Sendable {
    /// The role is inherited from an ancestor node; the node is not shared directly with the user.
    case inherited
    /// The user can view the node but not modify it.
    case viewer
    /// The user can view and modify the node.
    case editor
    /// The user can view, modify and manage sharing of the node.
    case admin

    init(sdkType: Proton_Drive_Sdk_MemberRole) throws {
        switch sdkType {
        case .inherited: self = .inherited
        case .viewer: self = .viewer
        case .editor: self = .editor
        case .admin: self = .admin
        case .UNRECOGNIZED:
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Unknown member role: \(sdkType)"))
        }
    }
}

/// Membership information of a node that is shared directly with the user.
/// Available only on nodes with direct access; children do not inherit it.
public struct Membership: Sendable {
    /// Role granted to the user by this membership.
    public let role: MemberRole
    /// When the node was shared with the user.
    public let inviteTime: TimeInterval
    /// Author who shared the node with the user; `signatureVerificationError` is set when the
    /// invitation signature could not be verified (possibly forged).
    public let sharedBy: Author

    public init(role: MemberRole, inviteTime: TimeInterval, sharedBy: Author) {
        self.role = role
        self.inviteTime = inviteTime
        self.sharedBy = sharedBy
    }

    init(membership: Proton_Drive_Sdk_Membership) throws {
        self.role = try MemberRole(sdkType: membership.role)
        self.inviteTime = membership.inviteTime.timeIntervalSince1970
        self.sharedBy = Author(result: membership.sharedBy)
    }
}

public struct FileNode: Sendable {
    public let uid: SDKNodeUid
    public let parentUid: SDKNodeUid?
    /// Event scope of the node's tree; pass it to the events API
    public let treeEventScopeId: String
    public let name: Result<String, ProtonDriveSDKDriveError>
    public let creationTime: TimeInterval
    public let trashTime: TimeInterval?
    /// Person who named the file
    public let nameAuthor: Author
    public let keyAuthor: Author
    /// Owner of the node, either email or organization
    public let ownedBy: OwnedBy
    /// Highest role the user has on the node; `.inherited` when not shared directly with the user.
    public let directRole: MemberRole
    /// Membership information when the node is shared directly with the user; `nil` otherwise.
    public let membership: Membership?
    /// MIME type of the file
    public let mediaType: String
    /// Total size of all revisions, encrypted size on the server
    public let totalStorageSize: Int64
    public let activeRevision: FileRevision
    /// Whether the node is shared with at least one user or via public link
    public let isShared: Bool
    /// Whether the node is shared by URL
    public let isSharedByUrl: Bool
    public let errors: [ProtonDriveSDKDriveError]

    public init(uid: SDKNodeUid,
                parentUid: SDKNodeUid?,
                name: Result<String, ProtonDriveSDKDriveError>,
                creationTime: TimeInterval,
                trashTime: TimeInterval?,
                nameAuthor: Author,
                keyAuthor: Author,
                ownedBy: OwnedBy,
                directRole: MemberRole,
                membership: Membership?,
                mediaType: String,
                totalStorageSize: Int64,
                activeRevision: FileRevision,
                isShared: Bool,
                isSharedByUrl: Bool,
                errors: [ProtonDriveSDKDriveError]) {
        self.uid = uid
        self.parentUid = parentUid
        self.treeEventScopeId = uid.volumeID
        self.name = name
        self.creationTime = creationTime
        self.trashTime = trashTime
        self.nameAuthor = nameAuthor
        self.keyAuthor = keyAuthor
        self.ownedBy = ownedBy
        self.directRole = directRole
        self.membership = membership
        self.mediaType = mediaType
        self.totalStorageSize = totalStorageSize
        self.activeRevision = activeRevision
        self.isShared = isShared
        self.isSharedByUrl = isSharedByUrl
        self.errors = errors
    }

    init(sdkFileNode: Proton_Drive_Sdk_FileNode) throws {
        guard let uid = SDKNodeUid(sdkCompatibleIdentifier: sdkFileNode.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkFileNode.uid))
        }
        self.uid = uid
        self.parentUid = sdkFileNode.hasParentUid ? .init(sdkCompatibleIdentifier: sdkFileNode.parentUid) : nil
        self.treeEventScopeId = sdkFileNode.treeEventScopeID
        self.name = StringResultParser().parse(sdkFileNode.name)
        self.creationTime = sdkFileNode.creationTime.timeIntervalSince1970
        self.trashTime = sdkFileNode.hasTrashTime ? sdkFileNode.trashTime.timeIntervalSince1970 : nil
        self.nameAuthor = Author(result: sdkFileNode.nameAuthor)
        self.keyAuthor = Author(result: sdkFileNode.keyAuthor)
        self.ownedBy = OwnedBy(result: sdkFileNode.ownedBy)
        self.directRole = try MemberRole(sdkType: sdkFileNode.directRole)
        self.membership = sdkFileNode.hasMembership ? try Membership(membership: sdkFileNode.membership) : nil
        self.mediaType = sdkFileNode.mediaType
        self.totalStorageSize = sdkFileNode.totalStorageSize
        self.activeRevision = try FileRevision(sdkFileRevision: sdkFileNode.activeRevision)
        self.isShared = sdkFileNode.isShared
        self.isSharedByUrl = sdkFileNode.isSharedByURL
        self.errors = sdkFileNode.errors.map { ProtonDriveSDKDriveError(error: $0) }
    }
}

public struct PhotoNode: Sendable {
    public let uid: SDKNodeUid
    public let parentUid: SDKNodeUid?
    /// Event scope of the node's tree; pass it to the events API
    public let treeEventScopeId: String
    public let name: Result<String, ProtonDriveSDKDriveError>
    public let creationTime: TimeInterval
    public let trashTime: TimeInterval?
    /// Person who named the photo
    public let nameAuthor: Author
    public let keyAuthor: Author
    /// Owner of the node, either email or organization
    public let ownedBy: OwnedBy
    /// MIME type of the photo
    public let mediaType: String
    /// Total size of all revisions, encrypted size on the server
    public let totalStorageSize: Int64
    public let activeRevision: FileRevision
    /// Whether the node is shared with at least one user or via public link
    public let isShared: Bool
    /// Whether the node is shared by URL
    public let isSharedByUrl: Bool
    /// Highest role the user has on the node; `.inherited` when not shared directly with the user.
    public let directRole: MemberRole
    /// Membership information when the node is shared directly with the user; `nil` otherwise.
    public let membership: Membership?
    public let errors: [ProtonDriveSDKDriveError]
    /// Time the photo was captured
    public let captureTime: TimeInterval
    /// UIDs of the albums the photo belongs to
    public let albumUids: [SDKNodeUid]
    /// Tags of the photo; tags this version does not know are left out
    public let tags: [PhotoTag]
    /// UIDs of related photos, such as the other parts of a burst, a live photo or a motion photo
    public let relatedPhotoUids: [SDKNodeUid]

    public init(uid: SDKNodeUid,
                parentUid: SDKNodeUid?,
                name: Result<String, ProtonDriveSDKDriveError>,
                creationTime: TimeInterval,
                trashTime: TimeInterval?,
                nameAuthor: Author,
                keyAuthor: Author,
                ownedBy: OwnedBy,
                mediaType: String,
                totalStorageSize: Int64,
                activeRevision: FileRevision,
                isShared: Bool,
                isSharedByUrl: Bool,
                directRole: MemberRole,
                membership: Membership?,
                errors: [ProtonDriveSDKDriveError],
                captureTime: TimeInterval,
                albumUids: [SDKNodeUid]) {
        self.uid = uid
        self.parentUid = parentUid
        self.treeEventScopeId = uid.volumeID
        self.name = name
        self.creationTime = creationTime
        self.trashTime = trashTime
        self.nameAuthor = nameAuthor
        self.keyAuthor = keyAuthor
        self.ownedBy = ownedBy
        self.mediaType = mediaType
        self.totalStorageSize = totalStorageSize
        self.activeRevision = activeRevision
        self.isShared = isShared
        self.isSharedByUrl = isSharedByUrl
        self.directRole = directRole
        self.membership = membership
        self.errors = errors
        self.captureTime = captureTime
        self.albumUids = albumUids
        self.tags = []
        self.relatedPhotoUids = []
    }

    init(sdkPhotoNode: Proton_Drive_Sdk_PhotoNode) throws {
        guard let uid = SDKNodeUid(sdkCompatibleIdentifier: sdkPhotoNode.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkPhotoNode.uid))
        }
        self.uid = uid
        self.parentUid = sdkPhotoNode.hasParentUid ? .init(sdkCompatibleIdentifier: sdkPhotoNode.parentUid) : nil
        self.treeEventScopeId = sdkPhotoNode.treeEventScopeID
        self.name = StringResultParser().parse(sdkPhotoNode.name)
        self.creationTime = sdkPhotoNode.creationTime.timeIntervalSince1970
        self.trashTime = sdkPhotoNode.hasTrashTime ? sdkPhotoNode.trashTime.timeIntervalSince1970 : nil
        self.nameAuthor = Author(result: sdkPhotoNode.nameAuthor)
        self.keyAuthor = Author(result: sdkPhotoNode.keyAuthor)
        self.ownedBy = OwnedBy(result: sdkPhotoNode.ownedBy)
        self.mediaType = sdkPhotoNode.mediaType
        self.totalStorageSize = sdkPhotoNode.totalStorageSize
        self.activeRevision = try FileRevision(sdkFileRevision: sdkPhotoNode.activeRevision)
        self.isShared = sdkPhotoNode.isShared
        self.isSharedByUrl = sdkPhotoNode.isSharedByURL
        self.directRole = try MemberRole(sdkType: sdkPhotoNode.directRole)
        self.membership = sdkPhotoNode.hasMembership ? try Membership(membership: sdkPhotoNode.membership) : nil
        self.errors = sdkPhotoNode.errors.map { ProtonDriveSDKDriveError(error: $0) }
        self.captureTime = sdkPhotoNode.captureTime.timeIntervalSince1970
        self.albumUids = sdkPhotoNode.albumUids.compactMap { SDKNodeUid(sdkCompatibleIdentifier: $0) }
        self.tags = sdkPhotoNode.tags.compactMap { PhotoTag(rawValue: $0.rawValue) }
        self.relatedPhotoUids = sdkPhotoNode.relatedPhotoUids.compactMap { SDKNodeUid(sdkCompatibleIdentifier: $0) }
    }
}

public struct FileContentDigests: Sendable {
    /// SHA1 digest of the file content
    public let sha1: Data?
    /// Whether the SHA1 digest was verified against the expected one passed by the client during upload
    public let sha1Verified: Bool

    init(result: Proton_Drive_Sdk_FileContentDigests) {
        self.sha1 = result.hasSha1 ? result.sha1 : nil
        self.sha1Verified = result.sha1Verified
    }

    public init(sha1: Data?, sha1Verified: Bool) {
        self.sha1 = sha1
        self.sha1Verified = sha1Verified
    }
}

public struct ThumbnailHeader: Sendable {
    public enum `Type`: Int, Sendable {
        case thumbnail = 1
        case preview = 2
        case unknown = -1
    }

    public let id: String
    public let type: Type

    public init(id: String, type: Int) {
        self.id = id
        self.type = Type(rawValue: type) ?? .unknown
    }

    init(result: Proton_Drive_Sdk_ThumbnailHeader) {
        self.id = result.id
        self.type = Type(rawValue: result.type.rawValue) ?? .unknown
    }
}

public enum RevisionState: Sendable {
    case active
    case superseded

    init(result: Proton_Drive_Sdk_RevisionState) throws {
        switch result {
        case .active:
            self = .active
        case .superseded:
            self = .superseded
        default:
            throw ProtonDriveSDKError(interopError: .wrongProto(message: "Invalid revision state: \(result)"))
        }
    }
}

public struct FileRevision: Sendable {
    public let uid: SDKRevisionUid
    /// Current state of the revision
    public let state: RevisionState
    /// When the revision was created on the server
    public let creationTime: Double
    /// Encrypted size
    public let storageSize: Int64
    /// Raw size of the revision as stored in extended attributes
    public let claimedSize: Int64?
    /// Claimed file digests for integrity verification
    public let claimedDigests: FileContentDigests
    /// Claimed modification time from the file system, as ISO 8601 with UTC offset, e.g. `2026-10-21T09:55:00.0000000+08:00`.
    /// Values uploaded before the offset was kept are reported in UTC (`+00:00`).
    public let claimedModificationTime: String?
    public let thumbnails: [ThumbnailHeader]
    public let claimedAdditionalMetadata: [AdditionalMetadata]?
    public let contentAuthor: Author?

    public init(uid: SDKRevisionUid,
                state: RevisionState,
                creationTime: Double,
                storageSize: Int64,
                claimedSize: Int64?,
                claimedDigests: FileContentDigests,
                claimedModificationTime: String?,
                thumbnails: [ThumbnailHeader],
                claimedAdditionalMetadata: [AdditionalMetadata]?,
                contentAuthor: Author?) {
        self.uid = uid
        self.state = state
        self.creationTime = creationTime
        self.storageSize = storageSize
        self.claimedSize = claimedSize
        self.claimedDigests = claimedDigests
        self.claimedModificationTime = claimedModificationTime
        self.thumbnails = thumbnails
        self.claimedAdditionalMetadata = claimedAdditionalMetadata
        self.contentAuthor = contentAuthor
    }

    init(sdkFileRevision: Proton_Drive_Sdk_FileRevision) throws {

        guard let id = SDKRevisionUid(sdkCompatibleIdentifier: sdkFileRevision.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkFileRevision.uid))
        }
        self.uid = id
        self.state = try RevisionState(result: sdkFileRevision.state)
        self.creationTime = sdkFileRevision.creationTime.timeIntervalSince1970
        self.storageSize = sdkFileRevision.storageSize
        self.claimedSize = sdkFileRevision.hasClaimedSize ? sdkFileRevision.claimedSize : nil
        self.claimedDigests = FileContentDigests(result: sdkFileRevision.claimedDigests)
        self.claimedModificationTime = sdkFileRevision.hasClaimedModificationTime
        ? sdkFileRevision.claimedModificationTime
        : nil
        self.thumbnails = sdkFileRevision.thumbnails.map { ThumbnailHeader(result: $0) }
        self.claimedAdditionalMetadata = sdkFileRevision.claimedAdditionalMetadata.map { AdditionalMetadata(result: $0) }
        self.contentAuthor = sdkFileRevision.hasContentAuthor ? Author(result: sdkFileRevision.contentAuthor) : nil
    }
}

public enum DriveNode: Sendable {
    case folder(FolderNode)
    case file(FileNode)
    case album(AlbumNode)
    case photo(PhotoNode)

    init(sdkNode: Proton_Drive_Sdk_Node) throws {
        switch sdkNode.node {
        case .folder(let folder):
            self = .folder(try FolderNode(sdkFolderNode: folder))
        case .file(let file):
            self = .file(try FileNode(sdkFileNode: file))
        case .album(let album):
            self = .album(try AlbumNode(sdkAlbumNode: album))
        case .photo(let photo):
            self = .photo(try PhotoNode(sdkPhotoNode: photo))
        case .none:
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Invalid Node: no folder, file, album or photo set"))
        }
    }

    public init(fileNode: FileNode) {
        self = .file(fileNode)
    }

    public init(folderNode: FolderNode) {
        self = .folder(folderNode)
    }

    public init(albumNode: AlbumNode) {
        self = .album(albumNode)
    }

    public init(photoNode: PhotoNode) {
        self = .photo(photoNode)
    }
}

public struct UploadedFileIdentifiers: Sendable {
    public let nodeUid: SDKNodeUid
    public let revisionUid: SDKRevisionUid

    public init(nodeUid: SDKNodeUid, revisionUid: SDKRevisionUid) {
        self.nodeUid = nodeUid
        self.revisionUid = revisionUid
    }

    init?(interopUploadResult: Proton_Drive_Sdk_UploadResult) {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: interopUploadResult.nodeUid),
              let revisionUid = SDKRevisionUid(sdkCompatibleIdentifier: interopUploadResult.revisionUid)
        else { return nil }
        self.nodeUid = nodeUid
        self.revisionUid = revisionUid
    }
}

public struct PhotoTimelineItem: Sendable {
    public let nodeUid: SDKNodeUid
    public let captureTime: Double
    public let activeRevisionUid: SDKRevisionUid
    /// Tags of the photo, or nil when the service did not return them; tags this version does not know are left out
    public let tags: [PhotoTag]?

    public init(nodeUid: SDKNodeUid, captureTime: Double, activeRevisionUid: SDKRevisionUid, tags: [PhotoTag]? = nil) {
        self.nodeUid = nodeUid
        self.captureTime = captureTime
        self.activeRevisionUid = activeRevisionUid
        self.tags = tags
    }

    init?(item: Proton_Drive_Sdk_PhotosTimelineItem) {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: item.nodeUid),
              let activeRevisionUid = SDKRevisionUid(sdkCompatibleIdentifier: item.activeRevisionUid)
        else { return nil }
        self.nodeUid = nodeUid
        self.captureTime = item.captureTime.timeIntervalSince1970
        self.activeRevisionUid = activeRevisionUid
        self.tags = item.hasTags ? item.tags.tags.compactMap { PhotoTag(rawValue: $0.rawValue) } : nil
    }
}

public struct AlbumItem: Sendable {
    public let nodeUid: SDKNodeUid
    public let captureTime: Double
    public let activeRevisionUid: SDKRevisionUid

    public init(nodeUid: SDKNodeUid, captureTime: Double, activeRevisionUid: SDKRevisionUid) {
        self.nodeUid = nodeUid
        self.captureTime = captureTime
        self.activeRevisionUid = activeRevisionUid
    }

    init?(item: Proton_Drive_Sdk_AlbumItem) {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: item.nodeUid),
              let activeRevisionUid = SDKRevisionUid(sdkCompatibleIdentifier: item.activeRevisionUid)
        else { return nil }
        self.nodeUid = nodeUid
        self.captureTime = item.captureTime.timeIntervalSince1970
        self.activeRevisionUid = activeRevisionUid
    }
}

public struct SDKDeviceUid: Sendable {
    public let deviceID: String
    public let sdkCompatibleIdentifier: String

    public init(deviceID: String) {
        self.deviceID = deviceID
        self.sdkCompatibleIdentifier = deviceID
    }

    public init?(sdkCompatibleIdentifier: String) {
        guard !sdkCompatibleIdentifier.isEmpty else { return nil }
        self.deviceID = sdkCompatibleIdentifier
        self.sdkCompatibleIdentifier = sdkCompatibleIdentifier
    }
}

/// Kind of node an available name is requested for (files keep their extension).
public enum SDKAvailableNameTarget: Sendable {
    case file
    case folder

    var sdkType: Proton_Drive_Sdk_AvailableNameTarget {
        switch self {
        case .file: return .file
        case .folder: return .folder
        }
    }
}

/// Platform of a device registered in Proton Drive.
public enum DeviceType: Sendable {
    case windows
    case macOS
    case linux

    var sdkType: Proton_Drive_Sdk_DeviceType {
        switch self {
        case .windows: return .windows
        case .macOS: return .macos
        case .linux: return .linux
        }
    }

    init(sdkType: Proton_Drive_Sdk_DeviceType) throws {
        switch sdkType {
        case .windows: self = .windows
        case .macos: self = .macOS
        case .linux: self = .linux
        case .unspecified, .UNRECOGNIZED:
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Unknown device type: \(sdkType)"))
        }
    }
}

public struct Device: Sendable {
    public let uid: SDKDeviceUid
    public let type: DeviceType
    /// Device name, which may fail to decrypt or have invalid characters.
    public let name: Result<String, ProtonDriveSDKDriveError>
    /// Identifier of the device's root folder.
    public let rootFolderUid: SDKNodeUid
    /// When the device was created on the server.
    public let creationTime: TimeInterval
    /// Last time the device synchronised data, if ever.
    public let lastSyncTime: TimeInterval?
    /// Identifier of the device's share.
    /// To be removed once Volume-based navigation is implemented.
    public let shareID: String

    public init(uid: SDKDeviceUid,
                type: DeviceType,
                name: Result<String, ProtonDriveSDKDriveError>,
                rootFolderUid: SDKNodeUid,
                creationTime: TimeInterval,
                lastSyncTime: TimeInterval?,
                shareID: String) {
        self.uid = uid
        self.type = type
        self.name = name
        self.rootFolderUid = rootFolderUid
        self.creationTime = creationTime
        self.lastSyncTime = lastSyncTime
        self.shareID = shareID
    }

    init(sdkDevice: Proton_Drive_Sdk_Device) throws {
        guard let uid = SDKDeviceUid(sdkCompatibleIdentifier: sdkDevice.uid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkDevice.uid))
        }
        guard let rootFolderUid = SDKNodeUid(sdkCompatibleIdentifier: sdkDevice.rootFolderUid) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: sdkDevice.rootFolderUid))
        }
        self.uid = uid
        self.type = try DeviceType(sdkType: sdkDevice.type)
        self.name = StringResultParser().parse(sdkDevice.name)
        self.rootFolderUid = rootFolderUid
        self.creationTime = sdkDevice.creationTime.timeIntervalSince1970
        self.lastSyncTime = sdkDevice.hasLastSyncTime ? sdkDevice.lastSyncTime.timeIntervalSince1970 : nil
        self.shareID = sdkDevice.shareID
    }
}

/// The result of an operation on an item identified by a UID: a value, or the error that prevented it.
public enum IdentifiedResult<Uid: Sendable, Value: Sendable>: Sendable {
    case success(uid: Uid, value: Value)
    case failure(uid: Uid, error: ProtonDriveSDKError)

    public var uid: Uid {
        switch self {
        case .success(let uid, _), .failure(let uid, _):
            return uid
        }
    }
}

extension IdentifiedResult where Uid == SDKNodeUid, Value == Void {
    init?(sdkNodeResult: Proton_Drive_Sdk_NodeResultPair) {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: sdkNodeResult.nodeUid) else { return nil }
        if sdkNodeResult.hasError {
            self = .failure(uid: nodeUid, error: ProtonDriveSDKError(protoError: sdkNodeResult.error))
        } else {
            self = .success(uid: nodeUid, value: ())
        }
    }
}

extension IdentifiedResult where Uid == SDKNodeUid, Value == DriveNode {
    init?(sdkIdentifiedNodeResult: Proton_Drive_Sdk_IdentifiedNodeResult) {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: sdkIdentifiedNodeResult.nodeUid) else { return nil }
        switch sdkIdentifiedNodeResult.result {
        case .node(let node):
            do {
                self = .success(uid: nodeUid, value: try DriveNode(sdkNode: node))
            } catch let error as ProtonDriveSDKError {
                self = .failure(uid: nodeUid, error: error)
            } catch {
                self = .failure(
                    uid: nodeUid,
                    error: ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Invalid identified node result: \(error)"))
                )
            }
        case .error(let error):
            self = .failure(uid: nodeUid, error: ProtonDriveSDKError(protoError: error))
        case .none:
            self = .failure(
                uid: nodeUid,
                error: ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Invalid identified node result: neither node nor error set"))
            )
        }
    }
}

public struct SDKDriveEvent: Sendable {
    /// The unique event id; use it as the cursor for the next enumeration.
    public let eventId: String
    public let kind: Kind

    public enum Kind: Sendable {
        /// A node was created, updated, moved to/from trash, or made newly accessible.
        case nodeUpdated(nodeUid: SDKNodeUid, parentNodeUid: SDKNodeUid?, isTrashed: Bool, isShared: Bool)
        /// A node was permanently deleted or made no longer accessible to the user.
        case nodeDeleted(nodeUid: SDKNodeUid, parentNodeUid: SDKNodeUid?)
        /// Items shared with the current user changed; refresh the shared-with-me list.
        case sharedWithMeUpdated
        /// The cursor advanced without substantive data changes.
        case cursorAdvanced
        /// Event continuity was lost; mark local state stale and resync from the server.
        case continuityLost
        /// Access to the event scope was lost; stop enumerating it and usually drop its local data.
        case scopeAccessLost
    }

    public init(eventId: String, kind: Kind) {
        self.eventId = eventId
        self.kind = kind
    }

    init(sdkDriveEvent: Proton_Drive_Sdk_DriveEvent) throws {
        self.eventId = sdkDriveEvent.id

        switch sdkDriveEvent.event {
        case .nodeUpdated(let event):
            self.kind = .nodeUpdated(
                nodeUid: try Self.nodeUid(from: event.nodeUid),
                parentNodeUid: try Self.parentNodeUid(event.hasParentNodeUid ? event.parentNodeUid : nil),
                isTrashed: event.isTrashed,
                isShared: event.isShared
            )
        case .nodeDeleted(let event):
            self.kind = .nodeDeleted(
                nodeUid: try Self.nodeUid(from: event.nodeUid),
                parentNodeUid: try Self.parentNodeUid(event.hasParentNodeUid ? event.parentNodeUid : nil)
            )
        case .sharedWithMeUpdated:
            self.kind = .sharedWithMeUpdated
        case .cursorAdvanced:
            self.kind = .cursorAdvanced
        case .continuityLost:
            self.kind = .continuityLost
        case .scopeAccessLost:
            self.kind = .scopeAccessLost
        case .none:
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Invalid DriveEvent: no event kind set"))
        }
    }

    private static func nodeUid(from identifier: String) throws -> SDKNodeUid {
        guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: identifier) else {
            throw ProtonDriveSDKError(interopError: .incorrectIDFormat(id: identifier))
        }
        return nodeUid
    }

    private static func parentNodeUid(_ identifier: String?) throws -> SDKNodeUid? {
        guard let identifier else { return nil }
        return try nodeUid(from: identifier)
    }
}

/// Describes a tag mutation for a single photo: the tags to add and the tags to remove.
/// Tags are raw `PhotoTag` values (0-9); unknown values throw `containsUnknownPhotoTags`.
public struct PhotoTagsUpdate: Sendable {
    public let nodeUid: SDKNodeUid
    public let tagsToAdd: [PhotoTag]
    public let tagsToRemove: [PhotoTag]

    public init(nodeUid: SDKNodeUid, tagsToAdd: [PhotoTag] = [], tagsToRemove: [PhotoTag] = []) {
        self.nodeUid = nodeUid
        self.tagsToAdd = tagsToAdd
        self.tagsToRemove = tagsToRemove
    }
}

/// A local photo to look up in the timeline, identified by a caller-defined `queryId` that is unique within a lookup.
public struct PhotoDuplicateQuery: Sendable {
    public let queryId: String
    /// Name of the local photo, as it would be uploaded.
    public let name: String

    public init(queryId: String, name: String) {
        self.queryId = queryId
        self.name = name
    }
}

/// The kinds of existing photos that count as duplicates of a queried photo.
/// The caller chooses them for each lookup, and each `PhotoDuplicateMatch` case has the name of the kind it reports.
public enum PhotoDuplicateMatchType: Sendable, Hashable {
    /// Active photos and unfinished uploads. An active photo needs the same name and the same content.
    /// An unfinished upload needs only the same name, so its content is not compared.
    case timeline
    /// Trashed and deleted photos. A match needs the same name and the same content.
    case removed

    var sdkMatchType: Proton_Drive_Sdk_PhotoDuplicateMatchType {
        switch self {
        case .timeline: .timeline
        case .removed: .removed
        }
    }
}

/// An existing photo that is a duplicate of a queried photo. The case is the `PhotoDuplicateMatchType` of the photo.
public enum PhotoDuplicateMatch: Sendable {
    /// An active photo with the same name and content, or an unfinished upload with the same name: its upload was
    /// started but not finished. `clientUid` is the client UID of the client that started the unfinished upload, `nil`
    /// for an active photo and when that client did not set one.
    case timeline(nodeUid: SDKNodeUid, isUnfinishedUpload: Bool, clientUid: String?)
    /// A trashed or deleted photo with the same name and content. `nodeUid` is `nil` when the photo is deleted.
    case removed(nodeUid: SDKNodeUid?)

    /// Returns `nil` when the match is not set, is of a type unknown to this binding, or has a malformed node UID.
    init?(sdkMatch: Proton_Drive_Sdk_PhotoDuplicateMatch) {
        switch sdkMatch.match {
        case .timeline(let timeline):
            guard let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: timeline.nodeUid) else { return nil }
            self = .timeline(
                nodeUid: nodeUid,
                isUnfinishedUpload: timeline.isUnfinishedUpload,
                clientUid: timeline.hasClientUid ? timeline.clientUid : nil
            )
        case .removed(let removed):
            if !removed.hasNodeUid {
                self = .removed(nodeUid: nil)
            } else if let nodeUid = SDKNodeUid(sdkCompatibleIdentifier: removed.nodeUid) {
                self = .removed(nodeUid: nodeUid)
            } else {
                return nil
            }
        case .none:
            return nil
        }
    }
}

/// The result of looking up one queried photo in the timeline.
public struct PhotoDuplicateResult: Sendable {
    public enum Status: Sendable {
        /// Every existing photo of the requested match types that is a duplicate of the queried photo. Never empty.
        case duplicate([PhotoDuplicateMatch])
        case notDuplicate
        /// The lookup failed for this query only, for example because the SHA-1 provider threw.
        case error(ProtonDriveSDKError)
    }

    public let queryId: String
    public let status: Status

    public init(queryId: String, status: Status) {
        self.queryId = queryId
        self.status = status
    }

    init(sdkResult: Proton_Drive_Sdk_PhotoDuplicateResult) {
        self.queryId = sdkResult.queryID
        switch sdkResult.status {
        case .duplicate:
            let matches = sdkResult.matches.compactMap(PhotoDuplicateMatch.init(sdkMatch:))
            if matches.count == sdkResult.matches.count {
                self.status = .duplicate(matches)
            } else {
                self.status = .error(ProtonDriveSDKError(
                    interopError: .wrongSDKResponse(message: "Unknown or malformed photo duplicate match")
                ))
            }
        case .notDuplicate:
            self.status = .notDuplicate
        case .error:
            self.status = .error(ProtonDriveSDKError(protoError: sdkResult.error))
        case .unspecified, .UNRECOGNIZED:
            self.status = .error(ProtonDriveSDKError(
                interopError: .wrongSDKResponse(message: "Unknown photo duplicate status: \(sdkResult.status)")
            ))
        }
    }
}

/// Callback for the result of one queried photo, streamed as soon as it is known and not in the order of the queries.
public typealias PhotoDuplicateResultCallback = @Sendable (PhotoDuplicateResult) -> Void

/// Provides the SHA-1 digest (20 bytes) of the content of the photo with the given query ID.
/// The SDK calls it at most once per photo, and only when the content has to be compared.
public typealias PhotoDuplicateSha1Provider = @Sendable (_ queryId: String) async throws -> Data

/// Callback for progress updates
public typealias ProgressCallback = @Sendable (FileOperationProgress) -> Void

/// Progress information for upload/download operations
public struct FileOperationProgress {
    public let bytesCompleted: Int64?
    public let bytesTotal: Int64?

    /// Progress percentage (0.0 to 1.0)
    public var fractionCompleted: Double {
        guard let bytesTotal, let bytesCompleted else { return 0.0 }
        guard bytesTotal > 0 else { return 0.0 }
        let value = Double(bytesCompleted) / Double(bytesTotal)
        return min(1.0, value)
    }

    public var isCompleted: Bool { fractionCompleted == 1.0 }

    public init(bytesCompleted: Int64?, bytesTotal: Int64?) {
        self.bytesCompleted = bytesCompleted
        self.bytesTotal = bytesTotal
    }
}

/// Callback for node UID enumeration updates
public typealias NodeUidCallback = @Sendable (Result<SDKNodeUid, Error>) -> Void

/// Callback for per-node result updates, streamed one per node as each operation completes.
/// The `failure` of a node holds the error that prevented the operation on it and does not stop the other nodes.
/// A failure of the callback itself means that the update could not be decoded.
public typealias NodeResultCallback = @Sendable (Result<IdentifiedResult<SDKNodeUid, Void>, Error>) -> Void

/// Callback for node enumeration updates, called once per requested node.
/// A node that does not exist or is not accessible to the user is a `failure` whose error's `additionalErrorData` is a `NodeNotFoundErrorData`:
/// check the error itself, not its `innerError`, and not only its code, which other API errors can carry too.
/// Any other failure of a node means that the node may still exist, so do not treat it as deleted.
/// A failure of the callback itself means that the update could not be decoded.
public typealias NodeCallback = @Sendable (Result<IdentifiedResult<SDKNodeUid, DriveNode>, Error>) -> Void

/// Callback for device enumeration updates
public typealias DeviceCallback = @Sendable (Result<Device, Error>) -> Void

/// Callback for drive event enumeration updates
public typealias DriveEventCallback = @Sendable (Result<SDKDriveEvent, Error>) -> Void

/// Callback for photo timeline item enumeration updates
public typealias PhotoTimelineItemCallback = @Sendable (Result<PhotoTimelineItem, Error>) -> Void

/// Callback for album item enumeration updates
public typealias AlbumItemCallback = @Sendable (Result<AlbumItem, Error>) -> Void

/// Callback for thumbnail updates, called once per distinct revision UID, in no guaranteed order.
/// A `success` holds the decrypted thumbnail data and a `failure` holds the error that prevented it.
/// A revision with no thumbnail available is a `failure` whose error's `additionalErrorData` is a `ThumbnailNotFoundErrorData`:
/// check the error itself, not its `innerError`, and not only its code, which other API errors can carry too.
/// The failure of one revision does not stop the enumeration.
/// A `nil` value means that the update could not be decoded.
public typealias ThumbnailCallback = @Sendable (Result<IdentifiedResult<SDKRevisionUid, Data>?, Error>) -> Void

/// Recommended delay before repeating a search maintenance call.
@_spi(ExperimentalSearch)
public struct DriveSearchWorkSchedule: Sendable {
    public let recommendedNextCallAfterMs: Int64

    public init(recommendedNextCallAfterMs: Int64) {
        self.recommendedNextCallAfterMs = recommendedNextCallAfterMs
    }
}

@_spi(ExperimentalSearch)
public enum DriveSearchLogicalIndex: Sendable {
    case recentNodes
}

/// A single full-text search hit.
@_spi(ExperimentalSearch)
public struct SearchHit: Sendable {
    public let nodeUid: SDKNodeUid
    public let score: Double

    public init(nodeUid: SDKNodeUid, score: Double) {
        self.nodeUid = nodeUid
        self.score = score
    }
}

/// Callback for search hit enumeration updates
@_spi(ExperimentalSearch)
public typealias SearchHitCallback = @Sendable (Result<SearchHit, Error>) -> Void

extension IdentifiedResult where Uid == SDKRevisionUid, Value == Data {
    init?(revisionThumbnail: Proton_Drive_Sdk_RevisionThumbnail) {
        guard let revisionUid = SDKRevisionUid(sdkCompatibleIdentifier: revisionThumbnail.revisionUid) else {
            return nil
        }
        switch revisionThumbnail.result {
        case .data(let data):
            self = .success(uid: revisionUid, value: data)
        case .error(let error):
            self = .failure(uid: revisionUid, error: ProtonDriveSDKError(protoError: error))
        case .none:
            assert(false, "Unexpected case")
            return nil
        }
    }

    #if DEBUG
    // Only for test
    public init?(uid: SDKRevisionUid, successData: Data?, errorMessage: String?) {
        if let successData {
            self = .success(uid: uid, value: successData)
        } else if let errorMessage {
            self = .failure(uid: uid, error: ProtonDriveSDKError(interopError: .wrongResult(message: errorMessage)))
        } else {
            return nil
        }
    }
    #endif
}
