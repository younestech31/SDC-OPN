using NotaryPro.Domain.Files;

namespace NotaryPro.Application.Abstractions;

public interface IOfficeFileRepository
{
    Task AddAsync(OfficeFile officeFile, CancellationToken cancellationToken = default);
    Task UpdateAsync(OfficeFile officeFile, CancellationToken cancellationToken = default);
    Task<OfficeFile?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OfficeFile>> ListAsync(CancellationToken cancellationToken = default);
}
