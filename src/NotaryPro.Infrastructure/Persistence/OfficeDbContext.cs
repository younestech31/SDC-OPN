using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// EF Core schema for the encrypted local database. Column names are explicit
/// because SQLite CHECK constraints refer to the physical SQL column names.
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
    public DbSet<AttachmentRecord> AttachmentRecords => Set<AttachmentRecord>();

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
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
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
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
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
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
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
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(statement => statement.PeriodEnd).HasColumnName("period_end")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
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
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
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

        modelBuilder.Entity<PartyRecord>(entity =>
        {
            entity.ToTable("parties", table =>
                table.HasCheckConstraint("CK_parties_display_name", "length(trim(display_name)) > 0"));
            entity.HasKey(party => party.Id);
            entity.Property(party => party.Id).HasColumnName("id");
            entity.Property(party => party.DisplayName).HasColumnName("display_name")
                .HasMaxLength(180).IsRequired().UseCollation("NOCASE");
            entity.Property(party => party.PartyType).HasColumnName("party_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(party => party.Notes).HasColumnName("notes").HasMaxLength(300);
            entity.Property(party => party.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(party => party.DisplayName).HasDatabaseName("IX_parties_display_name");
            entity.HasMany(party => party.ClientLedgerEntries).WithOne(entry => entry.Party)
                .HasForeignKey(entry => entry.PartyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PartyFileRoleRecord>(entity =>
        {
            entity.ToTable("party_file_roles", table =>
                table.HasCheckConstraint("CK_party_file_roles_role", "role IN ('Client', 'Depositor', 'RightsHolder', 'Beneficiary', 'Promoter', 'Bank', 'TaxCollector', 'Other')"));
            entity.HasKey(role => role.Id);
            entity.Property(role => role.Id).HasColumnName("id");
            entity.Property(role => role.PartyId).HasColumnName("party_id").IsRequired();
            entity.Property(role => role.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(role => role.Role).HasColumnName("role")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(role => role.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasOne(role => role.Party).WithMany(party => party.FileRoles)
                .HasForeignKey(role => role.PartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(role => role.OfficeFile).WithMany(file => file.PartyFileRoles)
                .HasForeignKey(role => role.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(role => new { role.PartyId, role.OfficeFileId, role.Role })
                .IsUnique().HasDatabaseName("UX_party_file_roles_party_file_role");
            entity.HasIndex(role => role.OfficeFileId).HasDatabaseName("IX_party_file_roles_file");
        });

        modelBuilder.Entity<SdcClientLedgerEntryRecord>(entity =>
        {
            entity.ToTable("sdc_client_ledger_entries", table =>
            {
                table.HasCheckConstraint("CK_sdc_client_ledger_entries_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_sdc_client_ledger_entries_type", "entry_type IN ('Allocation', 'Payment', 'Correction')");
                table.HasCheckConstraint("CK_sdc_client_ledger_entries_direction", "direction IN ('Receipt', 'Disbursement')");
                table.HasCheckConstraint(
                    "CK_sdc_client_ledger_entries_shape",
                    "(entry_type = 'Allocation' AND direction = 'Receipt' AND reverses_entry_id IS NULL) OR " +
                    "(entry_type = 'Payment' AND direction = 'Disbursement' AND reverses_entry_id IS NULL) OR " +
                    "(entry_type = 'Correction' AND reverses_entry_id IS NOT NULL)");
            });
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).HasColumnName("id");
            entity.Property(entry => entry.PartyId).HasColumnName("party_id").IsRequired();
            entity.Property(entry => entry.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(entry => entry.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(entry => entry.EntryType).HasColumnName("entry_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.Direction).HasColumnName("direction")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(entry => entry.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(entry => entry.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(entry => entry.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(entry => entry.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(entry => entry.ReversesEntryId).HasColumnName("reverses_entry_id");

            entity.HasOne(entry => entry.Party).WithMany(party => party.ClientLedgerEntries)
                .HasForeignKey(entry => entry.PartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.TreasuryAccount).WithMany(account => account.SdcClientLedgerEntries)
                .HasForeignKey(entry => entry.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.SourceLedgerEntry).WithMany(source => source.SdcClientLedgerEntries)
                .HasForeignKey(entry => new { entry.SourceLedgerEntryId, entry.TreasuryAccountId })
                .HasPrincipalKey(source => new { source.Id, source.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SdcClientLedgerEntryRecord>().WithMany()
                .HasForeignKey(entry => entry.ReversesEntryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.Context).WithOne(context => context.LedgerEntry)
                .HasForeignKey<SdcClientLedgerContextRecord>(context => context.LedgerEntryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(entry => new { entry.PartyId, entry.OccurredOn, entry.RecordedAtUtcUnixMs })
                .HasDatabaseName("IX_sdc_client_ledger_entries_party_date");
            entity.HasIndex(entry => entry.SourceLedgerEntryId)
                .HasDatabaseName("IX_sdc_client_ledger_entries_source");
            entity.HasIndex(entry => entry.ReversesEntryId)
                .HasDatabaseName("IX_sdc_client_ledger_entries_reverses");
        });

        modelBuilder.Entity<SdcClientLedgerContextRecord>(entity =>
        {
            entity.ToTable("sdc_client_ledger_contexts", table =>
            {
                table.HasCheckConstraint("CK_sdc_client_ledger_contexts_project_reference", "project_reference IS NULL OR length(trim(project_reference)) > 0");
                table.HasCheckConstraint("CK_sdc_client_ledger_contexts_property_reference", "property_unit_reference IS NULL OR length(trim(property_unit_reference)) > 0");
            });
            entity.HasKey(context => context.LedgerEntryId);
            entity.Property(context => context.LedgerEntryId).HasColumnName("ledger_entry_id");
            entity.Property(context => context.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(context => context.PromoterPartyId).HasColumnName("promoter_party_id");
            entity.Property(context => context.RightsHolderPartyId).HasColumnName("rights_holder_party_id");
            entity.Property(context => context.ProjectReference).HasColumnName("project_reference").HasMaxLength(80);
            entity.Property(context => context.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(80);
            entity.HasOne(context => context.OfficeFile).WithMany()
                .HasForeignKey(context => context.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(context => context.PromoterParty).WithMany()
                .HasForeignKey(context => context.PromoterPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(context => context.RightsHolderParty).WithMany()
                .HasForeignKey(context => context.RightsHolderPartyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PromoterPaymentBatchRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batches", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_batches_period", "period_end >= period_start");
                table.HasCheckConstraint(
                    "CK_promoter_payment_batches_approval",
                    "(status = 'Approved' AND total_amount_centimes > 0 AND approved_at_utc_unix_ms IS NOT NULL) OR " +
                    "(status <> 'Approved' AND approved_at_utc_unix_ms IS NULL)");
            });
            entity.HasKey(batch => batch.Id);
            entity.Property(batch => batch.Id).HasColumnName("id");
            entity.Property(batch => batch.PromoterPartyId).HasColumnName("promoter_party_id").IsRequired();
            entity.Property(batch => batch.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(batch => batch.PeriodStart).HasColumnName("period_start")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(batch => batch.PeriodEnd).HasColumnName("period_end")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(batch => batch.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(batch => batch.TotalAmountCentimes).HasColumnName("total_amount_centimes").IsRequired();
            entity.Property(batch => batch.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(batch => batch.ApprovedAtUtcUnixMs).HasColumnName("approved_at_utc_unix_ms");
            entity.HasOne(batch => batch.PromoterParty).WithMany()
                .HasForeignKey(batch => batch.PromoterPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(batch => batch.TreasuryAccount).WithMany()
                .HasForeignKey(batch => batch.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(batch => new { batch.PromoterPartyId, batch.PeriodStart, batch.PeriodEnd, batch.CreatedAtUtcUnixMs })
                .HasDatabaseName("IX_promoter_payment_batches_promoter_period");
        });

        modelBuilder.Entity<PromoterPaymentBatchLineRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_lines", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_batch_lines_source_type",
                    "source_type IN ('BankLoanAllocation', 'ClientReceiptAllocation')");
                table.HasCheckConstraint("CK_promoter_payment_batch_lines_amounts",
                    "source_amount_centimes > 0 AND original_allocated_amount_centimes > 0 AND corrected_amount_centimes >= 0 " +
                    "AND reserved_before_draft_centimes >= 0 AND available_at_draft_centimes > 0 " +
                    "AND proposed_amount_centimes > 0 AND proposed_amount_centimes <= available_at_draft_centimes");
                table.HasCheckConstraint("CK_promoter_payment_batch_lines_review",
                    "(decision = 'Included' AND (proposed_amount_centimes = available_at_draft_centimes OR COALESCE(length(trim(review_reason)), 0) > 0)) " +
                    "OR (decision IN ('Excluded', 'Deferred') AND COALESCE(length(trim(review_reason)), 0) > 0)");
            });
            entity.HasKey(line => line.Id);
            entity.Property(line => line.Id).HasColumnName("id");
            entity.Property(line => line.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(line => line.AllocationEntryId).HasColumnName("allocation_entry_id").IsRequired();
            entity.Property(line => line.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(line => line.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(line => line.ClientPartyId).HasColumnName("client_party_id").IsRequired();
            entity.Property(line => line.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(line => line.SourceType).HasColumnName("source_type")
                .HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(line => line.ClientName).HasColumnName("client_name").HasMaxLength(180).IsRequired();
            entity.Property(line => line.OfficeFileReference).HasColumnName("office_file_reference").HasMaxLength(40).IsRequired();
            entity.Property(line => line.ProjectReference).HasColumnName("project_reference").HasMaxLength(120);
            entity.Property(line => line.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(120);
            entity.Property(line => line.SourceDate).HasColumnName("source_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(line => line.AllocationDate).HasColumnName("allocation_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(line => line.SourceReference).HasColumnName("source_reference").HasMaxLength(160).IsRequired();
            entity.Property(line => line.FundingReference).HasColumnName("funding_reference").HasMaxLength(160);
            entity.Property(line => line.FundingPartyName).HasColumnName("funding_party_name").HasMaxLength(180);
            entity.Property(line => line.SourceAmountCentimes).HasColumnName("source_amount_centimes").IsRequired();
            entity.Property(line => line.OriginalAllocatedAmountCentimes).HasColumnName("original_allocated_amount_centimes").IsRequired();
            entity.Property(line => line.CorrectedAmountCentimes).HasColumnName("corrected_amount_centimes").IsRequired();
            entity.Property(line => line.ReservedBeforeDraftCentimes).HasColumnName("reserved_before_draft_centimes").IsRequired();
            entity.Property(line => line.AvailableAtDraftCentimes).HasColumnName("available_at_draft_centimes").IsRequired();
            entity.Property(line => line.ProposedAmountCentimes).HasColumnName("proposed_amount_centimes").IsRequired();
            entity.Property(line => line.CorrectedAtApprovalCentimes).HasColumnName("corrected_at_approval_centimes");
            entity.Property(line => line.ReservedAtApprovalCentimes).HasColumnName("reserved_at_approval_centimes");
            entity.Property(line => line.AvailableAtApprovalCentimes).HasColumnName("available_at_approval_centimes");
            entity.Property(line => line.Decision).HasColumnName("decision")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(line => line.ReviewReason).HasColumnName("review_reason").HasMaxLength(300);
            entity.HasOne(line => line.Batch).WithMany(batch => batch.Lines)
                .HasForeignKey(line => line.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.AllocationEntry).WithMany()
                .HasForeignKey(line => line.AllocationEntryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.SourceLedgerEntry).WithMany()
                .HasForeignKey(line => new { line.SourceLedgerEntryId, line.TreasuryAccountId })
                .HasPrincipalKey(source => new { source.Id, source.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.TreasuryAccount).WithMany()
                .HasForeignKey(line => line.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.ClientParty).WithMany()
                .HasForeignKey(line => line.ClientPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(line => line.OfficeFile).WithMany()
                .HasForeignKey(line => line.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(line => new { line.BatchId, line.AllocationEntryId })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_lines_batch_allocation");
            entity.HasIndex(line => line.AllocationEntryId)
                .HasDatabaseName("IX_promoter_payment_batch_lines_allocation");
            entity.HasIndex(line => new { line.BatchId, line.Decision })
                .HasDatabaseName("IX_promoter_payment_batch_lines_batch_decision");
        });

        modelBuilder.Entity<PromoterPaymentBatchLineEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_line_events", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_batch_line_events_sequence", "sequence > 0");
                table.HasCheckConstraint("CK_promoter_payment_batch_line_events_amounts",
                    "previous_amount_centimes > 0 AND new_amount_centimes > 0");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(item => item.LineId).HasColumnName("line_id").IsRequired();
            entity.Property(item => item.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(item => item.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.PreviousDecision).HasColumnName("previous_decision")
                .HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.NewDecision).HasColumnName("new_decision")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.PreviousAmountCentimes).HasColumnName("previous_amount_centimes").IsRequired();
            entity.Property(item => item.NewAmountCentimes).HasColumnName("new_amount_centimes").IsRequired();
            entity.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(300);
            entity.Property(item => item.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.HasOne(item => item.Batch).WithMany()
                .HasForeignKey(item => item.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Line).WithMany(line => line.Events)
                .HasForeignKey(item => item.LineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.LineId, item.Sequence })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_line_events_sequence");
        });


        modelBuilder.Entity<PromoterPaymentBatchDepositNetLineRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_deposit_net_lines", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_batch_deposit_net_lines_amounts",
                    "source_amount_centimes > 0 AND tax_amount_centimes >= 0 AND net_amount_centimes > 0 " +
                    "AND source_amount_centimes = tax_amount_centimes + net_amount_centimes " +
                    "AND available_at_draft_centimes = net_amount_centimes " +
                    "AND proposed_amount_centimes = net_amount_centimes");
                table.HasCheckConstraint("CK_promoter_payment_batch_deposit_net_lines_approval",
                    "(reserved_at_approval_centimes IS NULL AND available_at_approval_centimes IS NULL) " +
                    "OR (reserved_at_approval_centimes = 0 AND available_at_approval_centimes = net_amount_centimes)");
                table.HasCheckConstraint("CK_promoter_payment_batch_deposit_net_lines_review",
                    "(decision = 'Included' AND proposed_amount_centimes = net_amount_centimes) " +
                    "OR (decision IN ('Excluded', 'Deferred') AND COALESCE(length(trim(review_reason)), 0) > 0)");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(item => item.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(item => item.SettlementChequeId).HasColumnName("settlement_cheque_id").IsRequired();
            entity.Property(item => item.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(item => item.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(item => item.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(item => item.SourceDate).HasColumnName("source_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(item => item.SourceReference).HasColumnName("source_reference").HasMaxLength(120).IsRequired();
            entity.Property(item => item.FundingReference).HasColumnName("funding_reference").HasMaxLength(160);
            entity.Property(item => item.FundingPartyName).HasColumnName("funding_party_name").HasMaxLength(180);
            entity.Property(item => item.SourceAmountCentimes).HasColumnName("source_amount_centimes").IsRequired();
            entity.Property(item => item.TaxAmountCentimes).HasColumnName("tax_amount_centimes").IsRequired();
            entity.Property(item => item.NetAmountCentimes).HasColumnName("net_amount_centimes").IsRequired();
            entity.Property(item => item.AvailableAtDraftCentimes).HasColumnName("available_at_draft_centimes").IsRequired();
            entity.Property(item => item.ProposedAmountCentimes).HasColumnName("proposed_amount_centimes").IsRequired();
            entity.Property(item => item.ReservedAtApprovalCentimes).HasColumnName("reserved_at_approval_centimes");
            entity.Property(item => item.AvailableAtApprovalCentimes).HasColumnName("available_at_approval_centimes");
            entity.Property(item => item.Decision).HasColumnName("decision")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.ReviewReason).HasColumnName("review_reason").HasMaxLength(300);
            entity.HasOne(item => item.Batch).WithMany(batch => batch.DepositNetLines)
                .HasForeignKey(item => item.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Deposit).WithMany()
                .HasForeignKey(item => item.DepositId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.SettlementCheque).WithMany(cheque => cheque.PromoterPaymentBatchLines)
                .HasForeignKey(item => new { item.SettlementChequeId, item.TreasuryAccountId })
                .HasPrincipalKey(cheque => new { cheque.Id, cheque.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.SourceLedgerEntry).WithMany()
                .HasForeignKey(item => new { item.SourceLedgerEntryId, item.TreasuryAccountId })
                .HasPrincipalKey(source => new { source.Id, source.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.TreasuryAccount).WithMany()
                .HasForeignKey(item => item.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.OfficeFile).WithMany()
                .HasForeignKey(item => item.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.BatchId, item.SettlementChequeId })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_deposit_net_lines_batch_cheque");
            entity.HasIndex(item => item.SettlementChequeId)
                .HasDatabaseName("IX_promoter_payment_batch_deposit_net_lines_cheque");
            entity.HasIndex(item => new { item.BatchId, item.Decision })
                .HasDatabaseName("IX_promoter_payment_batch_deposit_net_lines_batch_decision");
        });

        modelBuilder.Entity<PromoterPaymentBatchDepositNetLineEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_batch_deposit_net_line_events", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_batch_deposit_net_line_events_sequence", "sequence > 0");
                table.HasCheckConstraint("CK_promoter_payment_batch_deposit_net_line_events_amounts",
                    "previous_amount_centimes > 0 AND new_amount_centimes > 0");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(item => item.LineId).HasColumnName("line_id").IsRequired();
            entity.Property(item => item.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(item => item.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.PreviousDecision).HasColumnName("previous_decision")
                .HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.NewDecision).HasColumnName("new_decision")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.PreviousAmountCentimes).HasColumnName("previous_amount_centimes").IsRequired();
            entity.Property(item => item.NewAmountCentimes).HasColumnName("new_amount_centimes").IsRequired();
            entity.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(300);
            entity.Property(item => item.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.HasOne(item => item.Batch).WithMany()
                .HasForeignKey(item => item.BatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Line).WithMany(line => line.Events)
                .HasForeignKey(item => item.LineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.LineId, item.Sequence })
                .IsUnique().HasDatabaseName("UX_promoter_payment_batch_deposit_net_line_events_sequence");
        });

        modelBuilder.Entity<PromoterPaymentChequeRecord>(entity =>
        {
            entity.ToTable("promoter_payment_cheques", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_cheques_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_promoter_payment_cheques_number", "length(trim(cheque_number)) > 0");
                table.HasCheckConstraint("CK_promoter_payment_cheques_date", "length(cheque_date) = 10");
            });
            entity.HasKey(cheque => cheque.Id);
            entity.Property(cheque => cheque.Id).HasColumnName("id");
            entity.Property(cheque => cheque.BatchId).HasColumnName("batch_id").IsRequired();
            entity.Property(cheque => cheque.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(cheque => cheque.PayeePartyId).HasColumnName("payee_party_id").IsRequired();
            entity.Property(cheque => cheque.ChequeNumber).HasColumnName("cheque_number")
                .HasMaxLength(40).UseCollation("NOCASE").IsRequired();
            entity.Property(cheque => cheque.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(cheque => cheque.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(cheque => cheque.IssuedAtUtcUnixMs).HasColumnName("issued_at_utc_unix_ms").IsRequired();
            entity.HasOne(cheque => cheque.Batch).WithOne()
                .HasForeignKey<PromoterPaymentChequeRecord>(cheque => cheque.BatchId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.TreasuryAccount).WithMany()
                .HasForeignKey(cheque => cheque.TreasuryAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.PayeeParty).WithMany()
                .HasForeignKey(cheque => cheque.PayeePartyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(cheque => cheque.BatchId).IsUnique()
                .HasDatabaseName("UX_promoter_payment_cheques_batch");
            entity.HasIndex(cheque => new { cheque.TreasuryAccountId, cheque.ChequeNumber }).IsUnique()
                .HasDatabaseName("UX_promoter_payment_cheques_account_number");
            entity.HasMany(cheque => cheque.Events).WithOne(item => item.Cheque)
                .HasForeignKey(item => item.ChequeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PromoterPaymentChequeEventRecord>(entity =>
        {
            entity.ToTable("promoter_payment_cheque_events", table =>
            {
                table.HasCheckConstraint("CK_promoter_payment_cheque_events_sequence", "sequence > 0");
                table.HasCheckConstraint("CK_promoter_payment_cheque_events_type", "event_type IN ('Issued', 'Delivered', 'Cleared', 'Returned', 'Rejected', 'Cancelled')");
                table.HasCheckConstraint("CK_promoter_payment_cheque_events_payload",
                    "(event_type = 'Issued' AND evidence_reference IS NULL AND notes IS NULL AND treasury_ledger_entry_id IS NULL) OR (event_type = 'Delivered' AND COALESCE(length(trim(evidence_reference)), 0) > 0 AND treasury_ledger_entry_id IS NULL) OR (event_type = 'Cleared' AND COALESCE(length(trim(evidence_reference)), 0) > 0 AND treasury_ledger_entry_id IS NOT NULL) OR (event_type IN ('Returned', 'Rejected', 'Cancelled') AND COALESCE(length(trim(notes)), 0) > 0 AND treasury_ledger_entry_id IS NULL)");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(item => item.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(item => item.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(item => item.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(item => item.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(300);
            entity.Property(item => item.TreasuryLedgerEntryId).HasColumnName("treasury_ledger_entry_id");
            entity.HasOne(item => item.TreasuryAccount).WithMany()
                .HasForeignKey(item => item.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.TreasuryLedgerEntry).WithMany()
                .HasForeignKey(item => new { item.TreasuryLedgerEntryId, item.TreasuryAccountId })
                .HasPrincipalKey(entry => new { entry.Id, entry.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.ChequeId, item.Sequence }).IsUnique()
                .HasDatabaseName("UX_promoter_payment_cheque_events_sequence");
            entity.HasIndex(item => item.TreasuryLedgerEntryId).IsUnique()
                .HasFilter("treasury_ledger_entry_id IS NOT NULL")
                .HasDatabaseName("UX_promoter_payment_cheque_events_ledger_entry");
        });

        modelBuilder.Entity<OfficeProfileRecord>(entity =>
        {
            entity.ToTable("office_profile", table =>
                table.HasCheckConstraint("CK_office_profile_single_row", "id = 'office-profile'"));
            entity.HasKey(profile => profile.Id);
            entity.Property(profile => profile.Id).HasColumnName("id").HasMaxLength(40);
            entity.Property(profile => profile.OfficeName).HasColumnName("office_name").HasMaxLength(160).IsRequired();
            entity.Property(profile => profile.NotaryName).HasColumnName("notary_name").HasMaxLength(160).IsRequired();
            entity.Property(profile => profile.Address).HasColumnName("address").HasMaxLength(300).IsRequired();
            entity.Property(profile => profile.Wilaya).HasColumnName("wilaya").HasMaxLength(80).IsRequired();
            entity.Property(profile => profile.TaxId).HasColumnName("tax_id").HasMaxLength(60).IsRequired();
            entity.Property(profile => profile.UpdatedAtUtcUnixMs).HasColumnName("updated_at_utc_unix_ms").IsRequired();
        });

        modelBuilder.Entity<AuditLogRecord>(entity =>
        {
            entity.ToTable("audit_log", table =>
            {
                table.HasCheckConstraint("CK_audit_log_action", "length(trim(action)) > 0");
                table.HasCheckConstraint("CK_audit_log_outcome", "outcome IN ('Success', 'Failure')");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.Action).HasColumnName("action").HasMaxLength(240).IsRequired();
            entity.Property(item => item.EntityType).HasColumnName("entity_type").HasMaxLength(80);
            entity.Property(item => item.EntityId).HasColumnName("entity_id").HasMaxLength(80);
            entity.Property(item => item.Detail).HasColumnName("detail").HasMaxLength(500);
            entity.Property(item => item.Outcome).HasColumnName("outcome").HasMaxLength(16).IsRequired();
            entity.Property(item => item.HttpStatus).HasColumnName("http_status");
            entity.HasIndex(item => item.OccurredAtUtcUnixMs)
                .HasDatabaseName("IX_audit_log_occurred_at");
        });

        modelBuilder.Entity<NotificationRecord>(entity =>
        {
            entity.ToTable("notifications", table =>
            {
                table.HasCheckConstraint("CK_notifications_severity", "severity IN ('Info', 'Warning', 'Critical')");
                table.HasCheckConstraint("CK_notifications_kind", "length(trim(kind)) > 0");
                table.HasCheckConstraint("CK_notifications_title", "length(trim(title)) > 0");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Kind).HasColumnName("kind").HasMaxLength(80).IsRequired();
            entity.Property(item => item.Severity).HasColumnName("severity").HasMaxLength(16).IsRequired();
            entity.Property(item => item.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            entity.Property(item => item.Body).HasColumnName("body").HasMaxLength(1000).IsRequired();
            entity.Property(item => item.EntityType).HasColumnName("entity_type").HasMaxLength(80);
            entity.Property(item => item.EntityId).HasColumnName("entity_id").HasMaxLength(80);
            entity.Property(item => item.DedupeKey).HasColumnName("dedupe_key").HasMaxLength(160).IsRequired();
            entity.Property(item => item.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.ReadAtUtcUnixMs).HasColumnName("read_at_utc_unix_ms");
            entity.Property(item => item.DueOn).HasColumnName("due_on").HasMaxLength(10);
            entity.HasIndex(item => item.DedupeKey).IsUnique().HasDatabaseName("UX_notifications_dedupe_key");
            entity.HasIndex(item => item.CreatedAtUtcUnixMs).HasDatabaseName("IX_notifications_created_at");
        });

        modelBuilder.Entity<DocumentTemplateRecord>(entity =>
        {
            entity.ToTable("document_templates", table =>
            {
                table.HasCheckConstraint("CK_document_templates_category",
                    "category IN ('Statement', 'Letter', 'Report', 'Notice', 'Form')");
                table.HasCheckConstraint("CK_document_templates_paper",
                    "paper_size IN ('A4', 'A5')");
                table.HasCheckConstraint("CK_document_templates_orientation",
                    "orientation IN ('Portrait', 'Landscape')");
                table.HasCheckConstraint("CK_document_templates_version", "version > 0");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Code).HasColumnName("code").HasMaxLength(80).IsRequired();
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(160).IsRequired();
            entity.Property(item => item.Category).HasColumnName("category").HasMaxLength(20).IsRequired();
            entity.Property(item => item.PaperSize).HasColumnName("paper_size").HasMaxLength(10).IsRequired();
            entity.Property(item => item.Orientation).HasColumnName("orientation").HasMaxLength(10).IsRequired();
            entity.Property(item => item.BodyHtml).HasColumnName("body_html").IsRequired();
            entity.Property(item => item.IsActive).HasColumnName("is_active").IsRequired();
            entity.Property(item => item.Version).HasColumnName("version").IsRequired();
            entity.Property(item => item.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.UpdatedAtUtcUnixMs).HasColumnName("updated_at_utc_unix_ms").IsRequired();
            entity.HasIndex(item => item.Code).IsUnique().HasDatabaseName("UX_document_templates_code");
        });

        modelBuilder.Entity<AttachmentRecord>(entity =>
        {
            entity.ToTable("attachments", table =>
            {
                table.HasCheckConstraint("CK_attachments_size", "size_bytes > 0 AND size_bytes <= 26214400");
                table.HasCheckConstraint("CK_attachments_linked_type",
                    "linked_type IN ('party', 'file', 'movement', 'loan_cheque', 'deposit', 'promoter_batch', 'promoter_cheque', 'document')");
                table.HasCheckConstraint("CK_attachments_file_name", "length(trim(file_name)) > 0");
                table.HasCheckConstraint("CK_attachments_sha256", "length(sha256) = 64");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.LinkedType).HasColumnName("linked_type").HasMaxLength(30).IsRequired();
            entity.Property(item => item.LinkedId).HasColumnName("linked_id").HasMaxLength(80).IsRequired();
            entity.Property(item => item.FileName).HasColumnName("file_name").HasMaxLength(120).IsRequired();
            entity.Property(item => item.ContentType).HasColumnName("content_type").HasMaxLength(80).IsRequired();
            entity.Property(item => item.SizeBytes).HasColumnName("size_bytes").IsRequired();
            entity.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
            entity.Property(item => item.Content).HasColumnName("content").IsRequired();
            entity.Property(item => item.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(item => new { item.LinkedType, item.LinkedId })
                .HasDatabaseName("IX_attachments_linked");
        });

        modelBuilder.Entity<DepositSettlementRecord>(entity =>
        {
            entity.ToTable("deposit_settlements", table =>
            {
                table.HasCheckConstraint(
                    "CK_deposit_settlements_amounts",
                    "original_amount_centimes > 0 AND tax_amount_centimes >= 0 AND net_amount_centimes >= 0 AND original_amount_centimes = tax_amount_centimes + net_amount_centimes");
            });
            entity.HasKey(settlement => settlement.Id);
            entity.Property(settlement => settlement.Id).HasColumnName("id");
            entity.Property(settlement => settlement.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(settlement => settlement.TaxVerificationId).HasColumnName("tax_verification_id").IsRequired();
            entity.Property(settlement => settlement.OriginalAmountCentimes).HasColumnName("original_amount_centimes").IsRequired();
            entity.Property(settlement => settlement.TaxAmountCentimes).HasColumnName("tax_amount_centimes").IsRequired();
            entity.Property(settlement => settlement.NetAmountCentimes).HasColumnName("net_amount_centimes").IsRequired();
            entity.Property(settlement => settlement.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasOne(settlement => settlement.Deposit).WithOne(deposit => deposit.Settlement)
                .HasForeignKey<DepositSettlementRecord>(settlement => settlement.DepositId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(settlement => settlement.TaxVerification).WithOne(verification => verification.Settlement)
                .HasForeignKey<DepositSettlementRecord>(settlement => settlement.TaxVerificationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(settlement => settlement.DepositId)
                .IsUnique().HasDatabaseName("UX_deposit_settlements_deposit");
            entity.HasIndex(settlement => settlement.TaxVerificationId)
                .IsUnique().HasDatabaseName("UX_deposit_settlements_tax_verification");
        });

        modelBuilder.Entity<DepositSettlementChequeRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheques", table =>
            {
                table.HasCheckConstraint("CK_deposit_settlement_cheques_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_deposit_settlement_cheques_type", "cheque_type IN ('Tax', 'Net')");
            });
            entity.HasKey(cheque => cheque.Id);
            entity.Property(cheque => cheque.Id).HasColumnName("id");
            entity.Property(cheque => cheque.SettlementId).HasColumnName("settlement_id").IsRequired();
            entity.Property(cheque => cheque.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(cheque => cheque.PayeePartyId).HasColumnName("payee_party_id").IsRequired();
            entity.Property(cheque => cheque.ChequeType).HasColumnName("cheque_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(cheque => cheque.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(cheque => cheque.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasOne(cheque => cheque.Settlement).WithMany(settlement => settlement.Cheques)
                .HasForeignKey(cheque => cheque.SettlementId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.TreasuryAccount).WithMany()
                .HasForeignKey(cheque => cheque.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.PayeeParty).WithMany()
                .HasForeignKey(cheque => cheque.PayeePartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasAlternateKey(cheque => new { cheque.Id, cheque.TreasuryAccountId })
                .HasName("AK_deposit_settlement_cheques_id_account");
            entity.HasIndex(cheque => new { cheque.SettlementId, cheque.ChequeType })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheques_settlement_type");
        });

        modelBuilder.Entity<DepositSettlementChequeEventRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheque_events", table =>
            {
                table.HasCheckConstraint("CK_deposit_settlement_cheque_events_sequence", "sequence > 0");
                table.HasCheckConstraint(
                    "CK_deposit_settlement_cheque_events_clear_shape",
                    "(event_type = 'Cleared' AND treasury_ledger_entry_id IS NOT NULL AND COALESCE(length(trim(evidence_reference)), 0) > 0) OR " +
                    "(event_type <> 'Cleared' AND treasury_ledger_entry_id IS NULL)");
            });
            entity.HasKey(chequeEvent => chequeEvent.Id);
            entity.Property(chequeEvent => chequeEvent.Id).HasColumnName("id");
            entity.Property(chequeEvent => chequeEvent.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(chequeEvent => chequeEvent.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(chequeEvent => chequeEvent.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(chequeEvent => chequeEvent.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(chequeEvent => chequeEvent.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(chequeEvent => chequeEvent.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(chequeEvent => chequeEvent.ChequeNumber).HasColumnName("cheque_number").HasMaxLength(40).UseCollation("NOCASE");
            entity.Property(chequeEvent => chequeEvent.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(
                    date => date.HasValue ? date.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                    value => value == null ? (DateOnly?)null : DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10);
            entity.Property(chequeEvent => chequeEvent.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(chequeEvent => chequeEvent.Notes).HasColumnName("notes").HasMaxLength(300);
            entity.Property(chequeEvent => chequeEvent.TreasuryLedgerEntryId).HasColumnName("treasury_ledger_entry_id");
            entity.HasOne(chequeEvent => chequeEvent.Cheque).WithMany(cheque => cheque.Events)
                .HasForeignKey(chequeEvent => new { chequeEvent.ChequeId, chequeEvent.TreasuryAccountId })
                .HasPrincipalKey(cheque => new { cheque.Id, cheque.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(chequeEvent => chequeEvent.TreasuryLedgerEntry).WithMany()
                .HasForeignKey(chequeEvent => new { chequeEvent.TreasuryLedgerEntryId, chequeEvent.TreasuryAccountId })
                .HasPrincipalKey(ledger => new { ledger.Id, ledger.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(chequeEvent => new { chequeEvent.ChequeId, chequeEvent.Sequence })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheque_events_sequence");
            entity.HasIndex(chequeEvent => new { chequeEvent.TreasuryAccountId, chequeEvent.ChequeNumber })
                .IsUnique().HasFilter("cheque_number IS NOT NULL")
                .HasDatabaseName("UX_deposit_settlement_cheque_events_account_number");
            entity.HasIndex(chequeEvent => chequeEvent.TreasuryLedgerEntryId)
                .IsUnique().HasFilter("treasury_ledger_entry_id IS NOT NULL")
                .HasDatabaseName("UX_deposit_settlement_cheque_events_ledger_entry");
        });


        modelBuilder.Entity<DepositSettlementChequeBatchEventRecord>(entity =>
        {
            entity.ToTable("deposit_settlement_cheque_batch_events", table =>
            {
                table.HasCheckConstraint("CK_deposit_settlement_cheque_batch_events_sequence", "sequence > 0");
                table.HasCheckConstraint("CK_deposit_settlement_cheque_batch_events_shape",
                    "(event_type = 'ConsolidatedIntoPromoterBatch' AND promoter_payment_cheque_id IS NULL AND evidence_reference IS NULL) " +
                    "OR (event_type = 'PaidThroughPromoterBatch' AND promoter_payment_cheque_id IS NOT NULL AND COALESCE(length(trim(evidence_reference)), 0) > 0)");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(item => item.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(item => item.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(item => item.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(40).IsRequired();
            entity.Property(item => item.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.PromoterPaymentBatchId).HasColumnName("promoter_payment_batch_id").IsRequired();
            entity.Property(item => item.PromoterPaymentBatchLineId).HasColumnName("promoter_payment_batch_line_id").IsRequired();
            entity.Property(item => item.PromoterPaymentChequeId).HasColumnName("promoter_payment_cheque_id");
            entity.Property(item => item.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.HasOne(item => item.Cheque).WithMany(cheque => cheque.BatchEvents)
                .HasForeignKey(item => new { item.ChequeId, item.TreasuryAccountId })
                .HasPrincipalKey(cheque => new { cheque.Id, cheque.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.TreasuryAccount).WithMany()
                .HasForeignKey(item => item.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.PromoterPaymentBatch).WithMany()
                .HasForeignKey(item => item.PromoterPaymentBatchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.PromoterPaymentBatchLine).WithMany(line => line.BatchEvents)
                .HasForeignKey(item => item.PromoterPaymentBatchLineId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.PromoterPaymentCheque).WithMany()
                .HasForeignKey(item => item.PromoterPaymentChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.ChequeId, item.Sequence })
                .IsUnique().HasDatabaseName("UX_deposit_settlement_cheque_batch_events_sequence");
            entity.HasIndex(item => item.ChequeId).IsUnique()
                .HasFilter("event_type = 'ConsolidatedIntoPromoterBatch'")
                .HasDatabaseName("UX_deposit_settlement_cheque_batch_events_consolidated");
            entity.HasIndex(item => item.ChequeId).IsUnique()
                .HasFilter("event_type = 'PaidThroughPromoterBatch'")
                .HasDatabaseName("UX_deposit_settlement_cheque_batch_events_paid");
        });

        modelBuilder.Entity<TaxVerificationRecord>(entity =>
        {
            entity.ToTable("tax_verifications", table =>
            {
                table.HasCheckConstraint("CK_tax_verifications_debt_amount", "documented_debt_amount_centimes >= 0");
                table.HasCheckConstraint("CK_tax_verifications_document_reference", "length(trim(document_reference)) > 0");
            });
            entity.HasKey(verification => verification.Id);
            entity.Property(verification => verification.Id).HasColumnName("id");
            entity.Property(verification => verification.DepositId).HasColumnName("deposit_id").IsRequired();
            entity.Property(verification => verification.DocumentReference).HasColumnName("document_reference").HasMaxLength(120).IsRequired();
            entity.Property(verification => verification.DocumentDate).HasColumnName("document_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(verification => verification.TaxOfficePartyId).HasColumnName("tax_office_party_id").IsRequired();
            entity.Property(verification => verification.DocumentedDebtAmountCentimes).HasColumnName("documented_debt_amount_centimes").IsRequired();
            entity.Property(verification => verification.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(verification => verification.VerifiedAtUtcUnixMs).HasColumnName("verified_at_utc_unix_ms").IsRequired();
            entity.HasOne(verification => verification.Deposit).WithOne(deposit => deposit.TaxVerification)
                .HasForeignKey<TaxVerificationRecord>(verification => verification.DepositId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(verification => verification.TaxOfficeParty).WithMany()
                .HasForeignKey(verification => verification.TaxOfficePartyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(verification => verification.DepositId)
                .IsUnique().HasDatabaseName("UX_tax_verifications_deposit");
        });

        modelBuilder.Entity<OfficeDepositRecord>(entity =>
        {
            entity.ToTable("office_deposits", table =>
            {
                table.HasCheckConstraint("CK_office_deposits_amount", "original_amount_centimes > 0");
                table.HasCheckConstraint("CK_office_deposits_reference", "length(trim(reference)) > 0");
            });
            entity.HasKey(deposit => deposit.Id);
            entity.Property(deposit => deposit.Id).HasColumnName("id");
            entity.Property(deposit => deposit.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(deposit => deposit.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(deposit => deposit.DepositorPartyId).HasColumnName("depositor_party_id").IsRequired();
            entity.Property(deposit => deposit.RightsHolderPartyId).HasColumnName("rights_holder_party_id").IsRequired();
            entity.Property(deposit => deposit.BeneficiaryPartyId).HasColumnName("beneficiary_party_id");
            entity.Property(deposit => deposit.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id");
            entity.Property(deposit => deposit.OriginalAmountCentimes).HasColumnName("original_amount_centimes").IsRequired();
            entity.Property(deposit => deposit.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(deposit => deposit.Reference).HasColumnName("reference")
                .HasMaxLength(120).UseCollation("NOCASE").IsRequired();
            entity.Property(deposit => deposit.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(deposit => deposit.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.Property(deposit => deposit.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.HasOne(deposit => deposit.TreasuryAccount).WithMany()
                .HasForeignKey(deposit => deposit.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(deposit => deposit.SourceLedgerEntryId)
                .IsUnique().HasFilter("source_ledger_entry_id IS NOT NULL")
                .HasDatabaseName("UX_office_deposits_source_ledger_entry");
            entity.HasOne(deposit => deposit.OfficeFile).WithMany()
                .HasForeignKey(deposit => deposit.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(deposit => deposit.DepositorParty).WithMany()
                .HasForeignKey(deposit => deposit.DepositorPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(deposit => deposit.RightsHolderParty).WithMany()
                .HasForeignKey(deposit => deposit.RightsHolderPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(deposit => deposit.BeneficiaryParty).WithMany()
                .HasForeignKey(deposit => deposit.BeneficiaryPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(deposit => new { deposit.TreasuryAccountId, deposit.Reference })
                .IsUnique().HasDatabaseName("UX_office_deposits_account_reference");
            entity.HasIndex(deposit => deposit.OfficeFileId)
                .HasDatabaseName("IX_office_deposits_office_file");
        });

        modelBuilder.Entity<IncomingLoanChequeRecord>(entity =>
        {
            entity.ToTable("incoming_loan_cheques", table =>
            {
                table.HasCheckConstraint("CK_incoming_loan_cheques_amounts", "approved_loan_amount_centimes > 0 AND released_loan_amount_centimes > 0 AND cheque_amount_centimes > 0 AND released_loan_amount_centimes <= approved_loan_amount_centimes AND cheque_amount_centimes <= released_loan_amount_centimes");
                table.HasCheckConstraint("CK_incoming_loan_cheques_cheque_number", "length(trim(cheque_number)) > 0");
                table.HasCheckConstraint("CK_incoming_loan_cheques_loan_reference", "length(trim(loan_reference)) > 0");
            });
            entity.HasKey(cheque => cheque.Id);
            entity.Property(cheque => cheque.Id).HasColumnName("id");
            entity.Property(cheque => cheque.BankPartyId).HasColumnName("bank_party_id").IsRequired();
            entity.Property(cheque => cheque.ChequeNumber).HasColumnName("cheque_number")
                .HasMaxLength(40).UseCollation("NOCASE").IsRequired();
            entity.Property(cheque => cheque.ChequeDate).HasColumnName("cheque_date")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(cheque => cheque.ApprovedLoanAmountCentimes).HasColumnName("approved_loan_amount_centimes").IsRequired();
            entity.Property(cheque => cheque.ReleasedLoanAmountCentimes).HasColumnName("released_loan_amount_centimes").IsRequired();
            entity.Property(cheque => cheque.ChequeAmountCentimes).HasColumnName("cheque_amount_centimes").IsRequired();
            entity.Property(cheque => cheque.BorrowerPartyId).HasColumnName("borrower_party_id").IsRequired();
            entity.Property(cheque => cheque.OfficeFileId).HasColumnName("office_file_id").IsRequired();
            entity.Property(cheque => cheque.PromoterPartyId).HasColumnName("promoter_party_id");
            entity.Property(cheque => cheque.LoanReference).HasColumnName("loan_reference").HasMaxLength(80).IsRequired();
            entity.Property(cheque => cheque.ProjectReference).HasColumnName("project_reference").HasMaxLength(80);
            entity.Property(cheque => cheque.PropertyUnitReference).HasColumnName("property_unit_reference").HasMaxLength(80);
            entity.Property(cheque => cheque.ReceivedAtUtcUnixMs).HasColumnName("received_at_utc_unix_ms").IsRequired();
            entity.HasOne(cheque => cheque.BankParty).WithMany()
                .HasForeignKey(cheque => cheque.BankPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.BorrowerParty).WithMany()
                .HasForeignKey(cheque => cheque.BorrowerPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.PromoterParty).WithMany()
                .HasForeignKey(cheque => cheque.PromoterPartyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(cheque => cheque.OfficeFile).WithMany()
                .HasForeignKey(cheque => cheque.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(cheque => cheque.Events).WithOne(item => item.Cheque)
                .HasForeignKey(item => item.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(cheque => new { cheque.BankPartyId, cheque.ChequeNumber })
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheques_bank_number");
            entity.HasIndex(cheque => cheque.OfficeFileId)
                .HasDatabaseName("IX_incoming_loan_cheques_office_file");
        });

        modelBuilder.Entity<IncomingLoanChequeEventRecord>(entity =>
        {
            entity.ToTable("incoming_loan_cheque_events", table =>
            {
                table.HasCheckConstraint("CK_incoming_loan_cheque_events_sequence", "sequence > 0");
                table.HasCheckConstraint("CK_incoming_loan_cheque_events_shape",
                    "(event_type = 'Collected' AND sdc_ledger_entry_id IS NOT NULL AND treasury_account_id IS NOT NULL) OR " +
                    "(event_type <> 'Collected' AND sdc_ledger_entry_id IS NULL AND treasury_account_id IS NULL)");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ChequeId).HasColumnName("cheque_id").IsRequired();
            entity.Property(item => item.Sequence).HasColumnName("sequence").IsRequired();
            entity.Property(item => item.EventType).HasColumnName("event_type")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(item => item.OccurredAtUtcUnixMs).HasColumnName("occurred_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(item => item.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(300);
            entity.Property(item => item.SdcLedgerEntryId).HasColumnName("sdc_ledger_entry_id");
            entity.Property(item => item.TreasuryAccountId).HasColumnName("treasury_account_id");
            entity.HasOne(item => item.Cheque).WithMany(cheque => cheque.Events)
                .HasForeignKey(item => item.ChequeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.SdcLedgerEntry).WithMany()
                .HasForeignKey(item => new { item.SdcLedgerEntryId, item.TreasuryAccountId })
                .HasPrincipalKey(source => new { source.Id, source.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.ChequeId, item.Sequence })
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheque_events_sequence");
            entity.HasIndex(item => item.SdcLedgerEntryId)
                .IsUnique().HasDatabaseName("UX_incoming_loan_cheque_events_sdc_entry");
        });

        modelBuilder.Entity<SdcAllocationHoldRecord>(entity =>
        {
            entity.ToTable("sdc_allocation_holds", table =>
            {
                table.HasCheckConstraint("CK_sdc_allocation_holds_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_sdc_allocation_holds_reason", "length(trim(reason)) > 0");
            });
            entity.HasKey(hold => hold.Id);
            entity.Property(hold => hold.Id).HasColumnName("id");
            entity.Property(hold => hold.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(hold => hold.SourceLedgerEntryId).HasColumnName("source_ledger_entry_id").IsRequired();
            entity.Property(hold => hold.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(hold => hold.Reason).HasColumnName("reason").HasMaxLength(300).IsRequired();
            entity.Property(hold => hold.CreatedAtUtcUnixMs).HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasOne(hold => hold.TreasuryAccount).WithMany(account => account.AllocationHolds)
                .HasForeignKey(hold => hold.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(hold => hold.SourceLedgerEntry).WithMany(source => source.AllocationHolds)
                .HasForeignKey(hold => new { hold.SourceLedgerEntryId, hold.TreasuryAccountId })
                .HasPrincipalKey(source => new { source.Id, source.TreasuryAccountId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(hold => hold.Releases).WithOne(release => release.Hold)
                .HasForeignKey(release => release.HoldId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(hold => hold.SourceLedgerEntryId).HasDatabaseName("IX_sdc_allocation_holds_source");
        });

        modelBuilder.Entity<SdcAllocationHoldReleaseRecord>(entity =>
        {
            entity.ToTable("sdc_allocation_hold_releases", table =>
            {
                table.HasCheckConstraint("CK_sdc_allocation_hold_releases_amount", "amount_centimes > 0");
                table.HasCheckConstraint("CK_sdc_allocation_hold_releases_reason", "length(trim(reason)) > 0");
            });
            entity.HasKey(release => release.Id);
            entity.Property(release => release.Id).HasColumnName("id");
            entity.Property(release => release.HoldId).HasColumnName("hold_id").IsRequired();
            entity.Property(release => release.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(release => release.Reason).HasColumnName("reason").HasMaxLength(300).IsRequired();
            entity.Property(release => release.ReleasedAtUtcUnixMs).HasColumnName("released_at_utc_unix_ms").IsRequired();
            entity.HasOne(release => release.Hold).WithMany(hold => hold.Releases)
                .HasForeignKey(release => release.HoldId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(release => new { release.HoldId, release.ReleasedAtUtcUnixMs })
                .HasDatabaseName("IX_sdc_allocation_hold_releases_hold");
        });
    }
}

public sealed class OfficeFileRecord
{
    public Guid Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public OfficeFileStatus Status { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<CashMovementRecord> Movements { get; set; } = new List<CashMovementRecord>();
    public ICollection<OfficePartyRecord> Parties { get; set; } = new List<OfficePartyRecord>();
    public ICollection<PartyFileRoleRecord> PartyFileRoles { get; set; } = new List<PartyFileRoleRecord>();
}

public sealed class CashMovementRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public MovementKind Kind { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public FundPool FundPool { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public MovementSettlementStatus SettlementStatus { get; set; }
    public string? SettlementNote { get; set; }
    public long? SettledAtUtcUnixMs { get; set; }
}

public sealed class OfficePartyRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public string FullName { get; set; } = string.Empty;
    public OfficePartyRole Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class PartyRecord
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public PartyType PartyType { get; set; }
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<SdcClientLedgerEntryRecord> ClientLedgerEntries { get; set; } = new List<SdcClientLedgerEntryRecord>();
    public ICollection<PartyFileRoleRecord> FileRoles { get; set; } = new List<PartyFileRoleRecord>();
}

public sealed class PartyFileRoleRecord
{
    public Guid Id { get; set; }
    public Guid PartyId { get; set; }
    public PartyRecord? Party { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public PartyFileRoleType Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class TreasuryAccountRecord
{
    public Guid Id { get; set; }
    public TreasuryAccountCode Code { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public ICollection<LedgerEntryRecord> LedgerEntries { get; set; } = new List<LedgerEntryRecord>();
    public ICollection<TreasuryStatementRecord> Statements { get; set; } = new List<TreasuryStatementRecord>();
    public ICollection<SdcClientLedgerEntryRecord> SdcClientLedgerEntries { get; set; } = new List<SdcClientLedgerEntryRecord>();
    public ICollection<SdcAllocationHoldRecord> AllocationHolds { get; set; } = new List<SdcAllocationHoldRecord>();
}

public sealed class LedgerEntryRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public LedgerEntryStatus Status { get; set; }
    public string? Reference { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public long? PostedAtUtcUnixMs { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public ICollection<TreasuryStatementLineRecord> StatementLines { get; set; } = new List<TreasuryStatementLineRecord>();
    public ICollection<SdcClientLedgerEntryRecord> SdcClientLedgerEntries { get; set; } = new List<SdcClientLedgerEntryRecord>();
    public ICollection<SdcAllocationHoldRecord> AllocationHolds { get; set; } = new List<SdcAllocationHoldRecord>();
}

public sealed class TreasuryStatementRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long OpeningBalanceCentimes { get; set; }
    public long ClosingBalanceCentimes { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public ICollection<TreasuryStatementLineRecord> Lines { get; set; } = new List<TreasuryStatementLineRecord>();
}

public sealed class TreasuryStatementLineRecord
{
    public Guid Id { get; set; }
    public Guid StatementId { get; set; }
    public TreasuryStatementRecord? Statement { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string? Reference { get; set; }
    public string? Description { get; set; }
    public Guid? MatchedLedgerEntryId { get; set; }
    public LedgerEntryRecord? MatchedLedgerEntry { get; set; }
}


public sealed class SdcClientLedgerEntryRecord
{
    public Guid Id { get; set; }
    public Guid PartyId { get; set; }
    public PartyRecord? Party { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public LedgerEntryRecord? SourceLedgerEntry { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public SdcClientLedgerEntryType EntryType { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public Guid? ReversesEntryId { get; set; }
    public SdcClientLedgerContextRecord? Context { get; set; }
}

public sealed class SdcClientLedgerContextRecord
{
    public Guid LedgerEntryId { get; set; }
    public SdcClientLedgerEntryRecord? LedgerEntry { get; set; }
    public Guid? OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public Guid? PromoterPartyId { get; set; }
    public PartyRecord? PromoterParty { get; set; }
    public Guid? RightsHolderPartyId { get; set; }
    public PartyRecord? RightsHolderParty { get; set; }
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
}


public sealed class SdcAllocationHoldRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public LedgerEntryRecord? SourceLedgerEntry { get; set; }
    public long AmountCentimes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<SdcAllocationHoldReleaseRecord> Releases { get; set; } = new List<SdcAllocationHoldReleaseRecord>();
}

public sealed class SdcAllocationHoldReleaseRecord
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public SdcAllocationHoldRecord? Hold { get; set; }
    public long AmountCentimes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long ReleasedAtUtcUnixMs { get; set; }
}


public sealed class IncomingLoanChequeRecord
{
    public Guid Id { get; set; }
    public Guid BankPartyId { get; set; }
    public PartyRecord? BankParty { get; set; }
    public string ChequeNumber { get; set; } = string.Empty;
    public DateOnly ChequeDate { get; set; }
    public long ApprovedLoanAmountCentimes { get; set; }
    public long ReleasedLoanAmountCentimes { get; set; }
    public long ChequeAmountCentimes { get; set; }
    public Guid BorrowerPartyId { get; set; }
    public PartyRecord? BorrowerParty { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public Guid? PromoterPartyId { get; set; }
    public PartyRecord? PromoterParty { get; set; }
    public string LoanReference { get; set; } = string.Empty;
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
    public long ReceivedAtUtcUnixMs { get; set; }
    public ICollection<IncomingLoanChequeEventRecord> Events { get; set; } = new List<IncomingLoanChequeEventRecord>();
}

public sealed class IncomingLoanChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public IncomingLoanChequeRecord? Cheque { get; set; }
    public int Sequence { get; set; }
    public IncomingLoanChequeEventType EventType { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public Guid? SdcLedgerEntryId { get; set; }
    public Guid? TreasuryAccountId { get; set; }
    public LedgerEntryRecord? SdcLedgerEntry { get; set; }
}


public sealed class OfficeDepositRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public TaxVerificationRecord? TaxVerification { get; set; }
    public DepositSettlementRecord? Settlement { get; set; }
    public Guid DepositorPartyId { get; set; }
    public PartyRecord? DepositorParty { get; set; }
    public Guid RightsHolderPartyId { get; set; }
    public PartyRecord? RightsHolderParty { get; set; }
    public Guid? BeneficiaryPartyId { get; set; }
    public PartyRecord? BeneficiaryParty { get; set; }
    public Guid? SourceLedgerEntryId { get; set; }
    public LedgerEntryRecord? SourceLedgerEntry { get; set; }
    public long OriginalAmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public OfficeDepositStatus Status { get; set; }
}


public sealed class TaxVerificationRecord
{
    public Guid Id { get; set; }
    public Guid DepositId { get; set; }
    public OfficeDepositRecord? Deposit { get; set; }
    public DepositSettlementRecord? Settlement { get; set; }
    public string DocumentReference { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; }
    public Guid TaxOfficePartyId { get; set; }
    public PartyRecord? TaxOfficeParty { get; set; }
    public long DocumentedDebtAmountCentimes { get; set; }
    public string? Notes { get; set; }
    public long VerifiedAtUtcUnixMs { get; set; }
}


public sealed class PromoterPaymentBatchRecord
{
    public Guid Id { get; set; }
    public Guid PromoterPartyId { get; set; }
    public PartyRecord? PromoterParty { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public PromoterPaymentBatchStatus Status { get; set; }
    public long TotalAmountCentimes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ApprovedAtUtcUnixMs { get; set; }
    public ICollection<PromoterPaymentBatchLineRecord> Lines { get; set; } = new List<PromoterPaymentBatchLineRecord>();
    public ICollection<PromoterPaymentBatchDepositNetLineRecord> DepositNetLines { get; set; } = new List<PromoterPaymentBatchDepositNetLineRecord>();
}

public sealed class PromoterPaymentBatchLineRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid AllocationEntryId { get; set; }
    public SdcClientLedgerEntryRecord? AllocationEntry { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public LedgerEntryRecord? SourceLedgerEntry { get; set; }
    public Guid ClientPartyId { get; set; }
    public PartyRecord? ClientParty { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public PromoterPaymentCandidateSourceType SourceType { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string OfficeFileReference { get; set; } = string.Empty;
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
    public DateOnly SourceDate { get; set; }
    public DateOnly AllocationDate { get; set; }
    public string SourceReference { get; set; } = string.Empty;
    public string? FundingReference { get; set; }
    public string? FundingPartyName { get; set; }
    public long SourceAmountCentimes { get; set; }
    public long OriginalAllocatedAmountCentimes { get; set; }
    public long CorrectedAmountCentimes { get; set; }
    public long ReservedBeforeDraftCentimes { get; set; }
    public long AvailableAtDraftCentimes { get; set; }
    public long ProposedAmountCentimes { get; set; }
    public long? CorrectedAtApprovalCentimes { get; set; }
    public long? ReservedAtApprovalCentimes { get; set; }
    public long? AvailableAtApprovalCentimes { get; set; }
    public PromoterPaymentBatchLineDecision Decision { get; set; }
    public string? ReviewReason { get; set; }
    public ICollection<PromoterPaymentBatchLineEventRecord> Events { get; set; } = new List<PromoterPaymentBatchLineEventRecord>();
}

public enum PromoterPaymentBatchLineEventType
{
    Reviewed
}

public sealed class PromoterPaymentBatchLineEventRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid LineId { get; set; }
    public PromoterPaymentBatchLineRecord? Line { get; set; }
    public int Sequence { get; set; }
    public PromoterPaymentBatchLineEventType EventType { get; set; }
    public PromoterPaymentBatchLineDecision? PreviousDecision { get; set; }
    public PromoterPaymentBatchLineDecision NewDecision { get; set; }
    public long PreviousAmountCentimes { get; set; }
    public long NewAmountCentimes { get; set; }
    public string? Reason { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}


public sealed class PromoterPaymentBatchDepositNetLineRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid DepositId { get; set; }
    public OfficeDepositRecord? Deposit { get; set; }
    public Guid SettlementChequeId { get; set; }
    public DepositSettlementChequeRecord? SettlementCheque { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public LedgerEntryRecord? SourceLedgerEntry { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public DateOnly SourceDate { get; set; }
    public string SourceReference { get; set; } = string.Empty;
    public string? FundingReference { get; set; }
    public string? FundingPartyName { get; set; }
    public long SourceAmountCentimes { get; set; }
    public long TaxAmountCentimes { get; set; }
    public long NetAmountCentimes { get; set; }
    public long AvailableAtDraftCentimes { get; set; }
    public long ProposedAmountCentimes { get; set; }
    public long? ReservedAtApprovalCentimes { get; set; }
    public long? AvailableAtApprovalCentimes { get; set; }
    public PromoterPaymentBatchLineDecision Decision { get; set; }
    public string? ReviewReason { get; set; }
    public ICollection<PromoterPaymentBatchDepositNetLineEventRecord> Events { get; set; } = new List<PromoterPaymentBatchDepositNetLineEventRecord>();
    public ICollection<DepositSettlementChequeBatchEventRecord> BatchEvents { get; set; } = new List<DepositSettlementChequeBatchEventRecord>();
}

public sealed class PromoterPaymentBatchDepositNetLineEventRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid LineId { get; set; }
    public PromoterPaymentBatchDepositNetLineRecord? Line { get; set; }
    public int Sequence { get; set; }
    public PromoterPaymentBatchLineEventType EventType { get; set; }
    public PromoterPaymentBatchLineDecision? PreviousDecision { get; set; }
    public PromoterPaymentBatchLineDecision NewDecision { get; set; }
    public long PreviousAmountCentimes { get; set; }
    public long NewAmountCentimes { get; set; }
    public string? Reason { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class DepositSettlementChequeBatchEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public DepositSettlementChequeRecord? Cheque { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public int Sequence { get; set; }
    public DepositSettlementChequeBatchEventType EventType { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public Guid PromoterPaymentBatchId { get; set; }
    public PromoterPaymentBatchRecord? PromoterPaymentBatch { get; set; }
    public Guid PromoterPaymentBatchLineId { get; set; }
    public PromoterPaymentBatchDepositNetLineRecord? PromoterPaymentBatchLine { get; set; }
    public Guid? PromoterPaymentChequeId { get; set; }
    public PromoterPaymentChequeRecord? PromoterPaymentCheque { get; set; }
    public string? EvidenceReference { get; set; }
}

public sealed class PromoterPaymentChequeRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid PayeePartyId { get; set; }
    public PartyRecord? PayeeParty { get; set; }
    public string ChequeNumber { get; set; } = string.Empty;
    public DateOnly ChequeDate { get; set; }
    public long AmountCentimes { get; set; }
    public long IssuedAtUtcUnixMs { get; set; }
    public ICollection<PromoterPaymentChequeEventRecord> Events { get; set; } = new List<PromoterPaymentChequeEventRecord>();
}

public sealed class PromoterPaymentChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public PromoterPaymentChequeRecord? Cheque { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public int Sequence { get; set; }
    public PromoterPaymentChequeEventType EventType { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public Guid? TreasuryLedgerEntryId { get; set; }
    public LedgerEntryRecord? TreasuryLedgerEntry { get; set; }
}

public sealed class DepositSettlementRecord
{
    public Guid Id { get; set; }
    public Guid DepositId { get; set; }
    public OfficeDepositRecord? Deposit { get; set; }
    public Guid TaxVerificationId { get; set; }
    public TaxVerificationRecord? TaxVerification { get; set; }
    public long OriginalAmountCentimes { get; set; }
    public long TaxAmountCentimes { get; set; }
    public long NetAmountCentimes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<DepositSettlementChequeRecord> Cheques { get; set; } = new List<DepositSettlementChequeRecord>();
}

public sealed class DepositSettlementChequeRecord
{
    public Guid Id { get; set; }
    public Guid SettlementId { get; set; }
    public DepositSettlementRecord? Settlement { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid PayeePartyId { get; set; }
    public PartyRecord? PayeeParty { get; set; }
    public DepositSettlementChequeType ChequeType { get; set; }
    public long AmountCentimes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<DepositSettlementChequeEventRecord> Events { get; set; } = new List<DepositSettlementChequeEventRecord>();
    public ICollection<PromoterPaymentBatchDepositNetLineRecord> PromoterPaymentBatchLines { get; set; } = new List<PromoterPaymentBatchDepositNetLineRecord>();
    public ICollection<DepositSettlementChequeBatchEventRecord> BatchEvents { get; set; } = new List<DepositSettlementChequeBatchEventRecord>();
}

public sealed class DepositSettlementChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public DepositSettlementChequeRecord? Cheque { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public int Sequence { get; set; }
    public DepositSettlementChequeEventType EventType { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public string? ChequeNumber { get; set; }
    public DateOnly? ChequeDate { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public Guid? TreasuryLedgerEntryId { get; set; }
    public LedgerEntryRecord? TreasuryLedgerEntry { get; set; }
}

/// <summary>Single-row printable office identity (settings module).</summary>
public sealed class OfficeProfileRecord
{
    public const string SingletonId = "office-profile";

    public string Id { get; set; } = SingletonId;
    public string OfficeName { get; set; } = string.Empty;
    public string NotaryName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Wilaya { get; set; } = string.Empty;
    public string TaxId { get; set; } = string.Empty;
    public long UpdatedAtUtcUnixMs { get; set; }
}

/// <summary>Append-only chronological operations audit log.</summary>
public sealed class AuditLogRecord
{
    public Guid Id { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Detail { get; set; }
    public string Outcome { get; set; } = "Success";
    public int? HttpStatus { get; set; }
}

/// <summary>Operational notification surfaced in the header bell (schema v19).</summary>
public sealed class NotificationRecord
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Severity { get; set; } = "Info";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string DedupeKey { get; set; } = string.Empty;
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ReadAtUtcUnixMs { get; set; }
    public string? DueOn { get; set; }
}

/// <summary>Editable printable/exportable document template (schema v19).</summary>
public sealed class DocumentTemplateRecord
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Statement";
    public string PaperSize { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public string BodyHtml { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int Version { get; set; } = 1;
    public long CreatedAtUtcUnixMs { get; set; }
    public long UpdatedAtUtcUnixMs { get; set; }
}

/// <summary>Binary attachment stored inside the encrypted database (schema v20).</summary>
public sealed class AttachmentRecord
{
    public Guid Id { get; set; }
    public string LinkedType { get; set; } = string.Empty;
    public string LinkedId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public long CreatedAtUtcUnixMs { get; set; }
}
