namespace CarRental.Core.Common;

/// <summary>
/// An expected failure (D36). <see cref="Code"/> is a stable key that the UI localizes
/// (resource key <c>Error.{Code}</c>); <see cref="Field"/> optionally names the input it belongs to.
/// </summary>
public sealed record Error(string Code, string? Field = null);

/// <summary>Outcome of an operation that can fail in an expected way (D36). Exceptions are for real errors.</summary>
public class Result
{
    private static readonly Result SuccessInstance = new([]);

    protected Result(IReadOnlyList<Error> errors)
    {
        Errors = errors;
    }

    public IReadOnlyList<Error> Errors { get; }

    public bool IsSuccess => Errors.Count == 0;

    public bool IsFailure => !IsSuccess;

    public static Result Success() => SuccessInstance;

    public static Result Failure(string code, string? field = null) => new([new Error(code, field)]);

    public static Result Failure(IEnumerable<Error> errors)
    {
        var list = errors.ToList();
        if (list.Count == 0)
        {
            throw new ArgumentException("A failure needs at least one error.", nameof(errors));
        }

        return new Result(list);
    }

    public static Result<T> Success<T>(T value) => Result<T>.Success(value);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base([])
    {
        _value = value;
    }

    private Result(IReadOnlyList<Error> errors)
        : base(errors)
    {
    }

    /// <summary>The value; throws when the result is a failure.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(string code, string? field = null) => new([new Error(code, field)]);

    public static new Result<T> Failure(IEnumerable<Error> errors)
    {
        var list = errors.ToList();
        if (list.Count == 0)
        {
            throw new ArgumentException("A failure needs at least one error.", nameof(errors));
        }

        return new Result<T>(list);
    }

    public static Result<T> FromFailure(Result failed)
    {
        if (failed.IsSuccess)
        {
            throw new ArgumentException("The result is not a failure.", nameof(failed));
        }

        return new Result<T>(failed.Errors);
    }

    public static implicit operator Result<T>(T value) => Success(value);
}
