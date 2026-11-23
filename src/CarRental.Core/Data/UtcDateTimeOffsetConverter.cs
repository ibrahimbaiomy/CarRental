using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CarRental.Core.Data;

/// <summary>Every DateTimeOffset column holds UTC with offset 0 (D52), whatever offset the caller passed.</summary>
public sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTimeOffset>
{
    public UtcDateTimeOffsetConverter()
        : base(v => v.ToUniversalTime(), v => v.ToUniversalTime())
    {
    }
}
