using System.ComponentModel.DataAnnotations;

namespace CarRental.Core.Common.Validation;

/// <summary>
/// Localized DataAnnotations messages for Dtos (D35). The text lives in the web resx files (D21):
/// the web host plugs its <c>IStringLocalizer</c> in with <see cref="UseLocalizer"/> at startup.
/// Without a localizer (tests) the resource key itself is returned. Formats use {0} for the field,
/// {1}/{2} for attribute arguments.
/// </summary>
public static class ValidationMessages
{
    private static Func<string, string?>? _localize;

    public static void UseLocalizer(Func<string, string?> localize) => _localize = localize;

    public static string Required => Get("Validation_Required");

    public static string MaxLength => Get("Validation_MaxLength");

    public static string LengthRange => Get("Validation_LengthRange");

    public static string Email => Get("Validation_Email");

    public static string Phone => Get("Validation_Phone");

    public static string PasswordMismatch => Get("Validation_PasswordMismatch");

    public static string Range => Get("Validation_Range");

    private static string Get(string key) => _localize?.Invoke(key) ?? key;
}

/// <summary>[Required] with a localized message.</summary>
public sealed class RequiredFieldAttribute : RequiredAttribute
{
    public RequiredFieldAttribute()
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.Required);
    }
}

/// <summary>[StringLength] with a localized message.</summary>
public sealed class TextLengthAttribute : StringLengthAttribute
{
    public TextLengthAttribute(int maximumLength)
        : base(maximumLength)
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.MaxLength);
    }

    public new int MinimumLength
    {
        get => base.MinimumLength;
        set
        {
            base.MinimumLength = value;
            ErrorMessageResourceName = value > 0 ? nameof(ValidationMessages.LengthRange) : nameof(ValidationMessages.MaxLength);
        }
    }
}

/// <summary>[EmailAddress] with a localized message.</summary>
public sealed class EmailFieldAttribute : DataTypeAttribute
{
    private static readonly EmailAddressAttribute Inner = new();

    public EmailFieldAttribute()
        : base(DataType.EmailAddress)
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.Email);
    }

    public override bool IsValid(object? value) => Inner.IsValid(value);
}

/// <summary>Phone shape check (digits, optional leading +, spaces or dashes; 7 to 20 characters).</summary>
public sealed class PhoneFieldAttribute : RegularExpressionAttribute
{
    public PhoneFieldAttribute()
        : base(@"^\+?[0-9][0-9 \-]{5,18}[0-9]$")
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.Phone);
    }
}

/// <summary>[Compare] for password confirmation with a localized message.</summary>
public sealed class MatchesAttribute : CompareAttribute
{
    public MatchesAttribute(string otherProperty)
        : base(otherProperty)
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.PasswordMismatch);
    }
}

/// <summary>[Range] with a localized message ({1} = minimum, {2} = maximum).</summary>
public sealed class RangeFieldAttribute : RangeAttribute
{
    public RangeFieldAttribute(int minimum, int maximum)
        : base(minimum, maximum)
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.Range);
    }

    public RangeFieldAttribute(double minimum, double maximum)
        : base(minimum, maximum)
    {
        ErrorMessageResourceType = typeof(ValidationMessages);
        ErrorMessageResourceName = nameof(ValidationMessages.Range);
    }
}
