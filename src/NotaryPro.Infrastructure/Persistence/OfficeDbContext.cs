using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// EF Core schema for the encrypted local database (schemas v1..v21).
/// Physical column and table names match SQLite CHECK constraints, triggers,
/// and restore verification rules in <see cref="SqliteBackupRestoreService"/>.
/// </summary>
public sealed class OfficeDbContext(DbContextOptions<OfficeDbContext> options) : DbContext(options)
{
    public DbSet<OfficeFileRecord> OfficeFiles => Set<OfficeFileRecord>();
    public DbSet<CashMovementRecord> CashMovements => Set<CashMovementRecord>();
    public DbSet<OfficePartyRecord> OfficeParties => Set<OfficePartyRecord>();
    public DbSet<PartyRecord> Parties => Set<PartyRecord>();
    public DbSet<PartyFileRoleRecord> PartyFileRoles => Set<PartyFileRoleRecord>();
    public DbSet<TreasuryAccountRecord> TreasuryAccounts => Set<TreasuryAccountRecord>();
    public DbSet<LedgerEntryRecord> LedgerEntries => Set<LedgerEntryRecord>();
    public DbSet<TreasuryStatementRecord> TreasuryStatements => Set<TreasuryStatementRecord>();
    public DbSet<TreasuryStatementLineRecord> TreasuryStatementLines => Set<TreasuryStatementLineRecord>();
    public DbSet<SdcClientLedgerEntryRecord> SdcClientLedgerEntries => Set<SdcClientLedgerEntryRecord>();
    public DbSet<SdcClientLedgerContextRecord> SdcClientLedgerContexts => Set<SdcClientLedgerContextRecord>();
    public DbSet<SdcAllocationHoldRecord> SdcAllocationHolds => Set<SdcAllocationHoldRecord>();
    public DbSet<SdcAllocationHoldReleaseRecord> SdcAllocationHoldReleases => Set<SdcAllocationHoldReleaseRecord>();
    public DbSet<IncomingLoanChequeRecord> IncomingLoanCheques => Set<IncomingLoanChequeRecord>();
    public DbSet<IncomingLoanChequeEventRecord> IncomingLoanChequeEvents => Set<IncomingLoanChequeEventRecord>();
    public DbSet<OfficeDepositRecord> OfficeDeposits => Set<OfficeDepositRecord>();
    public DbSet<TaxVerificationRecord> TaxVerifications => Set<TaxVerificationRecord>();
    public DbSet<DepositSettlementRecord> DepositSettlements => Set<DepositSettlementRecord>();
    public DbSet<DepositSettlementChequeRecord> DepositSettlementCheques => Set<DepositSettlementChequeRecord>();
    public DbSet<DepositSettlementChequeEventRecord> DepositSettlementChequeEvents => Set<DepositSettlementChequeEventRecord>();
    public DbSet<PromoterPaymentBatchRecord> PromoterPaymentBatches => Set<PromoterPaymentBatchRecord>();
    public DbSet<PromoterPaymentBatchLineRecord> PromoterPaymentBatchLines => Set<PromoterPaymentBatchLineRecord>();
    public DbSet<PromoterPaymentBatchLineEventRecord> PromoterPaymentBatchLineEvents => Set<PromoterPaymentBatchLineEventRecord>();
    public DbSet<PromoterPaymentBatchDepositNetLineRecord> PromoterPaymentBatchDepositNetLines => Set<PromoterPaymentBatchDepositNetLineRecord>();
    public DbSet<PromoterPaymentBatchDepositNetLineEventRecord> PromoterPaymentBatchDepositNetLineEvents => Set<PromoterPaymentBatchDepositNetLineEventRecord>();
    public DbSet<DepositSettlementChequeBatchEventRecord> DepositSettlementChequeBatchEvents => Set<DepositSettlementChequeBatchEventRecord>();
    public DbSet<PromoterPaymentChequeRecord> PromoterPaymentCheques => Set<PromoterPaymentChequeRecord>();
    public DbSet<PromoterPaymentChequeEventRecord> PromoterPaymentChequeEvents => Set<PromoterPaymentChequeEventRecord>();
    public DbSet<OfficeProfileRecord> OfficeProfiles => Set<OfficeProfileRecord>();
    public DbSet<AuditLogRecord> AuditLogEntries => Set<AuditLogRecord>();
    public DbSet<NotificationRecord> Notifications => Set<NotificationRecord>();
    public DbSet<DocumentTemplateRecord> DocumentTemplates => Set<DocumentTemplateRecord>();
    public DbSet<DocumentTemplateVersionRecord> DocumentTemplateVersions => Set<DocumentTemplateVersionRecord>();
    public DbSet<IssuedDocumentRecord> IssuedDocuments => Set<IssuedDocumentRecord>();
    public DbSet<DocumentEventRecord> DocumentEvents => Set<DocumentEventRecord>();
    public DbSet<AttachmentRecord> AttachmentRecords => Set<AttachmentRecord>();

    private static string DateToIso(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly IsoToDate(string value) =>
        DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OfficeFileRecord>(entity =>
        {
            entity.ToTable("office_files", table =>
                table.HasCheckConstraint("CK_office_files_reference", "length(trim(reference)) > 0"));
            entity.HasKey(file => file.Id);
            entity.Property(file => file.Id).HasColumnName("id");
            entity.Property(file => file.Reference).HasColumnName("reference")
                .HasMaxLength(40).IsRequired().UseCollation("NOCASE");
            entity.Property(file => file.Title).HasColumnName("title").HasMaxLength(160).IsRequired();
            entity.Property(file => file.OpenedOn).HasColumnName("opened_on")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(file => file.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(file => file.CreatedAtUtcUnixMs)
                .HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(file => file.Reference).IsUnique().HasDatabaseName("UX_office_files_reference");
            entity.HasMany(file => file.Movements).WithOne(movement => movement.OfficeFile)
                .HasForeignKey(movement => movement.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(file => file.Parties).WithOne(party => party.OfficeFile)
                .HasForeignKey(party => party.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CashMovementRecord>(entity =>
        {
            entity.ToTable("cash_movements", table =>
                table.HasCheckConstraint("CK_cash_movements_amount_positive", "amount_centimes > 0"));
            entity.HasKey(movement => movement.Id);
            entity.Property(movement => movement.Id).HasColumnName("id");
            entity.Property(movement => movement.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(movement => movement.Kind).HasColumnName("kind")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(movement => movement.PaymentMethod).HasColumnName("payment_method")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.FundPool).HasColumnName("fund_pool")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.SettlementStatus).HasColumnName("settlement_status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.SettlementNote).HasColumnName("settlement_note")
                .HasMaxLength(300);
            entity.Property(movement => movement.SettledAtUtcUnixMs).HasColumnName("settled_at_utc_unix_ms");
            entity.Property(movement => movement.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(movement => movement.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(movement => movement.AmountCentimes)
                .HasColumnName("amount_centimes").IsRequired();
            entity.Property(movement => movement.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(movement => movement.RecordedAtUtcUnixMs)
                .HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.HasIndex(movement => movement.OfficeFileId).HasDatabaseName("IX_cash_movements_file");
            entity.HasIndex(movement => movement.RecordedAtUtcUnixMs).HasDatabaseName("IX_cash_movements_recorded_utc");
        });

        modelBuilder.Entity<OfficePartyRecord>(entity =>
        {
            entity.ToTable("office_parties", table =>
                table.HasCheckConstraint("CK_office_parties_full_name", "length(trim(full_name)) > 0"));
            entity.HasKey(party => party.Id);
            entity.Property(party => party.Id).HasColumnName("id");
            entity.Property(party => party.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(party => party.FullName).HasColumnName("full_name")
                .HasMaxLength(180).IsRequired();
            entity.Property(party => party.Role).HasColumnName("role")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(party => party.CreatedAtUtcUnixMs)
                .HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(party => party.OfficeFileId).HasDatabaseName("IX_office_parties_file");
        });

        modelBuilder.Entity<PartyRecord>(entity =>
        {
            entity.ToTable("parties", table =>
                table.HasCheckConstraint("CK_parties_display_name", "length(trim(display_name)) > 0"));
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).HasColumnName("id");
            entity.Property(p => p.DisplayName).HasColumnName("display_name")
                .HasMaxLength(200).IsRequired().UseCollation("NOCASE");
            entity.Property(p => p.PartyType).HasColumnName("party_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(p => p.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(p => p.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Ignore(p => p.Name);
            entity.Ignore(p => p.NationalId);
            entity.Ignore(p => p.Phone);
            entity.Ignore(p => p.Address);
            entity.HasIndex(p => p.DisplayName).HasDatabaseName("IX_parties_display_name");
        });

        modelBuilder.Entity<PartyFileRoleRecord>(entity =>
        {
            entity.ToTable("party_file_roles");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Id).HasColumnName("id");
            entity.Property(r => r.PartyId).HasColumnName("party_id").IsRequired();
            entity.Property(r => r.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(r => r.Role).HasColumnName("role")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(r => r.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(r => new { r.PartyId, r.OfficeFileId, r.Role })
                .IsUnique().HasDatabaseName("UX_party_file_roles_party_file_role");
            entity.HasIndex(r => r.OfficeFileId).HasDatabaseName("IX_party_file_roles_file");
        });

        modelBuilder.Entity<TreasuryAccountRecord>(entity =>
        {
            entity.ToTable("treasury_accounts", table =>
            {
                table.HasCheckConstraint("CK_treasury_accounts_code", "code IN ('OPN', 'SDC')");
                table.HasCheckConstraint("CK_treasury_accounts_is_active", "is_active IN (0, 1)");
            });
            entity.HasKey(account => account.Id);
            entity.Property(account => account.Id).HasColumnName("id");
            entity.Property(account => account.Code).HasColumnName("code")
                .HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(account => account.DisplayName).HasColumnName("display_name")
                .HasMaxLength(100).IsRequired();
            entity.Property(account => account.IsActive).HasColumnName("is_active").IsRequired();
            entity.HasIndex(account => account.Code).IsUnique()
                .HasDatabaseName("UX_treasury_accounts_code");
            entity.HasMany(account => account.LedgerEntries).WithOne(entry => entry.TreasuryAccount)
                .HasForeignKey(entry => entry.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LedgerEntryRecord>(entity =>
        {
            entity.ToTable("ledger_entries", table =>
            {
                table.HasCheckConstraint("CK_ledger_entries_amount_positive", "amount_centimes > 0");
                table.HasCheckConstraint("CK_ledger_entries_direction", "direction IN ('Receipt', 'Disbursement')");
                table.HasCheckConstraint("CK_ledger_entries_status", "status IN ('PendingEvidence', 'Posted')");
                table.HasCheckConstraint(
                    "CK_ledger_entries_evidence",
                    "(status = 'PendingEvidence' AND evidence_reference IS NULL AND posted_at_utc_unix_ms IS NULL) OR (status = 'Posted' AND COALESCE(length(trim(evidence_reference)), 0) > 0 AND posted_at_utc_unix_ms IS NOT NULL)");
            });
            entity.HasKey(entry => entry.Id);
            entity.HasAlternateKey(entry => new { entry.Id, entry.TreasuryAccountId })
                .HasName("AK_ledger_entries_id_treasury_account_id");
            entity.Property(entry => entry.Id).HasColumnName("id");
            entity.Property(entry => entry.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(entry => entry.Direction).HasColumnName("direction")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(entry => entry.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(entry => entry.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(entry => entry.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(entry => entry.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(entry => entry.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(entry => entry.PostedAtUtcUnixMs).HasColumnName("posted_at_utc_unix_ms");
            entity.Property(entry => entry.PaymentMethod).HasColumnName("payment_method")
                .HasConversion<string>().HasMaxLength(24);
            entity.HasIndex(entry => new { entry.TreasuryAccountId, entry.OccurredOn })
                .HasDatabaseName("IX_ledger_entries_account_date");
            entity.HasIndex(entry => new { entry.TreasuryAccountId, entry.Status })
                .HasDatabaseName("IX_ledger_entries_account_status");
        });

        modelBuilder.Entity<TreasuryStatementRecord>(entity =>
        {
            entity.ToTable("treasury_statements", table =>
                table.HasCheckConstraint("CK_treasury_statements_period", "period_end >= period_start"));
            entity.HasKey(statement => statement.Id);
            entity.Property(statement => statement.Id).HasColumnName("id");
            entity.Property(statement => statement.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(statement => statement.Reference).HasColumnName("reference").HasMaxLength(120).IsRequired();
            entity.Property(statement => statement.PeriodStart).HasColumnName("period_start")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(statement => statement.PeriodEnd).HasColumnName("period_end")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(statement => statement.OpeningBalanceCentimes).HasColumnName("opening_balance_centimes").IsRequired();
            entity.Property(statement => statement.ClosingBalanceCentimes).HasColumnName("closing_balance_centimes").IsRequired();
            entity.Property(statement => statement.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.HasOne(statement => statement.TreasuryAccount).WithMany(account => account.Statements)
                .HasForeignKey(statement => statement.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasAlternateKey(statement => new { statement.Id, statement.TreasuryAccountId })
                .HasName("AK_treasury_statements_id_treasury_account_id");
            entity.HasIndex(statement => new { statement.TreasuryAccountId, statement.PeriodStart, statement.PeriodEnd })
                .IsUnique().HasDatabaseName("UX_treasury_statements_account_period");
            entity.HasIndex(statement => new { statement.TreasuryAccountId, statement.Reference })
                .IsUnique().HasDatabaseName("UX_treasury_statements_account_reference");
        });

        modelBuilder.Entity<TreasuryStatementLineRecord>(entity =>
        {
            entity.ToTable("treasury_statement_lines", table =>
            {
                table.HasCheckConstraint("CK_treasury_statement_lines_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_treasury_statement_lines_direction", "direction IN ('Receipt', 'Disbursement')");
            });
            entity.HasKey(line => line.Id);
            entity.Property(line => line.Id).HasColumnName("id");
            entity.Property(line => line.StatementId).HasColumnName("statement_id").IsRequired();
            entity.Property(line => line.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(line => line.Direction).HasColumnName("direction")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(line => line.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(line => line.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(line => line.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(line => line.Description).HasColumnName("description").HasMaxLength(300);
            entity.Property(line => line.MatchedLedgerEntryId).HasColumnName("matched_ledger_entry_id");

            entity.HasOne(line => line.Statement).WithMany(statement => statement.Lines)
                .HasForeignKey(line => new { line.StatementId, line.TreasuryAccountId })
                .HasPrincipalKey(statement => new { statement.Id, statement.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.MatchedLedgerEntry).WithMany(entry => entry.StatementLines)
                .HasForeignKey(line => new { line.MatchedLedgerEntryId, line.TreasuryAccountId })
                .HasPrincipalKey(entry => new { entry.Id, entry.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(line => line.MatchedLedgerEntryId)
                .IsUnique().HasFilter("matched_ledger_entry_id IS NOT NULL")
                .HasDatabaseName("UX_treasury_statement_lines_matched_entry");
            entity.HasIndex(line => new { line.StatementId, line.OccurredOn })
                .HasDatabaseName("IX_treasury_statement_lines_statement_date");
        });

        modelBuilder.Entity<SdcClientLedgerEntryRecord>(entity =>
        {
            entity.ToTable("sdc_client_ledger_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.PartyId).HasColumnName("party_id").IsRequired();
            entity.Property(e => e.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(e => e.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(e => e.EntryType).HasColumnName("entry_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.Direction).HasColumnName("direction")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(e => e.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(e => e.ReversesEntryId).HasColumnName("reverses_entry_id");
            entity.Ignore(e => e.ClientId);
            entity.Ignore(e => e.AccountId);
            entity.Ignore(e => e.Status);
            entity.HasOne(e => e.Context).WithOne()
                .HasForeignKey<SdcClientLedgerContextRecord>(c => c.LedgerEntryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.PartyId, e.OccurredOn, e.RecordedAtUtcUnixMs })
                .HasDatabaseName("IX_sdc_client_ledger_entries_party_date");
            entity.HasIndex(e => e.SourceLedgerEntryId).HasDatabaseName("IX_sdc_client_ledger_entries_source");
            entity.HasIndex(e => e.ReversesEntryId).HasDatabaseName("IX_sdc_client_ledger_entries_reverses");
        });

        modelBuilder.Entity<SdcClientLedgerContextRecord>(entity =>
        {
            entity.ToTable("sdc_client_ledger_contexts");
            entity.HasKey(c => c.LedgerEntryId);
            entity.Property(c => c.LedgerEntryId).HasColumnName("ledger_entry_id").IsRequired();
            entity.Property(c => c.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(c => c.PromoterPartyId).HasColumnName("promoter_party_id");
            entity.Property(c => c.RightsHolderPartyId).HasColumnName("rights_holder_party_id");
            entity.Property(c => c.ProjectReference).HasColumnName("project_reference").HasMaxLength(120);
            entity.Property(c => c.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(120);
            entity.Ignore(c => c.Id);
            entity.Ignore(c => c.ClientId);
            entity.Ignore(c => c.TotalAdvancedCentimes);
            entity.Ignore(c => c.TotalAllocatedCentimes);
            entity.Ignore(c => c.TotalReleasedCentimes);
            entity.Ignore(c => c.BalanceCentimes);
            entity.Ignore(c => c.UpdatedAtUtcUnixMs);
            entity.HasIndex(c => c.OfficeFileId).HasDatabaseName("IX_sdc_client_ledger_contexts_file");
        });

        modelBuilder.Entity<SdcAllocationHoldRecord>(entity =>
        {
            entity.ToTable("sdc_allocation_holds");
            entity.HasKey(h => h.Id);
            entity.Property(h => h.Id).HasColumnName("id");
            entity.Property(h => h.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(h => h.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(h => h.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(h => h.Reason).HasColumnName("reason").HasMaxLength(300).IsRequired();
            entity.Property(h => h.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Ignore(h => h.ClientId);
            entity.Ignore(h => h.Status);
            entity.Ignore(h => h.ReleasedAtUtcUnixMs);
            entity.HasMany(h => h.Releases).WithOne()
                .HasForeignKey(r => r.HoldId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(h => h.SourceLedgerEntryId).HasDatabaseName("IX_sdc_allocation_holds_source");
        });

        modelBuilder.Entity<SdcAllocationHoldReleaseRecord>(entity =>
        {
            entity.ToTable("sdc_allocation_hold_releases");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Id).HasColumnName("id");
            entity.Property(r => r.HoldId).HasColumnName("hold_id").IsRequired();
            entity.Property(r => r.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(300).IsRequired();
            entity.Property(r => r.ReleasedAtUtcUnixMs).HasColumnName("released_at_utc_unix_ms").IsRequired();
            entity.Ignore(r => r.Notes);
            entity.HasIndex(r => new { r.HoldId, r.ReleasedAtUtcUnixMs })
                .HasDatabaseName("IX_sdc_allocation_hold_releases_hold");
        });

        modelBuilder.Entity<IncomingLoanChequeRecord>(entity =>
        {
            entity.ToTable("incoming_loan_cheques");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).HasColumnName("id");
            entity.Property(c => c.BankPartyId).HasColumnName("bank_party_id").IsRequired();
            entity.Property(c => c.ChequeNumber).HasColumnName("cheque_number")
                .HasMaxLength(80).IsRequired().UseCollation("NOCASE");
            entity.Property(c => c.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(c => c.ApprovedLoanAmountCentimes).HasColumnName("approved_loan_amount_centimes").IsRequired();
            entity.Property(c => c.ReleasedLoanAmountCentimes).HasColumnName("released_loan_amount_centimes").IsRequired();
            entity.Property(c => c.ChequeAmountCentimes).HasColumnName("cheque_amount_centimes").IsRequired();
            entity.Property(c => c.BorrowerPartyId).HasColumnName("borrower_party_id").IsRequired();
            entity.Property(c => c.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(c => c.PromoterPartyId).HasColumnName("promoter_party_id");
            entity.Property(c => c.LoanReference).HasColumnName("loan_reference").HasMaxLength(120).IsRequired();
            entity.Property(c => c.ProjectReference).HasColumnName("project_reference").HasMaxLength(120);
            entity.Property(c => c.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(120);
            entity.Property(c => c.ReceivedAtUtcUnixMs).HasColumnName("received_at_utc_unix_ms").IsRequired();
            entity.Ignore(c => c.BankParty);
            entity.Ignore(c => c.CheckNumber);
            entity.Ignore(c => c.BankName);
            entity.Ignore(c => c.AmountCentimes);
            entity.Ignore(c => c.DrawerName);
            entity.Ignore(c => c.DueDate);
            entity.Ignore(c => c.Status);
            entity.Ignore(c => c.Notes);
            entity.HasMany(c => c.Events).WithOne()
                .HasForeignKey(e => e.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(c => new { c.BankPartyId, c.ChequeNumber })
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheques_bank_number");
            entity.HasIndex(c => c.OfficeFileId).HasDatabaseName("IX_incoming_loan_cheques_office_file");
        });

        modelBuilder.Entity<IncomingLoanChequeEventRecord>(entity =>
        {
            entity.ToTable("incoming_loan_cheque_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.Reference).HasColumnName("reference").HasMaxLength(160);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(e => e.SdcLedgerEntryId).HasColumnName("sdc_ledger_entry_id");
            entity.Property(e => e.TreasuryAccountId).HasColumnName("treasury_account_id");
            entity.Ignore(e => e.CheckId);
            entity.Ignore(e => e.Check);
            entity.Ignore(e => e.Detail);
            entity.HasIndex(e => new { e.ChequeId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheque_events_sequence");
            entity.HasIndex(e => e.SdcLedgerEntryId)
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheque_events_sdc_entry");
        });

        modelBuilder.Entity<OfficeDepositRecord>(entity =>
        {
            entity.ToTable("office_deposits");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).HasColumnName("id");
            entity.Property(d => d.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(d => d.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(d => d.DepositorPartyId).HasColumnName("depositor_party_id").IsRequired();
            entity.Property(d => d.RightsHolderPartyId).HasColumnName("rights_holder_party_id").IsRequired();
            entity.Property(d => d.BeneficiaryPartyId).HasColumnName("beneficiary_party_id");
            entity.Property(d => d.OriginalAmountCentimes).HasColumnName("original_amount_centimes").IsRequired();
            entity.Property(d => d.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(dt => DateToIso(dt), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(d => d.Reference).HasColumnName("reference")
                .HasMaxLength(120).IsRequired().UseCollation("NOCASE");
            entity.Property(d => d.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(d => d.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(d => d.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(d => d.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id");
            entity.Ignore(d => d.AmountCentimes);
            entity.Ignore(d => d.DepositedOn);
            entity.Ignore(d => d.BankName);
            entity.Ignore(d => d.ReceiptReference);
            entity.Ignore(d => d.TaxVerification);
            entity.Ignore(d => d.Settlement);
            entity.HasOne(d => d.TreasuryAccount).WithMany()
                .HasForeignKey(d => d.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(d => d.OfficeFile).WithMany()
                .HasForeignKey(d => d.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(d => new { d.TreasuryAccountId, d.Reference })
                .IsUnique().HasDatabaseName("UX_office_deposits_account_reference");
            entity.HasIndex(d => d.OfficeFileId).HasDatabaseName("IX_office_deposits_office_file");
        });

        modelBuilder.Entity<TaxVerificationRecord>(entity =>
        {
            entity.ToTable("tax_verifications");
            entity.HasKey(v => v.Id);
            entity.Property(v => v.Id).HasColumnName("id");
            entity.Property(v => v.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(v => v.DocumentReference).HasColumnName("document_reference")
                .HasMaxLength(160).IsRequired();
            entity.Property(v => v.DocumentDate).HasColumnName("document_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(v => v.TaxOfficePartyId).HasColumnName("tax_office_party_id").IsRequired();
            entity.Property(v => v.DocumentedDebtAmountCentimes).HasColumnName("documented_debt_amount_centimes").IsRequired();
            entity.Property(v => v.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(v => v.VerifiedAtUtcUnixMs).HasColumnName("verified_at_utc_unix_ms").IsRequired();
            entity.Ignore(v => v.Reference);
            entity.Ignore(v => v.VerifiedAmountCentimes);
            entity.Ignore(v => v.VerifiedOn);
            entity.Ignore(v => v.Status);
            entity.Ignore(v => v.CreatedAtUtcUnixMs);
            entity.HasIndex(v => v.DepositId).IsUnique().HasDatabaseName("UX_tax_verifications_deposit");
            entity.HasIndex(v => v.TaxOfficePartyId).HasDatabaseName("IX_tax_verifications_tax_office");
        });

        modelBuilder.Entity<DepositSettlementRecord>(entity =>
        {
            entity.ToTable("deposit_settlements");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).HasColumnName("id");
            entity.Property(s => s.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(s => s.TaxVerificationId).HasColumnName("tax_verification_id").IsRequired();
            entity.Property(s => s.OriginalAmountCentimes).HasColumnName("original_amount_centimes").IsRequired();
            entity.Property(s => s.TaxAmountCentimes).HasColumnName("tax_amount_centimes").IsRequired();
            entity.Property(s => s.NetAmountCentimes).HasColumnName("net_amount_centimes").IsRequired();
            entity.Property(s => s.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Ignore(s => s.Reference);
            entity.Ignore(s => s.TotalCentimes);
            entity.Ignore(s => s.SettledOn);
            entity.Ignore(s => s.Status);
            entity.Ignore(s => s.Notes);
            entity.HasMany(s => s.Cheques).WithOne(c => c.Settlement)
                .HasForeignKey(c => c.SettlementId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(s => s.DepositId).IsUnique().HasDatabaseName("UX_deposit_settlements_deposit");
            entity.HasIndex(s => s.TaxVerificationId).IsUnique().HasDatabaseName("UX_deposit_settlements_tax_verification");
        });

        modelBuilder.Entity<DepositSettlementChequeRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheques");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).HasColumnName("id");
            entity.Property(c => c.SettlementId).HasColumnName("settlement_id").IsRequired();
            entity.Property(c => c.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(c => c.PayeePartyId).HasColumnName("payee_party_id").IsRequired();
            entity.Property(c => c.ChequeType).HasColumnName("cheque_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(c => c.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(c => c.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Ignore(c => c.BankName);
            entity.Ignore(c => c.CheckNumber);
            entity.Ignore(c => c.ChequeNumber);
            entity.Ignore(c => c.Status);
            entity.HasMany(c => c.Events).WithOne(e => e.Cheque)
                .HasForeignKey(e => e.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(c => c.BatchEvents).WithOne()
                .HasForeignKey(b => b.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(c => new { c.SettlementId, c.ChequeType })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheques_settlement_type");
        });

        modelBuilder.Entity<DepositSettlementChequeEventRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheque_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(e => e.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.ChequeNumber).HasColumnName("cheque_number").HasMaxLength(80);
            entity.Property(e => e.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(
                    d => d.HasValue ? DateToIso(d.Value) : null,
                    s => string.IsNullOrEmpty(s) ? (DateOnly?)null : IsoToDate(s))
                .HasMaxLength(10);
            entity.Property(e => e.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(e => e.TreasuryLedgerEntryId).HasColumnName("treasury_ledger_entry_id");
            entity.Ignore(e => e.Detail);
            entity.HasIndex(e => new { e.ChequeId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheque_events_sequence");
        });

        modelBuilder.Entity<PromoterPaymentBatchRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batches");
            entity.HasKey(b => b.Id);
            entity.Property(b => b.Id).HasColumnName("id");
            entity.Property(b => b.PromoterPartyId).HasColumnName("promoter_party_id").IsRequired();
            entity.Property(b => b.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(b => b.PeriodStart).HasColumnName("period_start")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(b => b.PeriodEnd).HasColumnName("period_end")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(b => b.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(b => b.TotalAmountCentimes).HasColumnName("total_amount_centimes").IsRequired();
            entity.Property(b => b.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(b => b.ApprovedAtUtcUnixMs).HasColumnName("approved_at_utc_unix_ms");
            entity.Ignore(b => b.Reference);
            entity.Ignore(b => b.Title);
            entity.Ignore(b => b.Events);
            entity.HasOne(b => b.PromoterParty).WithMany()
                .HasForeignKey(b => b.PromoterPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(b => b.TreasuryAccount).WithMany()
                .HasForeignKey(b => b.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(b => b.Lines).WithOne(l => l.Batch)
                .HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(b => b.DepositNetLines).WithOne(l => l.Batch)
                .HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(b => new { b.PromoterPartyId, b.PeriodStart, b.PeriodEnd, b.CreatedAtUtcUnixMs })
                .HasDatabaseName("IX_promoter_payment_batches_promoter_period");
        });

        modelBuilder.Entity<PromoterPaymentBatchLineRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_lines");
            entity.HasKey(l => l.Id);
            entity.Property(l => l.Id).HasColumnName("id");
            entity.Property(l => l.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(l => l.AllocationEntryId).HasColumnName("allocation_entry_id").IsRequired();
            entity.Property(l => l.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(l => l.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(l => l.ClientPartyId).HasColumnName("client_party_id").IsRequired();
            entity.Property(l => l.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(l => l.SourceType).HasColumnName("source_type")
                .HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(l => l.ClientName).HasColumnName("client_name").HasMaxLength(200).IsRequired();
            entity.Property(l => l.OfficeFileReference).HasColumnName("office_file_reference").HasMaxLength(60).IsRequired();
            entity.Property(l => l.ProjectReference).HasColumnName("project_reference").HasMaxLength(120);
            entity.Property(l => l.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(120);
            entity.Property(l => l.SourceDate).HasColumnName("source_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(l => l.AllocationDate).HasColumnName("allocation_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(l => l.SourceReference).HasColumnName("source_reference").HasMaxLength(160).IsRequired();
            entity.Property(l => l.FundingReference).HasColumnName("funding_reference").HasMaxLength(160);
            entity.Property(l => l.FundingPartyName).HasColumnName("funding_party_name").HasMaxLength(200);
            entity.Property(l => l.SourceAmountCentimes).HasColumnName("source_amount_centimes").IsRequired();
            entity.Property(l => l.OriginalAllocatedAmountCentimes).HasColumnName("original_allocated_amount_centimes").IsRequired();
            entity.Property(l => l.CorrectedAmountCentimes).HasColumnName("corrected_amount_centimes").IsRequired();
            entity.Property(l => l.ReservedBeforeDraftCentimes).HasColumnName("reserved_before_draft_centimes").IsRequired();
            entity.Property(l => l.AvailableAtDraftCentimes).HasColumnName("available_at_draft_centimes").IsRequired();
            entity.Property(l => l.ProposedAmountCentimes).HasColumnName("proposed_amount_centimes").IsRequired();
            entity.Property(l => l.CorrectedAtApprovalCentimes).HasColumnName("corrected_at_approval_centimes");
            entity.Property(l => l.ReservedAtApprovalCentimes).HasColumnName("reserved_at_approval_centimes");
            entity.Property(l => l.AvailableAtApprovalCentimes).HasColumnName("available_at_approval_centimes");
            entity.Property(l => l.Decision).HasColumnName("decision")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(l => l.ReviewReason).HasColumnName("review_reason").HasMaxLength(300);
            entity.Ignore(l => l.PromoterId);
            entity.Ignore(l => l.AmountCentimes);
            entity.Ignore(l => l.Status);
            entity.Ignore(l => l.Notes);
            entity.HasMany(l => l.Events).WithOne(e => e.Line)
                .HasForeignKey(e => e.LineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(l => new { l.BatchId, l.AllocationEntryId })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_lines_batch_allocation");
            entity.HasIndex(l => l.AllocationEntryId).HasDatabaseName("IX_promoter_payment_batch_lines_allocation");
            entity.HasIndex(l => new { l.BatchId, l.Decision }).HasDatabaseName("IX_promoter_payment_batch_lines_batch_decision");
        });

        modelBuilder.Entity<PromoterPaymentBatchLineEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_line_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(e => e.LineId).HasColumnName("line_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(24).IsRequired();
            entity.Property(e => e.PreviousDecision).HasColumnName("previous_decision")
                .HasConversion<string>().HasMaxLength(24);
            entity.Property(e => e.NewDecision).HasColumnName("new_decision")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.PreviousAmountCentimes).HasColumnName("previous_amount_centimes").IsRequired();
            entity.Property(e => e.NewAmountCentimes).HasColumnName("new_amount_centimes").IsRequired();
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(300);
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Ignore(e => e.Detail);
            entity.Ignore(e => e.OccurredAtUtcUnixMs);
            entity.HasIndex(e => new { e.LineId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_line_events_sequence");
        });

        modelBuilder.Entity<PromoterPaymentBatchDepositNetLineRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_deposit_net_lines");
            entity.HasKey(l => l.Id);
            entity.Property(l => l.Id).HasColumnName("id");
            entity.Property(l => l.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(l => l.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(l => l.SettlementChequeId).HasColumnName("settlement_cheque_id").IsRequired();
            entity.Property(l => l.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(l => l.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(l => l.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(l => l.SourceDate).HasColumnName("source_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(l => l.SourceReference).HasColumnName("source_reference").HasMaxLength(160).IsRequired();
            entity.Property(l => l.FundingReference).HasColumnName("funding_reference").HasMaxLength(160);
            entity.Property(l => l.FundingPartyName).HasColumnName("funding_party_name").HasMaxLength(200);
            entity.Property(l => l.SourceAmountCentimes).HasColumnName("source_amount_centimes").IsRequired();
            entity.Property(l => l.TaxAmountCentimes).HasColumnName("tax_amount_centimes").IsRequired();
            entity.Property(l => l.NetAmountCentimes).HasColumnName("net_amount_centimes").IsRequired();
            entity.Property(l => l.AvailableAtDraftCentimes).HasColumnName("available_at_draft_centimes").IsRequired();
            entity.Property(l => l.ProposedAmountCentimes).HasColumnName("proposed_amount_centimes").IsRequired();
            entity.Property(l => l.ReservedAtApprovalCentimes).HasColumnName("reserved_at_approval_centimes");
            entity.Property(l => l.AvailableAtApprovalCentimes).HasColumnName("available_at_approval_centimes");
            entity.Property(l => l.Decision).HasColumnName("decision")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(l => l.ReviewReason).HasColumnName("review_reason").HasMaxLength(300);
            entity.Ignore(l => l.Reference);
            entity.Ignore(l => l.Status);
            entity.HasOne(l => l.OfficeFile).WithMany()
                .HasForeignKey(l => l.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(l => l.Events).WithOne(e => e.Line)
                .HasForeignKey(e => e.LineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(l => new { l.BatchId, l.SettlementChequeId })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_deposit_net_lines_batch_cheque");
            entity.HasIndex(l => l.SettlementChequeId).HasDatabaseName("IX_promoter_payment_batch_deposit_net_lines_cheque");
            entity.HasIndex(l => new { l.BatchId, l.Decision }).HasDatabaseName("IX_promoter_payment_batch_deposit_net_lines_batch_decision");
        });

        modelBuilder.Entity<PromoterPaymentBatchDepositNetLineEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_deposit_net_line_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(e => e.LineId).HasColumnName("line_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(24).IsRequired();
            entity.Property(e => e.PreviousDecision).HasColumnName("previous_decision")
                .HasConversion<string>().HasMaxLength(24);
            entity.Property(e => e.NewDecision).HasColumnName("new_decision")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.PreviousAmountCentimes).HasColumnName("previous_amount_centimes").IsRequired();
            entity.Property(e => e.NewAmountCentimes).HasColumnName("new_amount_centimes").IsRequired();
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(300);
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Ignore(e => e.Detail);
            entity.Ignore(e => e.OccurredAtUtcUnixMs);
            entity.HasIndex(e => new { e.LineId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_deposit_net_line_events_sequence");
        });

        modelBuilder.Entity<DepositSettlementChequeBatchEventRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheque_batch_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(e => e.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(40).IsRequired();
            entity.Property(e => e.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.PromoterPaymentBatchId).HasColumnName("promoter_payment_batch_id").IsRequired();
            entity.Property(e => e.PromoterPaymentBatchLineId).HasColumnName("promoter_payment_batch_line_id").IsRequired();
            entity.Property(e => e.PromoterPaymentChequeId).HasColumnName("promoter_payment_cheque_id");
            entity.Property(e => e.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Ignore(e => e.BatchId);
            entity.Ignore(e => e.Detail);
            entity.HasIndex(e => new { e.ChequeId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheque_batch_events_sequence");
        });

        modelBuilder.Entity<PromoterPaymentChequeRecord>(entity =>
        {
            entity.ToTable("promoter_payment_cheques");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).HasColumnName("id");
            entity.Property(c => c.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(c => c.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(c => c.PayeePartyId).HasColumnName("payee_party_id").IsRequired();
            entity.Property(c => c.ChequeNumber).HasColumnName("cheque_number")
                .HasMaxLength(80).IsRequired().UseCollation("NOCASE");
            entity.Property(c => c.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(d => DateToIso(d), s => IsoToDate(s))
                .HasMaxLength(10).IsRequired();
            entity.Property(c => c.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(c => c.IssuedAtUtcUnixMs).HasColumnName("issued_at_utc_unix_ms").IsRequired();
            entity.Ignore(c => c.PromoterId);
            entity.Ignore(c => c.CheckNumber);
            entity.Ignore(c => c.BankName);
            entity.Ignore(c => c.IssueDate);
            entity.Ignore(c => c.Status);
            entity.Ignore(c => c.Notes);
            entity.HasOne(c => c.TreasuryAccount).WithMany()
                .HasForeignKey(c => c.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(c => c.PayeeParty).WithMany()
                .HasForeignKey(c => c.PayeePartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(c => c.Events).WithOne(e => e.Cheque)
                .HasForeignKey(e => e.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(c => c.BatchId).IsUnique();
            entity.HasIndex(c => new { c.TreasuryAccountId, c.ChequeNumber })
                .IsUnique().HasDatabaseName("UX_promoter_payment_cheques_account_number");
        });

        modelBuilder.Entity<PromoterPaymentChequeEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_cheque_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(e => e.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(e => e.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(e => e.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(e => e.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(e => e.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(e => e.TreasuryLedgerEntryId).HasColumnName("treasury_ledger_entry_id");
            entity.Ignore(e => e.Detail);
            entity.HasIndex(e => new { e.ChequeId, e.Sequence })
                .IsUnique().HasDatabaseName("UX_promoter_payment_cheque_events_sequence");
        });

        modelBuilder.Entity<OfficeProfileRecord>(entity =>
        {
            entity.ToTable("office_profile", table =>
                table.HasCheckConstraint("CK_office_profile_single_row", "id = 'office-profile'"));
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).HasColumnName("id")
                .HasConversion(_ => "office-profile", _ => OfficeProfileRecord.SingletonId);
            entity.Property(p => p.OfficeName).HasColumnName("office_name").HasMaxLength(200).IsRequired();
            entity.Property(p => p.NotaryName).HasColumnName("notary_name").HasMaxLength(200).IsRequired();
            entity.Property(p => p.Address).HasColumnName("address").HasMaxLength(300).IsRequired();
            entity.Property(p => p.Wilaya).HasColumnName("wilaya").HasMaxLength(120).IsRequired();
            entity.Property(p => p.TaxId).HasColumnName("tax_id").HasMaxLength(80).IsRequired();
            entity.Property(p => p.UpdatedAtUtcUnixMs).HasColumnName("updated_at_utc_unix_ms").IsRequired();
            entity.Ignore(p => p.LicenseNumber);
            entity.Ignore(p => p.Phone);
            entity.Ignore(p => p.Email);
        });

        modelBuilder.Entity<AuditLogRecord>(entity =>
        {
            entity.ToTable("audit_log");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).HasColumnName("id");
            entity.Property(a => a.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(a => a.Action).HasColumnName("action").HasMaxLength(120).IsRequired();
            entity.Property(a => a.EntityType).HasColumnName("entity_type").HasMaxLength(80);
            entity.Property(a => a.EntityId).HasColumnName("entity_id").HasMaxLength(80);
            entity.Property(a => a.Detail).HasColumnName("detail").HasMaxLength(500);
            entity.Property(a => a.Outcome).HasColumnName("outcome").HasMaxLength(20).IsRequired();
            entity.Property(a => a.HttpStatus).HasColumnName("http_status");
            entity.Ignore(a => a.ActorId);
            entity.Ignore(a => a.Details);
            entity.Ignore(a => a.IpAddress);
            entity.Ignore(a => a.TimestampUtcUnixMs);
            entity.HasIndex(a => a.OccurredAtUtcUnixMs).HasDatabaseName("IX_audit_log_occurred_at");
        });

        modelBuilder.Entity<NotificationRecord>(entity =>
        {
            entity.ToTable("notifications");
            entity.HasKey(n => n.Id);
            entity.Property(n => n.Id).HasColumnName("id");
            entity.Property(n => n.Kind).HasColumnName("kind").HasMaxLength(100).IsRequired();
            entity.Property(n => n.Severity).HasColumnName("severity").HasMaxLength(20).IsRequired();
            entity.Property(n => n.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            entity.Property(n => n.Body).HasColumnName("body").HasMaxLength(1000).IsRequired();
            entity.Property(n => n.EntityType).HasColumnName("entity_type").HasMaxLength(80);
            entity.Property(n => n.EntityId).HasColumnName("entity_id").HasMaxLength(80);
            entity.Property(n => n.DedupeKey).HasColumnName("dedupe_key").HasMaxLength(200).IsRequired();
            entity.Property(n => n.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(n => n.ReadAtUtcUnixMs).HasColumnName("read_at_utc_unix_ms");
            entity.Property(n => n.DueOn).HasColumnName("due_on").HasMaxLength(20);
            entity.Ignore(n => n.Message);
            entity.Ignore(n => n.IsRead);
            entity.HasIndex(n => n.DedupeKey).IsUnique();
            entity.HasIndex(n => n.CreatedAtUtcUnixMs).HasDatabaseName("IX_notifications_created_at");
        });

        modelBuilder.Entity<DocumentTemplateRecord>(entity =>
        {
            entity.ToTable("document_templates");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).HasColumnName("id");
            entity.Property(t => t.Code).HasColumnName("code").HasMaxLength(60).IsRequired().UseCollation("NOCASE");
            entity.Property(t => t.Name).HasColumnName("name").HasMaxLength(160).IsRequired();
            entity.Property(t => t.Category).HasColumnName("category").HasMaxLength(24).IsRequired();
            entity.Property(t => t.PaperSize).HasColumnName("paper_size").HasMaxLength(10).IsRequired();
            entity.Property(t => t.Orientation).HasColumnName("orientation").HasMaxLength(20).IsRequired();
            entity.Property(t => t.BodyHtml).HasColumnName("body_html").IsRequired();
            entity.Property(t => t.IsActive).HasColumnName("is_active").IsRequired();
            entity.Property(t => t.Version).HasColumnName("version").IsRequired();
            entity.Property(t => t.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(t => t.UpdatedAtUtcUnixMs).HasColumnName("updated_at_utc_unix_ms").IsRequired();
            entity.Ignore(t => t.Description);
            entity.HasIndex(t => t.Code).IsUnique().HasDatabaseName("UX_document_templates_code");
        });

        modelBuilder.Entity<AttachmentRecord>(entity =>
        {
            entity.ToTable("attachments");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).HasColumnName("id");
            entity.Property(a => a.LinkedType).HasColumnName("linked_type").HasMaxLength(40).IsRequired();
            entity.Property(a => a.LinkedId).HasColumnName("linked_id").HasMaxLength(80).IsRequired();
            entity.Property(a => a.FileName).HasColumnName("file_name").HasMaxLength(260).IsRequired();
            entity.Property(a => a.ContentType).HasColumnName("content_type").HasMaxLength(120).IsRequired();
            entity.Property(a => a.SizeBytes).HasColumnName("size_bytes").IsRequired();
            entity.Property(a => a.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
            entity.Property(a => a.Content).HasColumnName("content").IsRequired();
            entity.Property(a => a.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Ignore(a => a.OwnerType);
            entity.Ignore(a => a.OwnerId);
            entity.Ignore(a => a.Data);
            entity.HasIndex(a => new { a.LinkedType, a.LinkedId }).HasDatabaseName("IX_attachments_linked");
        });

        modelBuilder.Entity<DocumentTemplateVersionRecord>(entity =>
        {
            entity.ToTable("document_template_versions");
            entity.HasKey(v => v.Id);
            entity.Property(v => v.Id).HasColumnName("id");
            entity.Property(v => v.TemplateId).HasColumnName("template_id").IsRequired();
            entity.Property(v => v.VersionNumber).HasColumnName("version_number").IsRequired();
            entity.Property(v => v.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
            entity.Property(v => v.DocumentType).HasColumnName("document_type").HasMaxLength(40).IsRequired();
            entity.Property(v => v.Title).HasColumnName("title").HasMaxLength(160).IsRequired();
            entity.Property(v => v.PaperSize).HasColumnName("paper_size").HasMaxLength(10).IsRequired();
            entity.Property(v => v.Orientation).HasColumnName("orientation").HasMaxLength(20).IsRequired();
            entity.Property(v => v.ComponentsJson).HasColumnName("components_json").IsRequired();
            entity.Property(v => v.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(v => v.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(v => v.ApprovedAtUtcUnixMs).HasColumnName("approved_at_utc_unix_ms");
            entity.HasOne(v => v.Template).WithMany().HasForeignKey(v => v.TemplateId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(v => new { v.TemplateId, v.VersionNumber })
                .IsUnique().HasDatabaseName("UX_document_template_versions_template_ver");
        });

        modelBuilder.Entity<IssuedDocumentRecord>(entity =>
        {
            entity.ToTable("issued_documents");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).HasColumnName("id");
            entity.Property(d => d.DocumentNumber).HasColumnName("document_number").HasMaxLength(60).IsRequired();
            entity.Property(d => d.DocumentType).HasColumnName("document_type").HasMaxLength(40).IsRequired();
            entity.Property(d => d.TemplateId).HasColumnName("template_id").IsRequired();
            entity.Property(d => d.TemplateVersionId).HasColumnName("template_version_id").IsRequired();
            entity.Property(d => d.SourceEntityType).HasColumnName("source_entity_type").HasMaxLength(40).IsRequired();
            entity.Property(d => d.SourceEntityId).HasColumnName("source_entity_id").HasMaxLength(80).IsRequired();
            entity.Property(d => d.AccountCode).HasColumnName("account_code").HasMaxLength(10);
            entity.Property(d => d.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(120);
            entity.Property(d => d.PdfBytes).HasColumnName("pdf_bytes").IsRequired();
            entity.Property(d => d.SizeBytes).HasColumnName("size_bytes").IsRequired();
            entity.Property(d => d.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
            entity.Property(d => d.DataSnapshotJson).HasColumnName("data_snapshot_json").IsRequired();
            entity.Property(d => d.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
            entity.Property(d => d.RevisesDocumentId).HasColumnName("revises_document_id");
            entity.Property(d => d.RevisionReason).HasColumnName("revision_reason").HasMaxLength(500);
            entity.Property(d => d.IssuedAtUtcUnixMs).HasColumnName("issued_at_utc_unix_ms").IsRequired();
            entity.HasOne(d => d.Template).WithMany().HasForeignKey(d => d.TemplateId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(d => d.TemplateVersion).WithMany().HasForeignKey(d => d.TemplateVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(d => d.RevisesDocument).WithMany(d => d.Revisions).HasForeignKey(d => d.RevisesDocumentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(d => d.DocumentNumber).IsUnique().HasDatabaseName("UX_issued_documents_number");
            entity.HasIndex(d => d.IdempotencyKey)
                .IsUnique().HasFilter("idempotency_key IS NOT NULL")
                .HasDatabaseName("UX_issued_documents_idempotency_key");
            entity.HasIndex(d => new { d.DocumentType, d.IssuedAtUtcUnixMs })
                .HasDatabaseName("IX_issued_documents_type_issued_at");
        });

        modelBuilder.Entity<DocumentEventRecord>(entity =>
        {
            entity.ToTable("document_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.IssuedDocumentId).HasColumnName("issued_document_id");
            entity.Property(e => e.TemplateVersionId).HasColumnName("template_version_id");
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Detail).HasColumnName("detail").HasMaxLength(500);
            entity.Property(e => e.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.HasOne(e => e.IssuedDocument).WithMany(d => d.Events).HasForeignKey(e => e.IssuedDocumentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.TemplateVersion).WithMany().HasForeignKey(e => e.TemplateVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.IssuedDocumentId, e.OccurredAtUtcUnixMs })
                .HasDatabaseName("IX_document_events_issued_doc");
        });
    }
}

// Document template version and official issued document EF Core record definitions (schema v21)

public sealed class DocumentTemplateVersionRecord
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public DocumentTemplateRecord? Template { get; set; }
    public int VersionNumber { get; set; }
    public string Status { get; set; } = "Draft";
    public string DocumentType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string PaperSize { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public string ComponentsJson { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ApprovedAtUtcUnixMs { get; set; }
}

public sealed class IssuedDocumentRecord
{
    public Guid Id { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string DocumentType { get; set; } = string.Empty;
    public Guid TemplateId { get; set; }
    public DocumentTemplateRecord? Template { get; set; }
    public Guid TemplateVersionId { get; set; }
    public DocumentTemplateVersionRecord? TemplateVersion { get; set; }
    public string SourceEntityType { get; set; } = string.Empty;
    public string SourceEntityId { get; set; } = string.Empty;
    public string? AccountCode { get; set; }
    public string? IdempotencyKey { get; set; }
    public byte[] PdfBytes { get; set; } = Array.Empty<byte>();
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string DataSnapshotJson { get; set; } = string.Empty;
    public string Status { get; set; } = "Issued";
    public Guid? RevisesDocumentId { get; set; }
    public IssuedDocumentRecord? RevisesDocument { get; set; }
    public string? RevisionReason { get; set; }
    public long IssuedAtUtcUnixMs { get; set; }
    public ICollection<IssuedDocumentRecord> Revisions { get; set; } = new List<IssuedDocumentRecord>();
    public ICollection<DocumentEventRecord> Events { get; set; } = new List<DocumentEventRecord>();
}

public sealed class DocumentEventRecord
{
    public Guid Id { get; set; }
    public Guid? IssuedDocumentId { get; set; }
    public IssuedDocumentRecord? IssuedDocument { get; set; }
    public Guid? TemplateVersionId { get; set; }
    public DocumentTemplateVersionRecord? TemplateVersion { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
}
