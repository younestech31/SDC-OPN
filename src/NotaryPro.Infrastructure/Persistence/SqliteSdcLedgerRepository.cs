using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteSdcLedgerRepository(SqliteOfficeDatabase database)
    : SqliteTreasuryLedgerRepository(database, TreasuryAccountCode.SDC), ISdcLedgerRepository
{
}
