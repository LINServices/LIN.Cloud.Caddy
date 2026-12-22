using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace LIN.Cloud.Caddy.Extensions.Extensions;

public static class ExceptionExtensions
{
    // InvalidOperationException incluye el agotamiento del pool de conexiones de SqlClient.
    public static bool IsDatabaseFailure(this Exception exception)
    {
        return exception is DbException or DbUpdateException or InvalidOperationException or TimeoutException or OperationCanceledException;
    }

    // HttpClient señala el tiempo de espera agotado con OperationCanceledException.
    public static bool IsCaddyFailure(this Exception exception)
    {
        return exception is HttpRequestException or JsonException or InvalidOperationException or IOException or OperationCanceledException or UriFormatException or NotSupportedException;
    }
}
