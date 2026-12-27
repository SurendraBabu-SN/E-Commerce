namespace ECommerce.Application.Cqrs;

public interface IRequest<TResult>;

/// <summary>A COMMAND changes data, for example PlaceOrder.</summary>
public interface ICommand<TResult> : IRequest<TResult>;

/// <summary>A QUERY only reads data, for example GetProducts.</summary>
public interface IQuery<TResult> : IRequest<TResult>;

public interface IHandler<in TRequest, TResult> where TRequest : IRequest<TResult>
{
    Task<TResult> Handle(TRequest request, CancellationToken ct);
}

public interface ICommandHandler<in TCommand, TResult> : IHandler<TCommand, TResult> where TCommand : ICommand<TResult>;
public interface IQueryHandler<in TQuery, TResult> : IHandler<TQuery, TResult> where TQuery : IQuery<TResult>;

/// <summary>A request can check its own values. Each returned line is one error message.</summary>
public interface IValidate
{
    IEnumerable<string> Validate();
}

/// <summary>Middleware that runs around EVERY command and query.</summary>
public interface IPipelineStep
{
    Task<TResult> Run<TResult>(IRequest<TResult> request, Func<Task<TResult>> next, CancellationToken ct);
}

public interface IDispatcher
{
    Task<TResult> Send<TResult>(IRequest<TResult> request, CancellationToken ct = default);
}
