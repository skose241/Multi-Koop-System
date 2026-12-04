using System.Diagnostics;
using FluentValidation;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.Api.Common.Cqrs;

/// <summary>Decorator katmanı; zincirin sırasını (testte) gezebilmek için sarılan handler'ı açığa çıkarır.</summary>
public interface IHandlerDecorator
{
    object Inner { get; }
}

// Doğrulama: validator varsa çalışır; hata varsa handler'a gidilmez, RequestValidationException fırlatılır.
internal static class ValidationRunner
{
    public static async Task Run<T>(IEnumerable<IValidator<T>> validators, T request, CancellationToken ct)
    {
        var validatorList = validators as IReadOnlyCollection<IValidator<T>> ?? validators.ToList();
        if (validatorList.Count == 0) return;

        var context = new ValidationContext<T>(request);
        var failures = new List<FluentValidation.Results.ValidationFailure>();
        foreach (var validator in validatorList)
        {
            var result = await validator.ValidateAsync(context, ct);
            failures.AddRange(result.Errors);
        }

        if (failures.Count == 0) return;

        var errors = failures
            .GroupBy(f => ErrorNames.ToCamelCase(f.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct().ToArray());
        throw new RequestValidationException(errors);
    }
}

public sealed class ValidationCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    IEnumerable<IValidator<TCommand>> validators) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public async Task<TResult> Handle(TCommand command, CancellationToken cancellationToken)
    {
        await ValidationRunner.Run(validators, command, cancellationToken);
        return await inner.Handle(command, cancellationToken);
    }
}

public sealed class ValidationQueryHandlerDecorator<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    IEnumerable<IValidator<TQuery>> validators) : IQueryHandler<TQuery, TResult>, IHandlerDecorator
    where TQuery : IQuery<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public async Task<TResult> Handle(TQuery query, CancellationToken cancellationToken)
    {
        await ValidationRunner.Run(validators, query, cancellationToken);
        return await inner.Handle(query, cancellationToken);
    }
}

// Loglama: yalnızca işlem adı, süre ve sonuç türü yazılır. İSTEK DEĞERLERİ ASLA LOGLANMAZ (TC gibi kişisel veri taşıyabilir).
internal static class OperationLogger
{
    public static async Task<TResult> Run<TResult>(ILogger logger, string kind, string operation, CancellationToken cancellationToken, Func<Task<TResult>> next)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await next();
            logger.LogInformation("{Kind} {Operation} tamamlandı ({ElapsedMs} ms)",
                kind, operation, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return result;
        }
        catch (Exception ex) when (ex is RequestValidationException or ApiException || DatabaseErrors.IsUniqueViolation(ex))
        {
            // Beklenen (iş kuralı/doğrulama) hata: ayrıntı yok, yalnızca tür.
            logger.LogWarning("{Kind} {Operation} reddedildi: {Reason} ({ElapsedMs} ms)",
                kind, operation, ex.GetType().Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // İstemci vazgeçti: hata değil.
            logger.LogInformation("{Kind} {Operation} iptal edildi ({ElapsedMs} ms)",
                kind, operation, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Kind} {Operation} başarısız ({ElapsedMs} ms)",
                kind, operation, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }
}

public sealed class LoggingCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    ILogger<LoggingCommandHandlerDecorator<TCommand, TResult>> logger) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public Task<TResult> Handle(TCommand command, CancellationToken cancellationToken) =>
        OperationLogger.Run(logger, "Komut", typeof(TCommand).Name, cancellationToken, () => inner.Handle(command, cancellationToken));
}

public sealed class LoggingQueryHandlerDecorator<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    ILogger<LoggingQueryHandlerDecorator<TQuery, TResult>> logger) : IQueryHandler<TQuery, TResult>, IHandlerDecorator
    where TQuery : IQuery<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public Task<TResult> Handle(TQuery query, CancellationToken cancellationToken) =>
        OperationLogger.Run(logger, "Sorgu", typeof(TQuery).Name, cancellationToken, () => inner.Handle(query, cancellationToken));
}
