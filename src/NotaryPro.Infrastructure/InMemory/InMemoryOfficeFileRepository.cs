using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Domain.Files;

namespace NotaryPro.Infrastructure.InMemory;

public sealed class InMemoryOfficeFileRepository : IOfficeFileRepository
{
    private readonly Dictionary<Guid, OfficeFile> _byId = [];
    private readonly Dictionary<string, Guid> _byReference = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task AddAsync(OfficeFile officeFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(officeFile);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_byReference.ContainsKey(officeFile.Reference))
                throw new DuplicateOfficeFileReferenceException(officeFile.Reference);

            _byId.Add(officeFile.Id, officeFile);
            _byReference.Add(officeFile.Reference, officeFile.Id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpdateAsync(OfficeFile officeFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(officeFile);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_byId.ContainsKey(officeFile.Id))
                throw new KeyNotFoundException($"Office file '{officeFile.Id}' does not exist.");

            _byId[officeFile.Id] = officeFile;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OfficeFile?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _byId.GetValueOrDefault(id); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<OfficeFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _byId.Values.OrderByDescending(file => file.CreatedAtUtc).ToArray();
        }
        finally { _gate.Release(); }
    }
}
