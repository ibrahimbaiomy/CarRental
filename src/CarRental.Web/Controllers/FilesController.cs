using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Web.Infrastructure.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.Web.Controllers;

/// <summary>
/// Serves private files (D5, D17): a valid short-lived token (D48) and the access check in
/// <see cref="AttachmentService"/> are both required.
/// </summary>
[ApiController]
[Authorize]
[Route("files")]
public sealed class FilesController : ControllerBase
{
    private readonly FileTokenService _tokens;
    private readonly AttachmentService _attachments;

    public FilesController(FileTokenService tokens, AttachmentService attachments)
    {
        _tokens = tokens;
        _attachments = attachments;
    }

    [HttpGet("{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(string token, CancellationToken cancellationToken)
    {
        var attachmentId = _tokens.TryRead(token);
        if (attachmentId is null)
        {
            return NotFound();
        }

        var result = await _attachments.OpenPrivateAsync(attachmentId.Value, cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == CommonErrors.Forbidden ? Forbid() : NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        var file = result.Value;
        return File(file.Content, file.ContentType, file.FileName, enableRangeProcessing: true);
    }
}
