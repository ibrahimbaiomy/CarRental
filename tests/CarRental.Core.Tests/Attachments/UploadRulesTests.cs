using CarRental.Core.Attachments;

namespace CarRental.Core.Tests.Attachments;

public class UploadRulesTests
{
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1];
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];
    public static readonly byte[] Webp = "RIFF\u0024\0\0\0WEBPVP8 "u8.ToArray();
    public static readonly byte[] Pdf = "%PDF-1.7\n%\u00e2\u00e3\n"u8.ToArray();
    public static readonly byte[] Exe = "MZ\u0090\0\u0003\0\0\0\u0004\0\0\0\u00ff\u00ff\0\0"u8.ToArray();

    private static readonly UploadOptions Options = new();

    [Fact]
    public void Detects_types_from_the_signature()
    {
        Assert.Equal(FileKind.Jpeg, UploadRules.Detect(Jpeg));
        Assert.Equal(FileKind.Png, UploadRules.Detect(Png));
        Assert.Equal(FileKind.Webp, UploadRules.Detect(Webp));
        Assert.Equal(FileKind.Pdf, UploadRules.Detect(Pdf));
        Assert.Null(UploadRules.Detect(Exe));
        Assert.Null(UploadRules.Detect([]));
    }

    [Theory]
    [InlineData(UploadKind.CarImage, "pdf", false)]
    [InlineData(UploadKind.Logo, "pdf", false)]
    [InlineData(UploadKind.Document, "pdf", true)]
    [InlineData(UploadKind.CarImage, "webp", true)]
    [InlineData(UploadKind.Document, "png", true)]
    [InlineData(UploadKind.Document, "exe", false)]
    public void Allowed_types_depend_on_the_upload_kind(UploadKind kind, string type, bool allowed)
    {
        var header = type switch { "pdf" => Pdf, "webp" => Webp, "png" => Png, _ => Exe };

        var result = UploadRules.Validate(kind, 1000, header, Options);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(UploadErrors.TypeNotAllowed, result.Errors.Single().Code);
        }
    }

    [Theory]
    [InlineData(UploadKind.CarImage, 5 * 1024 * 1024, true)]
    [InlineData(UploadKind.CarImage, 5 * 1024 * 1024 + 1, false)]
    [InlineData(UploadKind.Document, 10 * 1024 * 1024, true)]
    [InlineData(UploadKind.Document, 10 * 1024 * 1024 + 1, false)]
    public void Size_limits_follow_the_kind(UploadKind kind, long length, bool allowed)
    {
        var result = UploadRules.Validate(kind, length, Png, Options);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(UploadErrors.TooLarge, result.Errors.Single().Code);
        }
    }

    [Theory]
    [InlineData("png", 8 * 1024 * 1024, null)]
    [InlineData("png", 8 * 1024 * 1024 + 1, UploadErrors.TooLarge)]
    [InlineData("pdf", 10 * 1024 * 1024, null)]
    [InlineData("pdf", 10 * 1024 * 1024 + 1, UploadErrors.TooLarge)]
    [InlineData("exe", 1000, UploadErrors.TypeNotAllowed)]
    public void Incident_files_are_photos_with_the_handover_limit_or_pdf_with_the_document_limit(string type, long length, string? error)
    {
        var header = type switch { "pdf" => Pdf, "png" => Png, _ => Exe };

        var result = UploadRules.Validate(UploadKind.IncidentFile, length, header, Options);

        Assert.Equal(error, result.IsSuccess ? null : result.Errors.Single().Code);
    }

    [Fact]
    public void Empty_file_is_rejected()
    {
        Assert.Equal(UploadErrors.Empty, UploadRules.Validate(UploadKind.Document, 0, Png, Options).Errors.Single().Code);
    }

    [Theory]
    [InlineData("2026/11/abc123.webp", true)]
    [InlineData("abc.pdf", true)]
    [InlineData("../secret.txt", false)]
    [InlineData("2026/../../x.pdf", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("C:/windows/x.pdf", false)]
    [InlineData("2026\\11\\x.pdf", false)]
    [InlineData("2026//x.pdf", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Storage_paths_reject_traversal(string? path, bool safe)
    {
        Assert.Equal(safe, StoragePaths.IsSafeRelative(path));
    }

    [Theory]
    [InlineData("license scan.PNG", FileKind.Pdf, "license scan.pdf")]
    [InlineData("..\\..\\evil.exe", FileKind.Jpeg, "evil.jpg")]
    [InlineData("C:\\Users\\me\\id.jpg", FileKind.Jpeg, "id.jpg")]
    [InlineData("", FileKind.Png, "file.png")]
    public void Display_name_drops_paths_and_forces_the_detected_extension(string input, FileKind kind, string expected)
    {
        Assert.Equal(expected, AttachmentService.SafeDisplayName(input, kind));
    }
}
