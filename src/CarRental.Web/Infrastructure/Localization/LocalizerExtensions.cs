using CarRental.Core.Common;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Localization;

public static class LocalizerExtensions
{
    /// <summary>
    /// Localized text for a service error: resource <c>Error.{Code}</c>, else a generic message. A text with
    /// <c>{0}</c> gets the error's field (for example the placeholder a template error is about).
    /// </summary>
    public static string ErrorText(this IStringLocalizer localizer, Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var text = localizer[$"Error.{error.Code}"];
        if (text.ResourceNotFound)
        {
            return localizer["Error.Unknown"];
        }

        return text.Value.Contains("{0}", StringComparison.Ordinal) && error.Field is not null
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, text.Value, error.Field)
            : text.Value;
    }
}
