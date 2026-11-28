using CarRental.Core.Common;

namespace CarRental.Core.Attachments;

public enum FileKind
{
    Jpeg,
    Png,
    Webp,
    Pdf,
}

public enum UploadKind
{
    /// <summary>Car gallery image (jpg/png/webp, D17).</summary>
    CarImage,

    /// <summary>Company logo (jpg/png/webp).</summary>
    Logo,

    /// <summary>Private document: license, ID, maintenance files (jpg/png/webp/pdf).</summary>
    Document,

    /// <summary>Private handover photo (jpg/png/webp), stored as uploaded as evidence (D56).</summary>
    HandoverPhoto,

    /// <summary>Private incident file (D59): a photo with the handover photo limit, or a PDF with the document limit.</summary>
    IncidentFile,
}

/// <summary>Upload limits (configuration section <c>Uploads</c>, D17).</summary>
public sealed class UploadOptions
{
    public const string SectionName = "Uploads";

    public long ImageMaxBytes { get; set; } = 5 * 1024 * 1024;

    public long DocumentMaxBytes { get; set; } = 10 * 1024 * 1024;

    public int MaxImagesPerCar { get; set; } = 12;

    public long HandoverPhotoMaxBytes { get; set; } = 8 * 1024 * 1024;

    public int MaxPhotosPerHandover { get; set; } = 12;

    public int MaxFilesPerIncident { get; set; } = 12;
}

public static class UploadErrors
{
    public const string Empty = "Upload.Empty";
    public const string TooLarge = "Upload.TooLarge";
    public const string TypeNotAllowed = "Upload.TypeNotAllowed";
    public const string TooManyImages = "Upload.TooManyImages";
    public const string InvalidImage = "Upload.InvalidImage";
}

/// <summary>Upload checks (D17): the type comes from the file signature, never the name or content-type header.</summary>
public static class UploadRules
{
    /// <summary>Bytes needed to recognize every allowed type.</summary>
    public const int HeaderLength = 16;

    public static FileKind? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return FileKind.Jpeg;
        }

        if (header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return FileKind.Png;
        }

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return FileKind.Webp;
        }

        if (header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8))
        {
            return FileKind.Pdf;
        }

        return null;
    }

    /// <returns>The detected kind when the upload is allowed for <paramref name="uploadKind"/>.</returns>
    public static Result<FileKind> Validate(UploadKind uploadKind, long length, ReadOnlySpan<byte> header, UploadOptions options)
    {
        if (length <= 0)
        {
            return Result<FileKind>.Failure(UploadErrors.Empty);
        }

        var kind = Detect(header);
        var maxBytes = uploadKind switch
        {
            UploadKind.Document => options.DocumentMaxBytes,
            UploadKind.HandoverPhoto => options.HandoverPhotoMaxBytes,
            UploadKind.IncidentFile => kind is FileKind.Jpeg or FileKind.Png or FileKind.Webp
                ? options.HandoverPhotoMaxBytes
                : options.DocumentMaxBytes,
            _ => options.ImageMaxBytes,
        };
        if (length > maxBytes)
        {
            return Result<FileKind>.Failure(UploadErrors.TooLarge);
        }

        var allowed = kind switch
        {
            FileKind.Jpeg or FileKind.Png or FileKind.Webp => true,
            FileKind.Pdf => uploadKind is UploadKind.Document or UploadKind.IncidentFile,
            _ => false,
        };

        return allowed ? kind!.Value : Result<FileKind>.Failure(UploadErrors.TypeNotAllowed);
    }

    public static string ContentType(FileKind kind) => kind switch
    {
        FileKind.Jpeg => "image/jpeg",
        FileKind.Png => "image/png",
        FileKind.Webp => "image/webp",
        FileKind.Pdf => "application/pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string Extension(FileKind kind) => kind switch
    {
        FileKind.Jpeg => ".jpg",
        FileKind.Png => ".png",
        FileKind.Webp => ".webp",
        FileKind.Pdf => ".pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Reads the first <see cref="HeaderLength"/> bytes, then rewinds (the stream must be seekable).</summary>
    public static async Task<byte[]> ReadHeaderAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var buffer = new byte[HeaderLength];
        var read = await stream.ReadAtLeastAsync(buffer, HeaderLength, throwOnEndOfStream: false, cancellationToken);
        stream.Position = 0;
        return buffer[..read];
    }
}
