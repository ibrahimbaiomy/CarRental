namespace CarRental.Core.Common;

/// <summary>Error codes shared by all features (localized as <c>Error.{Code}</c>).</summary>
public static class CommonErrors
{
    public const string Forbidden = "Common.Forbidden";
    public const string NotFound = "Common.NotFound";
    public const string ConcurrencyConflict = "Common.ConcurrencyConflict";
}
