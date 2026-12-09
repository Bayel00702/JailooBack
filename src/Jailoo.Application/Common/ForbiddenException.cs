namespace Jailoo.Application.Common;

/// <summary>403: пользователь вошёл, но действие ему недоступно (например, партнёр заблокирован).</summary>
public class ForbiddenException(string code = "forbidden") : AppException(code, 403);
