using ECommerce.Application.Common;
using ECommerce.Payments;

namespace ECommerce.Api.Middleware;

/// <summary>Turns every error into a short JSON message. Technical details go only to the log.</summary>
public class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log)
{
    public async Task InvokeAsync(HttpContext http)
    {
        try
        {
            await next(http);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // The browser closed the page. Nobody is waiting for an answer.
        }
        catch (Exception ex) when (!http.Response.HasStarted)
        {
            var (status, message) = ex switch
            {
                RuleException or PaymentException => (400, ex.Message),
                NotFoundException => (404, ex.Message),
                BadHttpRequestException => (400, "The request is not correct."),
                _ => (500, "Something went wrong. Please try again.")
            };
            if (status == 500) log.LogError(ex, "Unexpected error on {Path}", http.Request.Path);
            http.Response.StatusCode = status;
            await http.Response.WriteAsJsonAsync(new { message });
        }
    }
}
