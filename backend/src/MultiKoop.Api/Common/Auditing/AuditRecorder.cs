using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Common.Auditing;

public interface IAuditRecorder
{
    /// <summary>İşi tek transaction içinde çalıştırır; başarıda audit kaydı iş verisiyle birlikte commit edilir.</summary>
    Task<TResult> Run<TResult>(string operation, Func<Task<TResult>> work, CancellationToken ct);
}

public sealed class AuditRecorder(
    AppDbContext db,
    IAuditCollector collector,
    IAuditContext context,
    IPostCommitActions postCommit,
    ICurrentUser currentUser,
    TimeProvider time,
    IServiceScopeFactory scopes,
    ILogger<AuditRecorder> logger) : IAuditRecorder
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<TResult> Run<TResult>(string operation, Func<Task<TResult>> work, CancellationToken ct)
    {
        // Dışarıda açık transaction varsa ona katılır (commit'i sahibi yapar).
        var ownsTransaction = db.Database.CurrentTransaction is null;
        var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var result = await work();
            db.AuditLogs.Add(NewLog(operation, success: true, errorCode: null));
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            await RunPostCommit(ct);
            return result;
        }
        catch (Exception ex)
        {
            if (tx is not null) await tx.RollbackAsync(CancellationToken.None);
            await WriteFailure(operation, ex);
            throw;
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    private AuditLog NewLog(string operation, bool success, string? errorCode) => new()
    {
        Id = Guid.CreateVersion7(),
        OccurredAt = time.GetUtcNow(),
        ActorUserId = currentUser.UserId,
        OnBehalfOfHouseholdId = context.OnBehalfOfHouseholdId,
        Operation = operation,
        Success = success,
        ErrorCode = errorCode,
        IsSelfApproval = context.IsSelfApproval,
        Note = context.Note,
        Details = context.Details is null ? null : JsonSerializer.Serialize(context.Details, Json),
        Changes = success ? JsonSerializer.Serialize(collector.Changes, Json) : "[]",
    };

    private async Task RunPostCommit(CancellationToken ct)
    {
        foreach (var action in postCommit.Drain())
        {
            try { await action(ct); }
            catch (Exception ex) { logger.LogError(ex, "Commit sonrası iş başarısız."); }
        }
    }

    /// <summary>Başarısızlık ayrı kayıtla yazılır (iş verisi geri alınmıştır; değişiklik ayrıntısı yoktur). Hata asıl hatayı gizlemez.</summary>
    private async Task WriteFailure(string operation, Exception ex)
    {
        if (ex is OperationCanceledException or ISuppressFailureAudit) return;
        try
        {
            postCommit.Drain();
            var code = ex switch
            {
                ApiException a => a.Code,
                _ when DatabaseErrors.IsUniqueViolation(ex) => ApiErrorCodes.Conflict,
                RequestValidationException => ApiErrorCodes.ValidationFailed,
                _ => ApiErrorCodes.InternalError,
            };
            var log = NewLog(operation, success: false, errorCode: code);
            await using var scope = scopes.CreateAsyncScope();
            var failureDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            failureDb.AuditLogs.Add(log);
            await failureDb.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception inner)
        {
            logger.LogError(inner, "Başarısız işlemin audit kaydı yazılamadı: {Operation}", operation);
        }
    }
}
