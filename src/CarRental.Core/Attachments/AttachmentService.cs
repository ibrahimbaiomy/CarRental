using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Attachments;

/// <summary>Private file ready to stream.</summary>
public sealed record AttachmentFileDto(Stream Content, string ContentType, string FileName);

/// <summary>
/// Private attachments (D12, D17). Upload validation and the access rule live here; the web host only
/// streams the file after a valid token. Access in Session 2: staff only. Session 3 adds customers' own
/// documents.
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

    /// <summary>Validates and stores a private document for an owner. Staff only.</summary>
    /// <param name="content">Seekable stream with the whole upload.</param>
    public async Task<Result<long>> UploadPrivateAsync(
        string entityType,
        long entityId,
        string originalFileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        if (!IsStaff())
        {
            return Result<long>.Failure(CommonErrors.Forbidden);
        }

        var header = await UploadRules.ReadHeaderAsync(content, cancellationToken);
        var check = UploadRules.Validate(UploadKind.Document, content.Length, header, _options);
        if (check.IsFailure)
        {
            return Result<long>.FromFailure(check);
        }

        var path = await _storage.SaveAsync(StorageArea.Private, content, UploadRules.Extension(check.Value), cancellationToken);

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var attachment = new Attachment
        {
            EntityType = entityType,
            EntityId = entityId,
            Path = path,
            OriginalFileName = SafeDisplayName(originalFileName, check.Value),
            ContentType = UploadRules.ContentType(check.Value),
            Size = content.Length,
            IsPrivate = true,
            UploadedAt = _clock.UtcNow,
        };
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync(cancellationToken);
        return attachment.Id;
    }

    /// <summary>Opens a private attachment after the access check (called with the id from a valid token).</summary>
    public async Task<Result<AttachmentFileDto>> OpenPrivateAsync(long attachmentId, CancellationToken cancellationToken = default)
    {
        if (!IsStaff())
        {
            return Result<AttachmentFileDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var attachment = await db.Attachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.IsPrivate, cancellationToken);
        if (attachment is null || !StoragePaths.IsSafeRelative(attachment.Path))
        {
            return Result<AttachmentFileDto>.Failure(CommonErrors.NotFound);
        }

        var stream = await _storage.OpenReadAsync(StorageArea.Private, attachment.Path, cancellationToken);
        return stream is null
            ? Result<AttachmentFileDto>.Failure(CommonErrors.NotFound)
            : new AttachmentFileDto(stream, attachment.ContentType, attachment.OriginalFileName);
    }

    private bool IsStaff() => AppRoles.Staff.Any(_currentUser.IsInRole);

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
