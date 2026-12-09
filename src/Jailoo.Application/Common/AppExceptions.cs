namespace Jailoo.Application.Common;

/// <summary>Ошибка бизнес-логики. Code -> текст на ru/ky через Messages; API превращает в ProblemDetails.</summary>
public abstract class AppException(string code, int status, string? field = null) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public string? Field { get; } = field;
}

public class NotFoundException(string code = "not_found") : AppException(code, 404);
public class ValidationException(string code, string? field = null) : AppException(code, 400, field);
public class UnauthorizedException(string code = "unauthorized") : AppException(code, 401);
public class ConflictException(string code) : AppException(code, 409);
public class TooManyRequestsException(string code) : AppException(code, 429);
