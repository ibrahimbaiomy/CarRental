using CarRental.Core.Common;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Localization;

public static class LocalizerExtensions
{
    /// <summary>Localized text for a service error: resource <c>Error.{Code}</c>, else a generic message.</summary>
    public static string ErrorText(this IStringLocalizer localizer, Error error)
    {
        var text = localizer[$"Error.{error.Code}"];
        return text.ResourceNotFound ? localizer["Error.Unknown"] : text.Value;
    }
}
