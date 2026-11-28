using CarRental.Core.Common;
using CarRental.Core.Common.Validation;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Data.Seed;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

public static class NotificationTemplateErrors
{
    public const string SubjectRequired = "Templates.SubjectRequired";
    public const string SubjectOneLine = "Templates.SubjectOneLine";
    public const string SubjectTooLong = "Templates.SubjectTooLong";
    public const string BodyTooLong = "Templates.BodyTooLong";
    public const string BodyRequired = "Templates.BodyRequired";
    public const string UnknownPlaceholder = "Templates.UnknownPlaceholder";
    public const string LinkNotInSubject = "Templates.LinkNotInSubject";
    public const string RequiredPlaceholderMissing = "Templates.RequiredPlaceholderMissing";
}

/// <summary>One row of the template list: a key with its two languages.</summary>
public sealed record NotificationTemplateListDto(
    string Key,
    TemplateAudience Audience,
    string SubjectAr,
    string SubjectEn,
    bool EditedAr,
    bool EditedEn);

/// <summary>Editor form for one key and language. Subject and body are plain text with placeholders (D57).</summary>
public sealed class NotificationTemplateEditDto
{
    public string Key { get; set; } = string.Empty;

    public string Language { get; set; } = Languages.Arabic;

    [RequiredField]
    [TextLength(NotificationTemplateService.MaxSubjectLength)]
    public string Subject { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(NotificationTemplateService.MaxBodyLength)]
    public string Body { get; set; } = string.Empty;

    public IReadOnlyList<string> Placeholders { get; set; } = [];

    public IReadOnlyList<string> Required { get; set; } = [];

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Preview of an email with the sample values, inside the layout.</summary>
public sealed record NotificationPreviewDto(string Subject, string Html);

/// <summary>
/// Template editor (D57; Instructions §5: Admin only, checked in every method). Admins edit the subject and
/// a plain-text body per key and language; placeholders are checked against the key's catalog entry, and
/// the required ones (the account link) must stay. A save affects only emails written after it: rows already
/// in the outbox are rendered.
/// </summary>
public class NotificationTemplateService
{
    public const int MaxSubjectLength = 200;
    public const int MaxBodyLength = 4000;

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IAccountLinkBuilder _links;

    public NotificationTemplateService(IDbContextFactory<AppDbContext> contextFactory, ICurrentUser currentUser, IAccountLinkBuilder links)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _links = links;
    }

    private bool IsAdmin => _currentUser.IsInRole(AppRoles.Admin);

    /// <summary>Every key of the catalog, in key order, with whether each language differs from its default.</summary>
    public async Task<Result<IReadOnlyList<NotificationTemplateListDto>>> ListAsync()
    {
        if (!IsAdmin)
        {
            return Result<IReadOnlyList<NotificationTemplateListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var rows = await db.NotificationTemplates.AsNoTracking().ToListAsync();

        var list = NotificationTemplateKeys.All
            .Select(NotificationTemplateCatalog.Find)
            .OfType<NotificationTemplateInfo>()
            .Select(info =>
            {
                var ar = rows.SingleOrDefault(r => r.Key == info.Key && r.Language == Languages.Arabic);
                var en = rows.SingleOrDefault(r => r.Key == info.Key && r.Language == Languages.English);
                return new NotificationTemplateListDto(info.Key, info.Audience,
                    ar?.Subject ?? string.Empty, en?.Subject ?? string.Empty, IsEdited(ar), IsEdited(en));
            })
            .ToList();

        return list;
    }

    public async Task<Result<NotificationTemplateEditDto>> GetAsync(string key, string language)
    {
        if (!IsAdmin)
        {
            return Result<NotificationTemplateEditDto>.Failure(CommonErrors.Forbidden);
        }

        var info = NotificationTemplateCatalog.Find(key);
        if (info is null || !Languages.IsSupported(language))
        {
            return Result<NotificationTemplateEditDto>.Failure(CommonErrors.NotFound);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var row = await db.NotificationTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Key == key && t.Language == language);
        if (row is null)
        {
            return Result<NotificationTemplateEditDto>.Failure(CommonErrors.NotFound);
        }

        return new NotificationTemplateEditDto
        {
            Key = key,
            Language = language,
            Subject = row.Subject,
            Body = row.Body,
            Placeholders = info.Placeholders,
            Required = info.Required,
            RowVersion = row.RowVersion,
        };
    }

    /// <summary>The shipped default text (for "Restore default"; the form saves it like any edit).</summary>
    public Result<(string Subject, string Body)> GetDefault(string key, string language)
    {
        if (!IsAdmin)
        {
            return Result<(string, string)>.Failure(CommonErrors.Forbidden);
        }

        var template = NotificationTemplateSeeder.DefaultFor(key, language);
        return template is null
            ? Result<(string, string)>.Failure(CommonErrors.NotFound)
            : (template.Subject, template.Body);
    }

    /// <summary>Renders the form's text with sample values in the current company layout; nothing is saved.</summary>
    public async Task<Result<NotificationPreviewDto>> PreviewAsync(string key, string language, string subject, string body)
    {
        if (!IsAdmin)
        {
            return Result<NotificationPreviewDto>.Failure(CommonErrors.Forbidden);
        }

        var info = NotificationTemplateCatalog.Find(key);
        if (info is null || !Languages.IsSupported(language))
        {
            return Result<NotificationPreviewDto>.Failure(CommonErrors.NotFound);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var branding = await EmailBrandingDto.LoadAsync(db, _links, language);
        var values = NotificationTemplateCatalog.SampleValues(language);
        return new NotificationPreviewDto(
            EmailRenderer.RenderSubject(subject ?? string.Empty, values),
            EmailRenderer.RenderEmail(body ?? string.Empty, values, branding, language, info.LinkLabel(language)));
    }

    public async Task<Result> SaveAsync(NotificationTemplateEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!IsAdmin)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        var info = NotificationTemplateCatalog.Find(dto.Key);
        if (info is null || !Languages.IsSupported(dto.Language))
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        var subject = (dto.Subject ?? string.Empty).Trim();
        var body = NormalizeBody(dto.Body);
        var errors = Validate(info, subject, body);
        if (errors.Count > 0)
        {
            return Result.Failure(errors);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var row = await db.NotificationTemplates.SingleOrDefaultAsync(t => t.Key == dto.Key && t.Language == dto.Language);
        if (row is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        db.Entry(row).Property(t => t.RowVersion).OriginalValue = dto.RowVersion;
        row.Subject = subject;
        row.Body = body;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }

    /// <summary>Rules of D57: one-line subject, non-empty body, only the key's placeholders, required ones in the body.</summary>
    public static IReadOnlyList<Error> Validate(NotificationTemplateInfo info, string subject, string body)
    {
        ArgumentNullException.ThrowIfNull(info);
        var errors = new List<Error>();
        if (string.IsNullOrWhiteSpace(subject))
        {
            errors.Add(new Error(NotificationTemplateErrors.SubjectRequired, nameof(NotificationTemplateEditDto.Subject)));
        }
        else if (subject.Contains('\n') || subject.Contains('\r'))
        {
            errors.Add(new Error(NotificationTemplateErrors.SubjectOneLine, nameof(NotificationTemplateEditDto.Subject)));
        }
        else if (subject.Length > MaxSubjectLength)
        {
            errors.Add(new Error(NotificationTemplateErrors.SubjectTooLong, nameof(NotificationTemplateEditDto.Subject)));
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            errors.Add(new Error(NotificationTemplateErrors.BodyRequired, nameof(NotificationTemplateEditDto.Body)));
        }
        else if (body.Length > MaxBodyLength)
        {
            errors.Add(new Error(NotificationTemplateErrors.BodyTooLong, nameof(NotificationTemplateEditDto.Body)));
        }

        var subjectPlaceholders = EmailRenderer.PlaceholdersIn(subject);
        var bodyPlaceholders = EmailRenderer.PlaceholdersIn(body);
        if (subjectPlaceholders.Contains(EmailRenderer.LinkPlaceholder))
        {
            errors.Add(new Error(NotificationTemplateErrors.LinkNotInSubject, nameof(NotificationTemplateEditDto.Subject)));
        }

        foreach (var unknown in subjectPlaceholders.Concat(bodyPlaceholders).Distinct().Where(p => !info.Placeholders.Contains(p)))
        {
            errors.Add(new Error(NotificationTemplateErrors.UnknownPlaceholder, unknown));
        }

        foreach (var missing in info.Required.Where(r => !bodyPlaceholders.Contains(r)))
        {
            errors.Add(new Error(NotificationTemplateErrors.RequiredPlaceholderMissing, missing));
        }

        return errors;
    }

    private static string NormalizeBody(string? body) =>
        string.Join('\n', (body ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();

    private static bool IsEdited(NotificationTemplate? row)
    {
        if (row is null)
        {
            return false;
        }

        var template = NotificationTemplateSeeder.DefaultFor(row.Key, row.Language);
        return template is null || template.Subject != row.Subject || NormalizeBody(template.Body) != NormalizeBody(row.Body);
    }
}
