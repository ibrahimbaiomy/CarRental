using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Attachments;

/// <summary>Private file ready to stream.</summary>
public sealed record AttachmentFileDto(Stream Content, string ContentType, string FileName);

/// <summary>
/// Private attachments (D12, D17). Storing, listing and deleting are internal helpers: the feature
/// services (customers, later handovers and incidents) check who may do what before calling them.
/// Opening a file goes through <see cref="OpenPrivateAsync"/>, the single access rule: any staff role,
/// or a renter for the documents of their own customer record (D14, D17).
/// </summary>
public class AttachmentService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IFileStorage _storage;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly UploadOptions _options;

    public AttachmentService(
        IDbContextFactory<AppDbContext> contextFactory,
        IFileStorage storage,
        ICurrentUser currentUser,
        IClock clock,
        IOptions<UploadOptions> options)
    {
        _contextFactory = contextFactory;
        _storage = storage;
        _currentUser = currentUser;
        _clock = clock;
        _options = options.Value;
    }

    /// <summary>Opens a private attachment after the access check (called with the id from a valid token).</summary>
    public async Task<Result<AttachmentFileDto>> OpenPrivateAsync(long attachmentId, CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var attachment = await db.Attachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.IsPrivate, cancellationToken);

        if (!await CanOpenAsync(db, attachment, cancellationToken))
        {
            return Result<AttachmentFileDto>.Failure(CommonErrors.Forbidden);
        }

        if (attachment is null || !StoragePaths.IsSafeRelative(attachment.Path))
        {
            return Result<AttachmentFileDto>.Failure(CommonErrors.NotFound);
        }

        var stream = await _storage.OpenReadAsync(StorageArea.Private, attachment.Path, cancellationToken);
        return stream is null
            ? Result<AttachmentFileDto>.Failure(CommonErrors.NotFound)
            : new AttachmentFileDto(stream, attachment.ContentType, attachment.OriginalFileName);
    }

    /// <summary>Validates and stores a private file (a document unless <paramref name="uploadKind"/> says otherwise). No permission check: the caller has done it.</summary>
    /// <param name="content">Seekable stream with the whole upload.</param>
    internal async Task<Result<AttachmentDto>> StorePrivateAsync(
        string entityType,
        long entityId,
        AttachmentKind kind,
        string? originalFileName,
        Stream content,
        CancellationToken cancellationToken = default,
        UploadKind uploadKind = UploadKind.Document)
    {
        var header = await UploadRules.ReadHeaderAsync(content, cancellationToken);
        var check = UploadRules.Validate(uploadKind, content.Length, header, _options);
        if (check.IsFailure)
        {
            return Result<AttachmentDto>.FromFailure(check);
        }

        var path = await _storage.SaveAsync(StorageArea.Private, content, UploadRules.Extension(check.Value), cancellationToken);

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var attachment = new Attachment
        {
            EntityType = entityType,
            EntityId = entityId,
            Kind = kind,
            Path = path,
            OriginalFileName = SafeDisplayName(originalFileName, check.Value),
            ContentType = UploadRules.ContentType(check.Value),
            Size = content.Length,
            IsPrivate = true,
            UploadedAt = _clock.UtcNow,
        };
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(attachment);
    }

    internal async Task<IReadOnlyList<AttachmentDto>> ListAsync(string entityType, long entityId)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.Attachments.AsNoTracking()
            .Where(a => a.EntityType == entityType && a.EntityId == entityId)
            .OrderBy(a => a.Kind).ThenBy(a => a.UploadedAt)
            .Select(a => new AttachmentDto(a.Id, a.Kind, a.OriginalFileName, a.ContentType, a.Size, a.UploadedAt))
            .ToListAsync();
    }

    /// <summary>Soft deletes an attachment of the given owner (the file stays on disk, D8).</summary>
    internal async Task<Result> SoftDeleteAsync(string entityType, long entityId, long attachmentId)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var attachment = await db.Attachments
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.EntityType == entityType && a.EntityId == entityId);
        if (attachment is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Soft deletes all attachments of an owner, inside the caller's context (D8: child rows too).</summary>
    internal static async Task SoftDeleteAllAsync(AppDbContext db, string entityType, long entityId)
    {
        var attachments = await db.Attachments.Where(a => a.EntityType == entityType && a.EntityId == entityId).ToListAsync();
        db.Attachments.RemoveRange(attachments);
    }

    private async Task<bool> CanOpenAsync(AppDbContext db, Attachment? attachment, CancellationToken cancellationToken)
    {
        if (AppRoles.Staff.Any(_currentUser.IsInRole))
        {
            return true;
        }

        // A renter may open only the documents of their own customer record (D14, D48).
        if (attachment is null
            || !_currentUser.IsInRole(AppRoles.Customer)
            || _currentUser.UserId is not int userId
            || attachment.EntityType != AttachmentEntityTypes.Customer)
        {
            return false;
        }

        var ownCustomerId = await db.Customers
            .Where(c => c.ApplicationUserId == userId)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return ownCustomerId is not null && attachment.EntityId == ownCustomerId;
    }

    private static AttachmentDto ToDto(Attachment a) =>
        new(a.Id, a.Kind, a.OriginalFileName, a.ContentType, a.Size, a.UploadedAt);

    /// <summary>Display name only: strips any path and forces the detected extension.</summary>
    internal static string SafeDisplayName(string? originalFileName, FileKind kind)
    {
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(originalFileName ?? string.Empty)).Trim();
        if (name.Length == 0)
        {
            name = "file";
        }

        if (name.Length > 200)
        {
            name = name[..200];
        }

        return name + UploadRules.Extension(kind);
    }
}
