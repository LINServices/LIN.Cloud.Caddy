using System.Text.Json;
using System.Text.RegularExpressions;
using LIN.Cloud.Caddy.Extensions.Extensions;
using LIN.Cloud.Caddy.Models.Dtos.Certificates;
using LIN.Cloud.Caddy.Models.Dtos.Certificates.Requests;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Enums;
using LIN.Cloud.Caddy.Models.Results;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Builders;
using LIN.Cloud.Caddy.Services.Constants;
using LIN.Cloud.Caddy.Services.Services.Caddy;
using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Services.Services.Certificates.Implementations;

internal partial class CertificatePolicyService(ICertificatePolicyRepository repository, IRouteRepository routeRepository, ITcpRouteRepository tcpRouteRepository, ICaddyService caddyService, ICertificateStorageReader storageReader, ILogger<CertificatePolicyService>? logger = null) : ICertificatePolicyService
{
    private const int MaxIdLength = 100;
    private const int MaxOwnerLength = 100;
    private const int MaxHostLength = 253;
    private const int MaxLabelLength = 63;

    // Serializa altas y bajas: la comprobación de conflictos, la fila y la app tls aplicada deben ser coherentes.
    private static readonly SemaphoreSlim PoliciesSemaphore = new(1, 1);

    public async Task<Result<CertificatePolicyDto>> UpsertAsync(string id, CertificatePolicyRequest request)
    {
        if (!IsValid(id, request))
            return Result<CertificatePolicyDto>.Failure(CertificatePolicyErrors.InvalidPolicy);

        return await WithPoliciesLockAsync(() => SaveAndApplyAsync(id, request));
    }

    public async Task<Result<string>> DeleteAsync(string id)
    {
        return await WithPoliciesLockAsync(() => RemoveAndApplyAsync(id));
    }

    public async Task<Result<CertificatePolicyStatus>> StatusAsync(string id)
    {
        var policy = await repository.GetByIdAsync(id);
        if (policy is null)
            return Result<CertificatePolicyStatus>.Failure(CertificatePolicyErrors.NotFound);

        var subjects = CaddyTlsAppBuilder.ParseSubjects(policy.SubjectsJson)
            .Select(storageReader.Read)
            .ToArray();

        return Result<CertificatePolicyStatus>.Success(new CertificatePolicyStatus(policy.Id, policy.Kind, subjects));
    }

    public async Task<IReadOnlyList<CertificatePolicyDto>> ReadAllAsync()
    {
        return [.. (await repository.GetAllAsync()).Select(ToDto)];
    }

    private async Task<Result<CertificatePolicyDto>> SaveAndApplyAsync(string id, CertificatePolicyRequest request)
    {
        var saving = await TrySaveAsync(id, request);
        if (!saving.IsSuccess)
            return Result<CertificatePolicyDto>.Failure(saving.Error);

        // Se aplica siempre, aunque los datos no cambien: así un PUT repetido re-aplica una política perdida en Caddy.
        var (previous, saved) = saving.Value;
        if (await ApplyPoliciesAsync())
            return Result<CertificatePolicyDto>.Success(ToDto(saved));

        await UndoSaveAsync(id, previous, saved);
        return Result<CertificatePolicyDto>.Failure(CertificatePolicyErrors.CaddyRejected);
    }

    private async Task<Result<string>> RemoveAndApplyAsync(string id)
    {
        CertificatePolicyEntity? deleted;
        try
        {
            deleted = await RemoveAsync(id);
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            logger?.LogError(ex, "Could not delete the certificate policy {PolicyId}", id);
            return Result<string>.Failure(CertificatePolicyErrors.DatabaseError);
        }

        if (deleted is null || await ApplyPoliciesAsync())
            return Result<string>.Success(id);

        // Caddy conserva la política: se restaura la fila para que la BD siga reflejando lo aplicado.
        await RestoreDeletedAsync(deleted);
        return Result<string>.Failure(CertificatePolicyErrors.CaddyRejected);
    }

    private async Task<bool> ApplyPoliciesAsync()
    {
        return await caddyService.ApplyTlsAsync(await repository.GetAllAsync());
    }

    private async Task<Result<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)>> TrySaveAsync(string id, CertificatePolicyRequest request)
    {
        try
        {
            return await IsOwnedByOtherAsync(id, request.Subjects)
                ? Result<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)>.Failure(CertificatePolicyErrors.SubjectOwnedByOther)
                : Result<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)>.Success(await SaveAsync(id, request));
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            logger?.LogError(ex, "Could not save the certificate policy {PolicyId}", id);
            return Result<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)>.Failure(CertificatePolicyErrors.DatabaseError);
        }
    }

    // Devuelve una copia de la fila previa (null si es nueva) y la fila guardada.
    private async Task<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)> SaveAsync(string id, CertificatePolicyRequest request)
    {
        var existing = await repository.GetByIdAsync(id);
        var previous = existing is null ? null : Copy(existing);

        var saved = existing ?? new CertificatePolicyEntity { Id = id, CreatedAt = DateTime.UtcNow };
        saved.Kind = request.Kind;
        saved.SubjectsJson = JsonSerializer.Serialize(request.Subjects);
        saved.ChallengeDomain = request.Kind == CertificatePolicyKind.Wildcard ? request.ChallengeDomain : null;
        saved.Owner = string.IsNullOrWhiteSpace(request.Owner) ? null : request.Owner;

        if (previous is null || !HasSameData(previous, saved))
            saved.UpdatedAt = DateTime.UtcNow;

        if (existing is null)
            await repository.AddAsync(saved);

        await repository.SaveChangesAsync();
        return (previous, saved);
    }

    // Devuelve la fila borrada, o null si no existía.
    private async Task<CertificatePolicyEntity?> RemoveAsync(string id)
    {
        var existing = await repository.GetByIdAsync(id);
        if (existing is null)
            return null;

        await repository.DeleteAsync(id);
        await repository.SaveChangesAsync();
        return existing;
    }

    private async Task UndoSaveAsync(string id, CertificatePolicyEntity? previous, CertificatePolicyEntity saved)
    {
        logger?.LogError("Caddy rejected the certificate policy {PolicyId}; the database change is being undone", id);
        try
        {
            if (previous is null)
                await repository.DeleteAsync(id);
            else
                CopyValues(previous, saved);

            await repository.SaveChangesAsync();
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            logger?.LogError(ex, "Could not undo the certificate policy {PolicyId}", id);
        }
    }

    private async Task RestoreDeletedAsync(CertificatePolicyEntity deleted)
    {
        logger?.LogError("Caddy rejected the deletion of the certificate policy {PolicyId}; the row is being restored", deleted.Id);
        try
        {
            await repository.AddAsync(Copy(deleted));
            await repository.SaveChangesAsync();
        }
        catch (Exception ex) when (ex.IsDatabaseFailure())
        {
            logger?.LogError(ex, "Could not restore the certificate policy {PolicyId}", deleted.Id);
        }
    }

    // Un subject pertenece a otro si está en otra política, en los hosts base de plataforma (o lo cubre un comodín base),
    // en una ruta HTTP de plataforma (sin dueño) o en una ruta TCP cuyo certificado no gestiona api/Certificates.
    private async Task<bool> IsOwnedByOtherAsync(string id, string[] subjects)
    {
        if (subjects.Any(s => CaddyTlsAppBuilder.IsCovered(s, CaddyTlsAppBuilder.BaseTlsHosts)))
            return true;

        var otherSubjects = (await repository.GetAllAsync())
            .Where(p => p.Id != id)
            .SelectMany(p => CaddyTlsAppBuilder.ParseSubjects(p.SubjectsJson));

        var httpHosts = (await routeRepository.GetAllAsync())
            .Where(r => r.Owner is null)
            .Select(r => r.Host);

        var tcpHosts = (await tcpRouteRepository.GetAllAsync())
            .Where(r => !r.ManagedCertificate && r.Host.Length > 0)
            .Select(r => r.Host);

        var taken = otherSubjects.Concat(httpHosts).Concat(tcpHosts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return subjects.Any(taken.Contains);
    }

    private static async Task<T> WithPoliciesLockAsync<T>(Func<Task<T>> action)
    {
        await PoliciesSemaphore.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            PoliciesSemaphore.Release();
        }
    }

    private static bool IsValid(string id, CertificatePolicyRequest request)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxIdLength)
            return false;

        if (request.Subjects is null or { Length: 0 or > 2 } || request.Subjects.Distinct().Count() != request.Subjects.Length)
            return false;

        if (request.Owner is { Length: > MaxOwnerLength } || !request.Subjects.All(IsValidSubject))
            return false;

        return request.Kind switch
        {
            CertificatePolicyKind.Wildcard => request.ChallengeDomain is not null && IsValidHost(request.ChallengeDomain) && request.Subjects.Any(s => s.StartsWith("*.", StringComparison.Ordinal)),
            CertificatePolicyKind.Individual => string.IsNullOrEmpty(request.ChallengeDomain) && !request.Subjects.Any(s => s.Contains('*')),
            _ => false
        };
    }

    // Hostname en minúsculas o "*." seguido de un hostname; el comodín solo puede ser la primera etiqueta completa.
    private static bool IsValidSubject(string? subject)
    {
        if (subject is null)
            return false;

        return IsValidHost(subject.StartsWith("*.", StringComparison.Ordinal) ? subject[2..] : subject);
    }

    // Al menos dos etiquetas, cada una de 1-63 caracteres [a-z0-9-] sin guion al inicio ni al final, 253 caracteres en total.
    private static bool IsValidHost(string host)
    {
        var labels = host.Split('.');
        return host.Length <= MaxHostLength && labels.Length >= 2 && labels.All(l => l.Length <= MaxLabelLength && LabelRegex().IsMatch(l));
    }

    private static bool HasSameData(CertificatePolicyEntity previous, CertificatePolicyEntity saved)
    {
        return previous.Kind == saved.Kind && previous.SubjectsJson == saved.SubjectsJson && previous.ChallengeDomain == saved.ChallengeDomain && previous.Owner == saved.Owner;
    }

    private static CertificatePolicyEntity Copy(CertificatePolicyEntity source)
    {
        var copy = new CertificatePolicyEntity { Id = source.Id };
        CopyValues(source, copy);
        return copy;
    }

    private static void CopyValues(CertificatePolicyEntity source, CertificatePolicyEntity target)
    {
        target.Kind = source.Kind;
        target.SubjectsJson = source.SubjectsJson;
        target.ChallengeDomain = source.ChallengeDomain;
        target.Owner = source.Owner;
        target.CreatedAt = source.CreatedAt;
        target.UpdatedAt = source.UpdatedAt;
    }

    private static CertificatePolicyDto ToDto(CertificatePolicyEntity policy)
    {
        return new CertificatePolicyDto(policy.Id, policy.Kind, [.. CaddyTlsAppBuilder.ParseSubjects(policy.SubjectsJson)], policy.ChallengeDomain, policy.Owner, policy.CreatedAt);
    }

    // \z y no $: $ acepta un salto de línea final ("pg1\n").
    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?\z")]
    private static partial Regex LabelRegex();
}
