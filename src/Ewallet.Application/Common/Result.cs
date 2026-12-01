using System;
using System.Runtime.CompilerServices;

namespace Ewallet.Application.Common;

public enum ErrorType
{
  Validation, NotFound, Conflict, Unauthorized
}

public sealed record AppError(string Code, string Message, ErrorType Type);
public class Result 
{
  public bool IsSuccess {get;}
  public AppError? Error {get;}
  protected Result(bool isSuccess, AppError? error)
  {
    IsSuccess = isSuccess;
    Error = error;
  }

  public static Result Ok() => new(true, null);
  public static Result Fail(string code, string message, ErrorType type = ErrorType.Validation) => 
    new (false, new AppError(code, message, type));
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    private Result(bool isSuccess, T? value, AppError? error) : base(isSuccess, error)
    {
        Value = value;
    }

    public static Result<T> Ok(T value) => new(true, value, null);
    public new static Result<T> Fail(string code, string message, ErrorType type = ErrorType.Validation)
        => new(false, default, new AppError(code, message, type));
}
