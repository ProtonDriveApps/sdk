using System.Diagnostics.CodeAnalysis;

namespace Proton.Sdk;

/// <summary>
/// The result of an operation without a value on an item identified by a UID: a <see cref="Result{TError}"/> together with the UID of the item.
/// A default instance is in an invalid state, like a default <see cref="Result{TError}"/>.
/// </summary>
/// <typeparam name="TUid">The type of the UID of the item.</typeparam>
/// <typeparam name="TError">The type of the error of a failure.</typeparam>
public readonly struct IdentifiedResult<TUid, TError>(TUid uid, Result<TError> result)
{
    private readonly Result<TError> _result = result;

    public TUid Uid { get; } = uid;

    public bool IsSuccess => _result.IsSuccess;
    public bool IsFailure => _result.IsFailure;

    public static implicit operator Result<TError>(IdentifiedResult<TUid, TError> result) => result._result;

    public static IdentifiedResult<TUid, TError> Success(TUid uid)
    {
        return new IdentifiedResult<TUid, TError>(uid, Result<TError>.Success);
    }

    public static IdentifiedResult<TUid, TError> Failure(TUid uid, TError error)
    {
        return new IdentifiedResult<TUid, TError>(uid, error);
    }

    public bool TryGetError([MaybeNullWhen(false)] out TError error)
    {
        return _result.TryGetError(out error);
    }
}
