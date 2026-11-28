using CarRental.Core.Common;

namespace CarRental.Core.Attachments;

/// <summary>
/// Any file other than the public car gallery (D12): renter documents, handover and incident photos,
/// maintenance files. Polymorphic owner (<see cref="EntityType"/>, <see cref="EntityId"/>) without a real FK.
/// Soft deleted; files are never removed from disk (D8).
/// </summary>
public class Attachment : BaseEntity<long>
{
    /// <summary>Owner type, one of <see cref="AttachmentEntityTypes"/>.</summary>
    public string EntityType { get; set; } = string.Empty;

    public long EntityId { get; set; }

    /// <summary>What the file is (license, national ID...); used to list and check documents.</summary>
    public AttachmentKind Kind { get; set; } = AttachmentKind.Other;

    /// <summary>Path relative to the storage root of its area (never an absolute path).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Name shown to staff and used for downloads; never used to build a path.</summary>
    public string OriginalFileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    public bool IsPrivate { get; set; } = true;

    public DateTimeOffset UploadedAt { get; set; }
}

/// <summary>Owner types of attachments. Each session adds the types it introduces.</summary>
public static class AttachmentEntityTypes
{
    public const string Customer = "Customer";
    public const string Maintenance = "Maintenance";
    public const string Handover = "Handover";
    public const string Incident = "Incident";
}

/// <summary>Customer document kinds; several files per kind are allowed (e.g. front and back).</summary>
public enum AttachmentKind
{
    Other,
    License,
    NationalId,
}

public sealed record AttachmentDto(
    long Id,
    AttachmentKind Kind,
    string FileName,
    string ContentType,
    long Size,
    DateTimeOffset UploadedAt);

public enum StorageArea
{
    /// <summary>Served directly at /media (car images, logo); random Guid names (D17, D48).</summary>
    Public,

    /// <summary>Served only through the files controller after a token and access check (D17).</summary>
    Private,
}
