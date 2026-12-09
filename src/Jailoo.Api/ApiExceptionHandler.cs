using Jailoo.Application.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api;

/// <summary>Единый формат ошибок: ProblemDetails с текстом на языке запроса, code и field.</summary>
public class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception exception, CancellationToken ct)
    {
        if (exception is not AppException app) return false;

        var problem = new ProblemDetails
        {
            Status = app.Status,
            Title = Messages.Get(app.Code, Lang.From(ctx.Request)),
        };
        problem.Extensions["code"] = app.Code;
        if (app.Field is not null) problem.Extensions["field"] = app.Field;

        ctx.Response.StatusCode = app.Status;
        await ctx.Response.WriteAsJsonAsync(problem, ct);
        return true;
    }
}
