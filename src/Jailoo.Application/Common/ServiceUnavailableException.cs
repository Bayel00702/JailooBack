namespace Jailoo.Application.Common;

/// <summary>Внешний сервис не настроен или недоступен (ответ 503).</summary>
public class ServiceUnavailableException(string code) : AppException(code, 503);
