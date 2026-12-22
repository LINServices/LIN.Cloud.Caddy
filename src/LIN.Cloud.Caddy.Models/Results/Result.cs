using System.Diagnostics.CodeAnalysis;

namespace LIN.Cloud.Caddy.Models.Results;

/// <summary>
/// Resultado de una operación cuyos errores son esperados (validación, reglas de negocio, rechazo de Caddy).
/// </summary>
/// <typeparam name="T">Tipo del valor cuando la operación termina bien.</typeparam>
public class Result<T>
{
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess { get; }

    public T? Value { get; }

    public string? Error { get; }

    private Result(bool isSuccess, T? value, string? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    public static Result<T> Success(T value)
    {
        return new Result<T>(true, value, null);
    }

    public static Result<T> Failure(string error)
    {
        return new Result<T>(false, default, error);
    }
}
