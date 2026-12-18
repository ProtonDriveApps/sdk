using System.Diagnostics.CodeAnalysis;

namespace Proton.Sdk;

/// <summary>
/// The result of an operation on an item identified by a UID: a <see cref="Result{T, TError}"/> together with the UID of the item.
/// A default instance is in an invalid state, like a default <see cref="Result{T, TError}"/>.
/// </summary>
/// <typeparam name="TUid">The type of the UID of the item.</typeparam>
/// <typeparam name="T">The type of the value of a success.</typeparam>
/// <typeparam name="TError">The type of the error of a failure.</typeparam>
public readonly struct IdentifiedResult<TUid, T, TError>(TUid uid, Result<T, TError> result)
{
    private readonly Result<T, TError> _result = result;

    public TUid Uid { get; } = uid;

    public bool IsSuccess => _result.IsSuccess;
    public bool IsFailure => _result.IsFailure;

    public static implicit operator Result<T, TError>(IdentifiedResult<TUid, T, TError> result) => result._result;

    public static implicit operator IdentifiedResult<TUid, TError>(IdentifiedResult<TUid, T, TError> result) => new(result.Uid, result._result);

    public static IdentifiedResult<TUid, T, TError> Success(TUid uid, T value)
    {
        return new IdentifiedResult<TUid, T, TError>(uid, value);
    }

    public static IdentifiedResult<TUid, T, TError> Failure(TUid uid, TError error)
    {
        return new IdentifiedResult<TUid, T, TError>(uid, error);
    }

    public bool TryGetValueElseError([NotNullWhen(true)] out T? value, [NotNullWhen(false)] out TError? error)
    {
        return _result.TryGetValueElseError(out value, out error);
    }
}
