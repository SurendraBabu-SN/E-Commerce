using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using ECommerce.Application.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ECommerce.Application.Cqrs;

/// <summary>
/// Finds the right handler and runs it inside the middleware steps:
///   Controller -> Logging -> Validation -> Handler -> Database
/// This is written by hand because new MediatR versions need a paid licence for many companies.
/// </summary>
public class Dispatcher(IServiceProvider services) : IDispatcher
{
    private static readonly ConcurrentDictionary<Type, object> Runners = new();

    public Task<TResult> Send<TResult>(IRequest<TResult> request, CancellationToken ct = default)
    {
        var runner = (Runner<TResult>)Runners.GetOrAdd(request.GetType(),
            type => Activator.CreateInstance(typeof(Runner<,>).MakeGenericType(type, typeof(TResult)))!);

        Func<Task<TResult>> next = () => runner.Run(request, services, ct);
        foreach (var step in services.GetServices<IPipelineStep>().Reverse())
        {
            var inner = next;
            next = () => step.Run(request, inner, ct);
        }
        return next();
    }

    private abstract class Runner<TResult>
    {
        public abstract Task<TResult> Run(IRequest<TResult> request, IServiceProvider services, CancellationToken ct);
    }

    private sealed class Runner<TRequest, TResult> : Runner<TResult> where TRequest : IRequest<TResult>
    {
        public override Task<TResult> Run(IRequest<TResult> request, IServiceProvider services, CancellationToken ct) =>
            services.GetRequiredService<IHandler<TRequest, TResult>>().Handle((TRequest)request, ct);
    }
}

public class LoggingStep(ILogger<LoggingStep> log) : IPipelineStep
{
    public async Task<TResult> Run<TResult>(IRequest<TResult> request, Func<Task<TResult>> next, CancellationToken ct)
    {
        var kind = request is ICommand<TResult> ? "Command" : "Query";
        var name = request.GetType().Name;      // only the name: requests can hold passwords
        var timer = Stopwatch.StartNew();
        try
        {
            var result = await next();
            log.LogInformation("{Kind} {Name} finished in {Ms} ms", kind, name, timer.ElapsedMilliseconds);
            return result;
        }
        catch (Exception ex)
        {
            log.LogWarning("{Kind} {Name} failed after {Ms} ms: {Message}", kind, name, timer.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }
}

public class ValidationStep : IPipelineStep
{
    public Task<TResult> Run<TResult>(IRequest<TResult> request, Func<Task<TResult>> next, CancellationToken ct)
    {
        var errors = (request as IValidate)?.Validate().ToArray() ?? [];
        return errors.Length == 0 ? next() : throw new RuleException(string.Join(" ", errors));
    }
}

public static class CqrsSetup
{
    public static IServiceCollection AddCqrs(this IServiceCollection services)
    {
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<IPipelineStep, LoggingStep>();      // runs first
        services.AddScoped<IPipelineStep, ValidationStep>();   // runs second

        foreach (var type in Assembly.GetExecutingAssembly().GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
            foreach (var handler in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)))
                services.AddScoped(handler, type);
        return services;
    }
}
