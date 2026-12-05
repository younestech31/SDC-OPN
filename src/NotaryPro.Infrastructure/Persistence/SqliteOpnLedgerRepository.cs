using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteOpnLedgerRepository(SqliteOfficeDatabase database)
    : SqliteTreasuryLedgerRepository(database, TreasuryAccountCode.OPN), IOpnLedgerRepository
{
}
