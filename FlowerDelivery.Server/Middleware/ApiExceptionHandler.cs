using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace FlowerDelivery.Server.Middleware;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            PostgresException { SqlState: "23505" or "23503" or "23514" } =>
                (409, "Нарушено ограничение базы данных", "Операция конфликтует с ограничениями данных."),
            NpgsqlException or TimeoutException => (503, "База данных недоступна", "Не удалось выполнить запрос к PostgreSQL."),
            _ => (500, "Внутренняя ошибка сервера", "Не удалось выполнить запрос.")
        };

        logger.LogError(exception, "Ошибка API: {Title}", title);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        }, cancellationToken);
        return true;
    }
}
