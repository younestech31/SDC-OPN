using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Web.Services;

public static class SyntheticUatSeedService
{
    public static async Task SeedAsync(
        UnlockedWorkspaceRuntime runtime,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        var existingFiles = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var existingParties = await runtime.ClientSubledger.ListClientsAsync(cancellationToken);
        var existingOpn = await runtime.OpnLedger.ListRecentAsync(1, cancellationToken);
        var existingSdc = await runtime.SdcLedger.ListRecentAsync(1, cancellationToken);

        if (existingFiles.Count > 0 || existingParties.Count > 0 || existingOpn.Count > 0 || existingSdc.Count > 0)
            throw new InvalidOperationException("لا يمكن حقن بيانات الفحص الاصطناعية (UAT) إلا في قاعدة بيانات فارغة تماماً.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var d1 = today.AddDays(-5);
        var d2 = today.AddDays(-3);
        var d3 = today.AddDays(-2);
        var d4 = today.AddDays(-1);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        if (d1 < monthStart)
            monthStart = d1;

        // 1. Office Files
        var file1 = await runtime.Workspace.CreateFileAsync(
            new CreateOfficeFileRequest("NOT-2026-001", "بيع على التصاميم (VSP) — إقامة النخيل شقة B12", d1),
            cancellationToken);
        var file2 = await runtime.Workspace.CreateFileAsync(
            new CreateOfficeFileRequest("NOT-2026-002", "بيع عقار جاهز مع وديعة ضمان جبائي — حي الياسمين", d2),
            cancellationToken);

        // 2. Directory Parties (Synthetic only)
        var promoter = await runtime.ClientSubledger.CreateClientAsync(
            "شركة الترقية العقارية النخيل ش.ذ.م.م (بيانات اصطناعية)",
            PartyType.Organization,
            "مرقٍ عقاري معتمد — مشروع إقامة النخيل",
            cancellationToken);
        var buyerLoan = await runtime.ClientSubledger.CreateClientAsync(
            "أمين بن صالح (مشترٍ بقرض بنكي — اصطناعي)",
            PartyType.Individual,
            null,
            cancellationToken);
        var buyerDirect = await runtime.ClientSubledger.CreateClientAsync(
            "سارة بوزيد (مشترية بدفع مباشر — اصطناعي)",
            PartyType.Individual,
            null,
            cancellationToken);
        var bank = await runtime.ClientSubledger.CreateClientAsync(
            "الصندوق الوطني للتوفير والاحتياط CNEP-Banque (اصطناعي)",
            PartyType.Organization,
            "مؤسسة مصرفية ممولة",
            cancellationToken);
        var taxOffice = await runtime.ClientSubledger.CreateClientAsync(
            "قباضة الضرائب — الدائرة الحضرية (اصطناعي)",
            PartyType.Organization,
            "جهة التحصيل الجبائي",
            cancellationToken);

        await runtime.PartyFileRoles.AddRoleAsync(promoter.Id, file1.Id, PartyFileRoleType.Promoter, cancellationToken);
        await runtime.PartyFileRoles.AddRoleAsync(buyerLoan.Id, file1.Id, PartyFileRoleType.Client, cancellationToken);
        await runtime.PartyFileRoles.AddRoleAsync(bank.Id, file1.Id, PartyFileRoleType.Bank, cancellationToken);
        await runtime.PartyFileRoles.AddRoleAsync(promoter.Id, file2.Id, PartyFileRoleType.RightsHolder, cancellationToken);
        await runtime.PartyFileRoles.AddRoleAsync(buyerDirect.Id, file2.Id, PartyFileRoleType.Depositor, cancellationToken);
        await runtime.PartyFileRoles.AddRoleAsync(taxOffice.Id, file2.Id, PartyFileRoleType.TaxCollector, cancellationToken);

        // 3. OPN Ledger (Office Own Funds)
        var opnFee = await runtime.OpnLedger.RegisterPendingAsync(
            LedgerDirection.Receipt,
            Money.FromDinars(45000m),
            d2,
            "OPN-HON-2026-01",
            "أتعاب تحرير عقد البيع على التصاميم — ملف NOT-2026-001",
            cancellationToken);
        await runtime.OpnLedger.PostAsync(opnFee.Id, "QUIT-OPN-2026-0081", cancellationToken);

        await runtime.OpnLedger.RegisterPendingAsync(
            LedgerDirection.Disbursement,
            Money.FromDinars(8500m),
            d4,
            "OPN-EXP-2026-02",
            "مصاريف مكتبية قيد إرفاق الفاتورة",
            cancellationToken);

        // 4. SDC Ledger Receipts: Loan Cheque Collection + Direct Client Allocation + Deposit Source + Hold
        var sdcLoanReceipt = await runtime.SdcLedger.RegisterPendingAsync(
            LedgerDirection.Receipt,
            Money.FromDinars(3500000m),
            d2,
            "SDC-REC-LOAN-01",
            "تحصيل شيك القرض البنكي للمشتري أمين بن صالح",
            cancellationToken);
        await runtime.SdcLedger.PostAsync(sdcLoanReceipt.Id, "AVIS-CREDIT-SDC-901", cancellationToken);

        var loanCheque = await runtime.IncomingLoanCheques.RegisterAsync(
            bank.Id,
            "CHQ-CNEP-774410",
            d1,
            Money.FromDinars(4000000m),
            Money.FromDinars(3500000m),
            Money.FromDinars(3500000m),
            buyerLoan.Id,
            file1.Id,
            promoter.Id,
            "CONV-CNEP-2026-114",
            "إقامة النخيل",
            "شقة B12",
            "REC-CHQ-001",
            cancellationToken);
        await runtime.IncomingLoanCheques.RecordEventAsync(
            loanCheque.Id,
            IncomingLoanChequeEventType.Deposited,
            "BORD-REM-2026-55",
            null,
            null,
            cancellationToken);
        await runtime.IncomingLoanCheques.RecordEventAsync(
            loanCheque.Id,
            IncomingLoanChequeEventType.PendingCollection,
            "COMP-2026-55",
            null,
            null,
            cancellationToken);
        await runtime.IncomingLoanCheques.RecordEventAsync(
            loanCheque.Id,
            IncomingLoanChequeEventType.Collected,
            "AVIS-CREDIT-SDC-901",
            "تم التحصيل الفعلي في حساب الودائع بالخزينة",
            sdcLoanReceipt.Id,
            cancellationToken);

        await runtime.ClientSubledger.AllocateReceiptAsync(
            buyerLoan.Id,
            sdcLoanReceipt.Id,
            Money.FromDinars(3500000m),
            d2,
            "ALLOC-LOAN-B12",
            "تخصيص مبلغ القرض المحصّل لصالح مشروع إقامة النخيل",
            cancellationToken,
            file1.Id,
            promoter.Id,
            promoter.Id,
            "إقامة النخيل",
            "شقة B12");

        // Direct buyer receipt (1,500,000 DZD: 1,200,000 allocated + 300,000 held)
        var sdcDirectReceipt = await runtime.SdcLedger.RegisterPendingAsync(
            LedgerDirection.Receipt,
            Money.FromDinars(1500000m),
            d3,
            "SDC-REC-DIR-02",
            "حوالة بنكية من المشترية سارة بوزيد",
            cancellationToken);
        await runtime.SdcLedger.PostAsync(sdcDirectReceipt.Id, "VIR-SDC-2026-902", cancellationToken);

        await runtime.ClientSubledger.AllocateReceiptAsync(
            buyerDirect.Id,
            sdcDirectReceipt.Id,
            Money.FromDinars(1200000m),
            d3,
            "ALLOC-DIR-B12",
            "مساهمة شخصية مخصّصة للمرقي",
            cancellationToken,
            file1.Id,
            promoter.Id,
            promoter.Id,
            "إقامة النخيل",
            "شقة B14");

        await runtime.ClientSubledger.HoldReceiptAsync(
            sdcDirectReceipt.Id,
            Money.FromDinars(300000m),
            "مبلغ مجمّد مؤقتاً لحين استكمال مطابقة ملحق التخصيص",
            cancellationToken);

        // Uncollected loan cheque (demonstrates blocked / non-eligible uncollected cheque)
        var pendingLoanCheque = await runtime.IncomingLoanCheques.RegisterAsync(
            bank.Id,
            "CHQ-CNEP-889920",
            d4,
            Money.FromDinars(2500000m),
            Money.FromDinars(2000000m),
            Money.FromDinars(2000000m),
            buyerDirect.Id,
            file1.Id,
            promoter.Id,
            "CONV-CNEP-2026-119",
            "إقامة النخيل",
            "شقة B14",
            "REC-CHQ-002",
            cancellationToken);
        await runtime.IncomingLoanCheques.RecordEventAsync(
            pendingLoanCheque.Id,
            IncomingLoanChequeEventType.Deposited,
            "BORD-REM-2026-61",
            "قيد التحصيل البنكي",
            null,
            cancellationToken);

        // 5. SDC Office Deposit -> Tax Verification -> Settlement Prepared (eligible DepositNet = 1,820,000 DZD)
        var sdcDepositSource = await runtime.SdcLedger.RegisterPendingAsync(
            LedgerDirection.Receipt,
            Money.FromDinars(2000000m),
            d3,
            "SDC-REC-DEP-03",
            "إيداع ثمن البيع الخاضع للتحقق الجبائي — ملف NOT-2026-002",
            cancellationToken);
        await runtime.SdcLedger.PostAsync(sdcDepositSource.Id, "VERS-SDC-2026-903", cancellationToken);

        var deposit = await runtime.OfficeDeposits.RegisterDepositAsync(
            TreasuryAccountCode.SDC,
            file2.Id,
            buyerDirect.Id,
            promoter.Id,
            promoter.Id,
            Money.FromDinars(2000000m),
            d3,
            "DEP-SDC-2026-01",
            "وديعة خاضعة لشهادة الوضعية الجبائية C20",
            cancellationToken,
            sdcDepositSource.Id);

        await runtime.TaxVerifications.RegisterAsync(
            deposit.Id,
            "CERT-FISC-2026-441",
            d4,
            taxOffice.Id,
            Money.FromDinars(180000m),
            "الضريبة المستحقة الموثقة رسمياً في مستخرج الضرائب",
            cancellationToken);

        await runtime.DepositSettlements.PrepareAsync(deposit.Id, cancellationToken);

        // 6. Treasury Statement & 1:1 Manual Reconciliation sample on SDC
        var stmt = await runtime.Reconciliation.CreateStatementAsync(
            TreasuryAccountCode.SDC,
            "REL-TRES-SDC-2026-12",
            monthStart,
            today,
            Money.Zero,
            Money.FromDinars(7000000m),
            cancellationToken);

        var line1 = await runtime.Reconciliation.AddStatementLineAsync(
            stmt.Id,
            LedgerDirection.Receipt,
            Money.FromDinars(3500000m),
            d2,
            "AVIS-CREDIT-SDC-901",
            "تحصيل شيك قرض CNEP",
            cancellationToken);
        await runtime.Reconciliation.MatchStatementLineAsync(line1.Id, sdcLoanReceipt.Id, cancellationToken);

        await runtime.Reconciliation.AddStatementLineAsync(
            stmt.Id,
            LedgerDirection.Receipt,
            Money.FromDinars(1500000m),
            d3,
            "VIR-SDC-2026-902",
            "حوالة سارة بوزيد (بانتظار المطابقة اليدوية)",
            cancellationToken);

        await runtime.Reconciliation.AddStatementLineAsync(
            stmt.Id,
            LedgerDirection.Receipt,
            Money.FromDinars(2000000m),
            d3,
            "VERS-SDC-2026-903",
            "إيداع وديعة ملف NOT-2026-002",
            cancellationToken);
    }
}
