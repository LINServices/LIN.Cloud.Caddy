using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Enumerations;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Dtos.Certificates;
using Microsoft.Extensions.Logging;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal partial class CertificatePolicyService(ICertificatePolicyRepository repository, IRouteRepository routeRepository, ITcpRouteRepository tcpRouteRepository, ICaddyService caddyService, ICertificateStorageReader storageReader, ILogger<CertificatePolicyService>? logger = null) : ICertificatePolicyService
{
    // Códigos de error del contrato 7.4.
    public const string InvalidPolicy = "invalid_policy";
    public const string SubjectOwnedByOther = "subject_owned_by_other";
    public const string CaddyRejected = "caddy_rejected";
    public const string DatabaseError = "database_error";

    private const int MaxIdLength = 100;
    private const int MaxOwnerLength = 100;
    private const int MaxHostLength = 253;

    // Serializa altas y bajas: la comprobación de conflictos, la fila y la app tls aplicada deben ser coherentes.
    private static readonly SemaphoreSlim PoliciesSemaphore = new(1, 1);

    public async Task<(int Status, string? Error, CertificatePolicyDto? Policy)> UpsertAsync(string id, CertificatePolicyRequest request)
    {
        if (!IsValid(id, request))
            return ((int)HttpStatusCode.BadRequest, InvalidPolicy, null);

        await PoliciesSemaphore.WaitAsync();
        try
        {
            return await Upsert(id, request);
        }
        finally
        {
            PoliciesSemaphore.Release();
        }
    }

    public async Task<(int Status, string? Error)> DeleteAsync(string id)
    {
        await PoliciesSemaphore.WaitAsync();
        try
        {
            return await Delete(id);
        }
        finally
        {
            PoliciesSemaphore.Release();
        }
    }

    public async Task<CertificatePolicyStatus?> StatusAsync(string id)
    {
        var policy = await repository.GetByIdAsync(id);
        if (policy is null)
            return null;

        var subjects = CaddyService.ParseSubjects(policy.SubjectsJson)
            .Select(storageReader.Read)
            .ToArray();

        return new CertificatePolicyStatus(policy.Id, policy.Kind, subjects);
    }

    public async Task<IReadOnlyList<CertificatePolicyDto>> ReadAllAsync()
    {
        return [.. (await repository.GetAllAsync()).Select(ToDto)];
    }

    private async Task<(int Status, string? Error, CertificatePolicyDto? Policy)> Upsert(string id, CertificatePolicyRequest request)
    {
        CertificatePolicyEntity? previous;
        CertificatePolicyEntity saved;
        try
        {
            if (await IsOwnedByOther(id, request.Subjects))
                return ((int)HttpStatusCode.Conflict, SubjectOwnedByOther, null);

            (previous, saved) = await Save(id, request);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "No se pudo guardar la política de certificados {PolicyId}.", id);
            return ((int)HttpStatusCode.InternalServerError, DatabaseError, null);
        }

        // Se aplica siempre, aunque los datos no cambien: así un PUT repetido re-aplica una política perdida en Caddy.
        if (await caddyService.ApplyTlsAsync(await repository.GetAllAsync()))
            return ((int)HttpStatusCode.OK, null, ToDto(saved));

        await UndoSave(id, previous, saved);
        return ((int)HttpStatusCode.BadGateway, CaddyRejected, null);
    }

    private async Task<(int Status, string? Error)> Delete(string id)
    {
        CertificatePolicyEntity? existing;
        try
        {
            existing = await repository.GetByIdAsync(id);
            if (existing is null)
                return ((int)HttpStatusCode.OK, null);

            await repository.DeleteAsync(id);
            await repository.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "No se pudo borrar la política de certificados {PolicyId}.", id);
            return ((int)HttpStatusCode.InternalServerError, DatabaseError);
        }

        if (await caddyService.ApplyTlsAsync(await repository.GetAllAsync()))
            return ((int)HttpStatusCode.OK, null);

        // Caddy conserva la política: se restaura la fila para que la BD siga reflejando lo aplicado.
        await RestoreDeleted(existing);
        return ((int)HttpStatusCode.BadGateway, CaddyRejected);
    }

    // Devuelve una copia de la fila previa (null si es nueva) y la fila guardada.
    private async Task<(CertificatePolicyEntity? Previous, CertificatePolicyEntity Saved)> Save(string id, CertificatePolicyRequest request)
    {
        var existing = await repository.GetByIdAsync(id);
        var previous = existing is null ? null : Copy(existing);

        var saved = existing ?? new CertificatePolicyEntity { Id = id, CreatedAt = DateTime.UtcNow };
        saved.Kind = request.Kind;
        saved.SubjectsJson = JsonSerializer.Serialize(request.Subjects);
        saved.ChallengeDomain = request.Kind == CertificatePolicyKind.Wildcard ? request.ChallengeDomain : null;
        saved.Owner = string.IsNullOrWhiteSpace(request.Owner) ? null : request.Owner;

        if (previous is null || !SameData(previous, saved))
            saved.UpdatedAt = DateTime.UtcNow;

        if (existing is null)
            await repository.AddAsync(saved);

        await repository.SaveChangesAsync();
        return (previous, saved);
    }

    private async Task UndoSave(string id, CertificatePolicyEntity? previous, CertificatePolicyEntity saved)
    {
        logger?.LogError("Caddy rechazó la política de certificados {PolicyId}; se deshace el cambio en la base de datos.", id);
        try
        {
            if (previous is null)
                await repository.DeleteAsync(id);
            else
                CopyValues(previous, saved);

            await repository.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "No se pudo deshacer la política de certificados {PolicyId}.", id);
        }
    }

    private async Task RestoreDeleted(CertificatePolicyEntity deleted)
    {
        logger?.LogError("Caddy rechazó el borrado de la política de certificados {PolicyId}; se restaura la fila.", deleted.Id);
        try
        {
            await repository.AddAsync(Copy(deleted));
            await repository.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "No se pudo restaurar la política de certificados {PolicyId}.", deleted.Id);
        }
    }

    // Un subject pertenece a otro si está en otra política, en los hosts base de plataforma (o lo cubre un comodín base),
    // en una ruta HTTP de plataforma (sin dueño) o en una ruta TCP cuyo certificado no gestiona api/Certificates.
    private async Task<bool> IsOwnedByOther(string id, string[] subjects)
    {
        if (subjects.Any(s => CaddyService.IsCovered(s, CaddyService.BaseTlsHosts)))
            return true;

        var otherSubjects = (await repository.GetAllAsync())
            .Where(p => p.Id != id)
            .SelectMany(p => CaddyService.ParseSubjects(p.SubjectsJson));

        var httpHosts = (await routeRepository.GetAllAsync())
            .Where(r => r.Owner is null)
            .Select(r => r.Host);

        var tcpHosts = (await tcpRouteRepository.GetAllAsync())
            .Where(r => !r.ManagedCertificate && r.Host.Length > 0)
            .Select(r => r.Host);

        var taken = otherSubjects.Concat(httpHosts).Concat(tcpHosts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return subjects.Any(taken.Contains);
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
        return host.Length <= MaxHostLength && labels.Length >= 2 && labels.All(l => l.Length <= 63 && LabelRegex().IsMatch(l));
    }

    private static bool SameData(CertificatePolicyEntity a, CertificatePolicyEntity b)
    {
        return a.Kind == b.Kind && a.SubjectsJson == b.SubjectsJson && a.ChallengeDomain == b.ChallengeDomain && a.Owner == b.Owner;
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
        return new CertificatePolicyDto(policy.Id, policy.Kind, [.. CaddyService.ParseSubjects(policy.SubjectsJson)], policy.ChallengeDomain, policy.Owner, policy.CreatedAt);
    }

    // \z y no $: $ acepta un salto de línea final ("pg1\n").
    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?\z")]
    private static partial Regex LabelRegex();
}
