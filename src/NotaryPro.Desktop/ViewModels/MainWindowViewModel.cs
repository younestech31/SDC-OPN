using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Input;
using NotaryPro.Desktop;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IOfficeWorkspaceService _workspace;
    private readonly IOfficePartyService _partyService;
    private readonly IOpnLedgerService _opnLedger;
    private readonly ISdcLedgerService _sdcLedger;
    private readonly ICollectionView _filesView;
    private string _newFileReference = string.Empty;
    private string _newFileTitle = string.Empty;
    private DateTime? _newFileDate = DateTime.Today;
    private Guid? _selectedMovementFileId;
    private MovementKind _selectedMovementKind = MovementKind.Receipt;
    private PaymentMethod _selectedPaymentMethod = PaymentMethod.Cash;
    private FundPool _selectedFundPool = FundPool.Office;
    private OfficePartyRole _selectedPartyRole = OfficePartyRole.Other;
    private string _movementAmountText = string.Empty;
    private string _movementReference = string.Empty;
    private string _movementNotes = string.Empty;
    private DateTime? _movementDate = DateTime.Today;
    private string _partyFullName = string.Empty;
    private string _fileSearchText = string.Empty;
    private Guid? _selectedMovementId;
    private string _settlementNoteText = string.Empty;
    private string _statusMessage = "جارٍ الاتصال بقاعدة البيانات المحلية...";
    private int _totalFiles;
    private int _openFiles;
    private int _totalMovements;
    private string _opnAmountText = string.Empty;
    private string _opnReference = string.Empty;
    private string _opnNotes = string.Empty;
    private DateTime? _opnDate = DateTime.Today;
    private LedgerDirection _selectedOpnDirection = LedgerDirection.Receipt;
    private Guid? _selectedOpnEntryId;
    private string _opnEvidenceReference = string.Empty;
    private string _opnBalanceText = "0.00";
    private string _sdcAmountText = string.Empty;
    private string _sdcReference = string.Empty;
    private string _sdcNotes = string.Empty;
    private DateTime? _sdcDate = DateTime.Today;
    private LedgerDirection _selectedSdcDirection = LedgerDirection.Receipt;
    private Guid? _selectedSdcEntryId;
    private string _sdcEvidenceReference = string.Empty;
    private string _sdcBalanceText = "0.00";
    private readonly ITreasuryReconciliationService _reconciliation;
    private readonly ISdcClientSubledgerService _clientSubledger;
    private readonly IPartyFileRoleService _partyFileRoleService;
    private readonly IIncomingLoanChequeService _incomingLoanChequeService;
    private readonly IOfficeDepositService _officeDepositService;
    private readonly ITaxVerificationService _taxVerificationService;
    private readonly IDepositSettlementService _depositSettlementService;
    private readonly IPromoterPaymentEligibilityService _promoterPaymentEligibilityService;
    private readonly IPromoterPaymentBatchService _promoterPaymentBatchService;
    private readonly IPromoterPaymentChequeService _promoterPaymentChequeService;
    private string _newClientName = string.Empty;
    private PartyType _selectedClientType = PartyType.Individual;
    private Guid? _selectedClientId;
    private Guid? _selectedClientSourceLedgerEntryId;
    private Guid? _selectedClientLedgerEntryId;
    private string _clientAmountText = string.Empty;
    private DateTime? _clientEventDate = DateTime.Today;
    private string _clientReference = string.Empty;
    private string _clientNotes = string.Empty;
    private string _clientCorrectionAmountText = string.Empty;
    private DateTime? _clientCorrectionDate = DateTime.Today;
    private string _clientCorrectionReason = string.Empty;
    private string _clientLedgerSummaryText = "اختر زبوناً لعرض دفتره الفرعي.";
    private string _holdAmountText = string.Empty;
    private string _holdReason = string.Empty;
    private Guid? _selectedHoldId;
    private string _releaseAmountText = string.Empty;
    private string _releaseReason = string.Empty;
    private Guid? _selectedIncomingChequeId;
    private Guid? _selectedChequeBankPartyId;
    private Guid? _selectedChequeBorrowerPartyId;
    private Guid? _selectedChequePromoterPartyId;
    private Guid? _selectedChequeOfficeFileId;
    private Guid? _selectedChequeSdcEntryId;
    private string _incomingChequeNumber = string.Empty;
    private DateTime? _incomingChequeDate = DateTime.Today;
    private string _approvedLoanAmountText = string.Empty;
    private string _releasedLoanAmountText = string.Empty;
    private string _incomingChequeAmountText = string.Empty;
    private string _incomingLoanReference = string.Empty;
    private string _incomingChequeProjectReference = string.Empty;
    private string _incomingChequePropertyReference = string.Empty;
    private string _incomingChequeReceiptReference = string.Empty;
    private string _chequeEventReference = string.Empty;
    private string _chequeEventReason = string.Empty;
    private TreasuryAccountCode? _selectedDepositAccountCode;
    private Guid? _selectedDepositOfficeFileId;
    private Guid? _selectedDepositorPartyId;
    private Guid? _selectedBeneficiaryPartyId;
    private string _depositAmountText = string.Empty;
    private DateTime? _depositDate = DateTime.Today;
    private string _depositReference = string.Empty;
    private string _depositNotes = string.Empty;
    private Guid? _selectedDepositSourceLedgerEntryId;
    private IReadOnlyList<ChoiceItem<Guid>> _depositSourceReceiptOptions = [];
    private Guid? _selectedTaxVerificationDepositId;
    private Guid? _selectedTaxOfficePartyId;
    private string _taxDocumentReference = string.Empty;
    private DateTime? _taxDocumentDate = DateTime.Today;
    private string _documentedTaxDebtAmountText = string.Empty;
    private string _taxVerificationNotes = string.Empty;
    private Guid? _selectedSettlementDepositId;
    private Guid? _selectedDepositSettlementId;
    private Guid? _selectedSettlementChequeId;
    private DepositSettlementChequeEventType _selectedSettlementChequeEventType = DepositSettlementChequeEventType.Issued;
    private DateTime? _settlementChequeDate = DateTime.Today;
    private DateTime? _settlementChequeEventDate = DateTime.Today;
    private string _settlementChequeNumber = string.Empty;
    private string _settlementChequeEvidenceReference = string.Empty;
    private string _settlementChequeNotes = string.Empty;
    private Guid? _selectedSettlementClearingEntryId;
    private IReadOnlyList<LedgerEntry> _availableSettlementClearingEntries = [];
    private IReadOnlyList<DepositSettlementSnapshot> _loadedDepositSettlements = [];
    private IReadOnlyList<Party> _loadedSettlementParties = [];
    private string _depositSettlementSummaryText = "اختر وديعة تم التحقق منها لتحضير تسويتها.";
    private Guid? _selectedClientOfficeFileId;
    private Guid? _selectedPromoterPartyId;
    private Guid? _selectedRightsHolderPartyId;
    private string _clientProjectReference = string.Empty;
    private string _clientPropertyUnitReference = string.Empty;
    private Guid? _selectedRolePartyId;
    private Guid? _selectedRoleOfficeFileId;
    private PartyFileRoleType _selectedPartyFileRole = PartyFileRoleType.Client;
    private TreasuryAccountCode _selectedReconciliationAccount = TreasuryAccountCode.OPN;
    private string _statementReference = string.Empty;
    private DateTime? _statementPeriodStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime? _statementPeriodEnd = DateTime.Today;
    private string _statementOpeningBalanceText = "0";
    private string _statementClosingBalanceText = "0";
    private Guid? _selectedStatementId;
    private string _statementLineAmountText = string.Empty;
    private DateTime? _statementLineDate = DateTime.Today;
    private LedgerDirection _selectedStatementLineDirection = LedgerDirection.Receipt;
    private string _statementLineReference = string.Empty;
    private string _statementLineDescription = string.Empty;
    private Guid? _selectedStatementLineId;
    private Guid? _selectedReconciliationLedgerEntryId;
    private string _reconciliationSummaryText = "اختر الحساب وأنشئ كشفاً لبدء المطابقة.";
    private Guid? _selectedEligibilityPromoterId;
    private DateTime? _promoterEligibilityPeriodStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime? _promoterEligibilityPeriodEnd = DateTime.Today;
    private string _promoterEligibilitySummaryText = "اختر المرقي والفترة لاستخراج المبالغ المرشحة قبل المراجعة والاعتماد.";
    private Guid? _selectedPromoterPaymentBatchId;
    private Guid? _selectedPromoterPaymentBatchLineId;
    private PromoterPaymentBatchLineDecision _selectedBatchLineDecision = PromoterPaymentBatchLineDecision.Included;
    private string _batchLineAmountText = string.Empty;
    private string _batchLineReviewReason = string.Empty;
    private string _promoterBatchSummaryText = "أنشئ مسودة بعد استخراج المبالغ المؤهلة لمراجعتها قبل الاعتماد.";
    private IReadOnlyList<PromoterPaymentBatchSnapshot> _loadedPromoterBatches = [];
    private string _promoterOutgoingChequeNumber = string.Empty;
    private DateTime? _promoterOutgoingChequeDate = DateTime.Today;
    private string _promoterChequeSummaryText = "لا يوجد شيك مسجل للدفعة المحددة.";
    private PromoterPaymentChequeEventType _selectedPromoterChequeEventType = PromoterPaymentChequeEventType.Delivered;
    private string _promoterChequeEventEvidenceReference = string.Empty;
    private string _promoterChequeEventNotes = string.Empty;
    private Guid? _selectedPromoterChequeClearingEntryId;
    private IReadOnlyList<ChoiceItem<Guid>> _promoterChequeClearingEntryOptions = [];
    private IReadOnlyList<LedgerEntry> _availablePromoterChequeClearingEntries = [];
    private string _promoterChequeLifecycleSummaryText = "حدّد دفعة مرقٍ ثم حدّث سجل الشيك.";
    private PromoterPaymentReportSnapshot? _loadedPromoterPaymentReport;

    public MainWindowViewModel(
        IOfficeWorkspaceService workspace,
        IOfficePartyService partyService,
        IOpnLedgerService opnLedger,
        ISdcLedgerService sdcLedger,
        ITreasuryReconciliationService reconciliation,
        ISdcClientSubledgerService clientSubledger,
        IPartyFileRoleService partyFileRoleService,
        IIncomingLoanChequeService incomingLoanChequeService,
        IOfficeDepositService officeDepositService,
        ITaxVerificationService taxVerificationService,
        IDepositSettlementService depositSettlementService,
        IPromoterPaymentEligibilityService promoterPaymentEligibilityService,
        IPromoterPaymentBatchService promoterPaymentBatchService,
        IPromoterPaymentChequeService promoterPaymentChequeService)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _partyService = partyService ?? throw new ArgumentNullException(nameof(partyService));
        _opnLedger = opnLedger ?? throw new ArgumentNullException(nameof(opnLedger));
        _sdcLedger = sdcLedger ?? throw new ArgumentNullException(nameof(sdcLedger));
        _reconciliation = reconciliation ?? throw new ArgumentNullException(nameof(reconciliation));
        _clientSubledger = clientSubledger ?? throw new ArgumentNullException(nameof(clientSubledger));
        _partyFileRoleService = partyFileRoleService ?? throw new ArgumentNullException(nameof(partyFileRoleService));
        _incomingLoanChequeService = incomingLoanChequeService ?? throw new ArgumentNullException(nameof(incomingLoanChequeService));
        _officeDepositService = officeDepositService ?? throw new ArgumentNullException(nameof(officeDepositService));
        _taxVerificationService = taxVerificationService ?? throw new ArgumentNullException(nameof(taxVerificationService));
        _depositSettlementService = depositSettlementService ?? throw new ArgumentNullException(nameof(depositSettlementService));
        _promoterPaymentEligibilityService = promoterPaymentEligibilityService ?? throw new ArgumentNullException(nameof(promoterPaymentEligibilityService));
        _promoterPaymentBatchService = promoterPaymentBatchService ?? throw new ArgumentNullException(nameof(promoterPaymentBatchService));
        _promoterPaymentChequeService = promoterPaymentChequeService ?? throw new ArgumentNullException(nameof(promoterPaymentChequeService));

        CreateFileCommand = new AsyncRelayCommand(CreateFileAsync);
        RegisterMovementCommand = new AsyncRelayCommand(RegisterMovementAsync);
        AddPartyCommand = new AsyncRelayCommand(AddPartyAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        CloseSelectedFileCommand = new AsyncRelayCommand(CloseSelectedFileAsync, CanCloseSelectedFile);
        ArchiveSelectedFileCommand = new AsyncRelayCommand(ArchiveSelectedFileAsync, CanArchiveSelectedFile);
        ConfirmSettlementCommand = new AsyncRelayCommand(ConfirmSettlementAsync, CanSettleSelectedMovement);
        RejectSettlementCommand = new AsyncRelayCommand(RejectSettlementAsync, CanSettleSelectedMovement);
        RegisterOpnEntryCommand = new AsyncRelayCommand(RegisterOpnEntryAsync);
        PostSelectedOpnEntryCommand = new AsyncRelayCommand(PostSelectedOpnEntryAsync, CanPostSelectedOpnEntry);
        RegisterSdcEntryCommand = new AsyncRelayCommand(RegisterSdcEntryAsync);
        PostSelectedSdcEntryCommand = new AsyncRelayCommand(PostSelectedSdcEntryAsync, CanPostSelectedSdcEntry);
        CreateTreasuryStatementCommand = new AsyncRelayCommand(CreateTreasuryStatementAsync);
        RefreshTreasuryReconciliationCommand = new AsyncRelayCommand(RefreshTreasuryReconciliationAsync);
        AddTreasuryStatementLineCommand = new AsyncRelayCommand(AddTreasuryStatementLineAsync);
        MatchTreasuryStatementLineCommand = new AsyncRelayCommand(MatchTreasuryStatementLineAsync, CanMatchTreasuryStatementLine);
        CreateClientCommand = new AsyncRelayCommand(CreateClientAsync);
        RefreshClientSubledgerCommand = new AsyncRelayCommand(RefreshAsync);
        AllocateClientReceiptCommand = new AsyncRelayCommand(AllocateClientReceiptAsync);
        RecordClientPaymentCommand = new AsyncRelayCommand(RecordClientPaymentAsync);
        CorrectClientLedgerEntryCommand = new AsyncRelayCommand(CorrectClientLedgerEntryAsync, CanCorrectClientLedgerEntry);
        HoldSelectedSdcReceiptCommand = new AsyncRelayCommand(HoldSelectedSdcReceiptAsync);
        ReleaseSelectedSdcHoldCommand = new AsyncRelayCommand(ReleaseSelectedSdcHoldAsync);
        RegisterIncomingLoanChequeCommand = new AsyncRelayCommand(RegisterIncomingLoanChequeAsync);
        RefreshIncomingLoanChequesCommand = new AsyncRelayCommand(RefreshAsync);
        DepositIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.Deposited));
        PendingIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.PendingCollection));
        CollectIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.Collected));
        ReturnIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.Returned));
        RejectIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.Rejected));
        CancelIncomingLoanChequeCommand = new AsyncRelayCommand(() => RecordIncomingChequeEventAsync(IncomingLoanChequeEventType.Cancelled));
        RegisterOfficeDepositCommand = new AsyncRelayCommand(RegisterOfficeDepositAsync);
        RefreshOfficeDepositsCommand = new AsyncRelayCommand(RefreshAsync);
        RegisterTaxVerificationCommand = new AsyncRelayCommand(RegisterTaxVerificationAsync);
        RefreshTaxVerificationsCommand = new AsyncRelayCommand(RefreshAsync);
        PrepareDepositSettlementCommand = new AsyncRelayCommand(PrepareDepositSettlementAsync);
        RefreshDepositSettlementsCommand = new AsyncRelayCommand(RefreshAsync);
        RecordSettlementChequeEventCommand = new AsyncRelayCommand(RecordSettlementChequeEventAsync);
        ExtractPromoterEligibilityCommand = new AsyncRelayCommand(ExtractPromoterEligibilityAsync);
        CreatePromoterPaymentBatchDraftCommand = new AsyncRelayCommand(CreatePromoterPaymentBatchDraftAsync);
        ReviewSelectedPromoterPaymentBatchLineCommand = new AsyncRelayCommand(ReviewSelectedPromoterPaymentBatchLineAsync);
        ApproveSelectedPromoterPaymentBatchCommand = new AsyncRelayCommand(ApproveSelectedPromoterPaymentBatchAsync);
        RefreshPromoterPaymentBatchesCommand = new AsyncRelayCommand(RefreshPromoterPaymentBatchesAsync);
        IssuePromoterPaymentChequeCommand = new AsyncRelayCommand(IssuePromoterPaymentChequeAsync);
        RefreshPromoterPaymentReportCommand = new AsyncRelayCommand(RefreshPromoterPaymentReportAsync);
        PrintPromoterPaymentReportCommand = new AsyncRelayCommand(PrintPromoterPaymentReportAsync);
        RecordPromoterPaymentChequeEventCommand = new AsyncRelayCommand(RecordPromoterPaymentChequeEventAsync);
        RefreshPromoterPaymentChequeLifecycleCommand = new AsyncRelayCommand(RefreshPromoterPaymentChequeLifecycleAsync);
        AddPartyFileRoleCommand = new AsyncRelayCommand(AddPartyFileRoleAsync);
        RefreshPartyFileRolesCommand = new AsyncRelayCommand(RefreshAsync);
        _filesView = new ListCollectionView(Files);
        _filesView.Filter = FilterFile;

        MovementKindOptions =
        [
            new ChoiceItem<MovementKind>(MovementKind.Receipt, "مقبوض"),
            new ChoiceItem<MovementKind>(MovementKind.Expense, "مصروف")
        ];

        PaymentMethodOptions =
        [
            new ChoiceItem<PaymentMethod>(PaymentMethod.Cash, "نقداً"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.BankTransfer, "تحويل"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Cheque, "شيك"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.CertifiedCheque, "شيك مصادق عليه"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Card, "بطاقة"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Other, "أخرى")
        ];

        FundPoolOptions =
        [
            new ChoiceItem<FundPool>(FundPool.Office, "أموال المكتب"),
            new ChoiceItem<FundPool>(FundPool.ThirdParty, "أموال الغير / الأمانات")
        ];

        PartyRoleOptions =
        [
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Buyer, "مشتري"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Seller, "بائع"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Applicant, "طالب"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Representative, "ممثل"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Other, "طرف آخر")
        ];

        OpnDirectionOptions =
        [
            new ChoiceItem<LedgerDirection>(LedgerDirection.Receipt, "قبض"),
            new ChoiceItem<LedgerDirection>(LedgerDirection.Disbursement, "دفع")
        ];

        ClientTypeOptions =
        [
            new ChoiceItem<PartyType>(PartyType.Individual, "شخص طبيعي"),
            new ChoiceItem<PartyType>(PartyType.Organization, "شخص معنوي")
        ];

        DepositAccountOptions =
        [
            new ChoiceItem<TreasuryAccountCode>(TreasuryAccountCode.OPN, "OPN — حساب المكتب"),
            new ChoiceItem<TreasuryAccountCode>(TreasuryAccountCode.SDC, "SDC — حساب الزبائن")
        ];

        PartyFileRoleOptions =
        [
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Client, "زبون"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Depositor, "مودع"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.RightsHolder, "صاحب حق"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Beneficiary, "مستفيد"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Promoter, "مرقٍ عقاري"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Bank, "بنك"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.TaxCollector, "قباضة الضرائب"),
            new ChoiceItem<PartyFileRoleType>(PartyFileRoleType.Other, "آخر")
        ];

        DepositSettlementChequeEventOptions =
        [
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Issued, "إصدار الشيك"),
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Delivered, "تسليم الشيك"),
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Cleared, "صرف/خصم الشيك"),
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Returned, "إرجاع الشيك"),
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Rejected, "رفض الشيك"),
            new ChoiceItem<DepositSettlementChequeEventType>(DepositSettlementChequeEventType.Cancelled, "إلغاء الشيك")
        ];

        PromoterPaymentChequeEventOptions =
        [
            new ChoiceItem<PromoterPaymentChequeEventType>(PromoterPaymentChequeEventType.Delivered, "تسليم الشيك"),
            new ChoiceItem<PromoterPaymentChequeEventType>(PromoterPaymentChequeEventType.Cleared, "صرف/خصم الشيك"),
            new ChoiceItem<PromoterPaymentChequeEventType>(PromoterPaymentChequeEventType.Returned, "إرجاع الشيك"),
            new ChoiceItem<PromoterPaymentChequeEventType>(PromoterPaymentChequeEventType.Rejected, "رفض الشيك"),
            new ChoiceItem<PromoterPaymentChequeEventType>(PromoterPaymentChequeEventType.Cancelled, "إلغاء الشيك")
        ];
    }

    public ObservableCollection<OfficeFileRow> Files { get; } = [];
    public ObservableCollection<MovementRow> Movements { get; } = [];
    public ObservableCollection<PartyRow> Parties { get; } = [];
    public ObservableCollection<OpnLedgerRow> OpnEntries { get; } = [];
    public ObservableCollection<SdcLedgerRow> SdcEntries { get; } = [];
    public ObservableCollection<TreasuryStatementRow> TreasuryStatements { get; } = [];
    public ObservableCollection<TreasuryStatementLineRow> TreasuryStatementLines { get; } = [];
    public ObservableCollection<TreasuryMatchCandidateRow> TreasuryMatchCandidates { get; } = [];
    public ObservableCollection<SdcClientRow> SdcClients { get; } = [];
    public ObservableCollection<SdcClientSourceRow> SdcClientSourceEntries { get; } = [];
    public ObservableCollection<SdcClientLedgerRow> SdcClientLedgerRows { get; } = [];
    public ObservableCollection<PartyFileRoleRow> PartyFileRoleRows { get; } = [];
    public ObservableCollection<SdcAllocationHoldRow> SdcAllocationHoldRows { get; } = [];
    public ObservableCollection<IncomingLoanChequeRow> IncomingLoanChequeRows { get; } = [];
    public ObservableCollection<IncomingLoanChequeEventRow> IncomingChequeEventRows { get; } = [];
    public ObservableCollection<IncomingChequeSdcReceiptRow> IncomingChequeSdcReceipts { get; } = [];
    public ObservableCollection<OfficeDepositRow> OfficeDepositRows { get; } = [];
    public ObservableCollection<TaxVerificationRow> TaxVerificationRows { get; } = [];
    public ObservableCollection<DepositSettlementRow> DepositSettlementRows { get; } = [];
    public ObservableCollection<DepositSettlementChequeRow> DepositSettlementChequeRows { get; } = [];
    public ObservableCollection<PromoterPaymentCandidateRow> PromoterPaymentCandidateRows { get; } = [];
    public ObservableCollection<PromoterPaymentBlockedRow> PromoterPaymentBlockedRows { get; } = [];
    public ObservableCollection<PromoterPaymentBatchRow> PromoterPaymentBatchRows { get; } = [];
    public ObservableCollection<PromoterPaymentBatchLineRow> PromoterPaymentBatchLineRows { get; } = [];
    public ObservableCollection<PromoterPaymentReportLineRow> PromoterPaymentReportLineRows { get; } = [];
    public ObservableCollection<PromoterPaymentChequeEventRow> PromoterPaymentChequeEventRows { get; } = [];
    public ICollectionView FilesView => _filesView;

    public IReadOnlyList<ChoiceItem<MovementKind>> MovementKindOptions { get; }
    public IReadOnlyList<ChoiceItem<PaymentMethod>> PaymentMethodOptions { get; }
    public IReadOnlyList<ChoiceItem<FundPool>> FundPoolOptions { get; }
    public IReadOnlyList<ChoiceItem<OfficePartyRole>> PartyRoleOptions { get; }
    public IReadOnlyList<ChoiceItem<LedgerDirection>> OpnDirectionOptions { get; }
    public IReadOnlyList<ChoiceItem<PartyType>> ClientTypeOptions { get; }
    public IReadOnlyList<ChoiceItem<PartyFileRoleType>> PartyFileRoleOptions { get; }
    public IReadOnlyList<ChoiceItem<TreasuryAccountCode>> DepositAccountOptions { get; }
    public IReadOnlyList<ChoiceItem<DepositSettlementChequeEventType>> DepositSettlementChequeEventOptions { get; }
    public IReadOnlyList<ChoiceItem<PromoterPaymentChequeEventType>> PromoterPaymentChequeEventOptions { get; }
    public IReadOnlyList<ChoiceItem<Guid>> PromoterChequeClearingEntryOptions { get => _promoterChequeClearingEntryOptions; private set => SetProperty(ref _promoterChequeClearingEntryOptions, value); }
    public IReadOnlyList<ChoiceItem<Guid>> SettlementClearingEntryOptions { get; private set; } = [];
    public IReadOnlyList<OfficeDepositRow> SettlementDepositOptions { get; private set; } = [];
    public IReadOnlyList<ChoiceItem<Guid>> PromoterEligibilityOptions { get; private set; } = [];
    public IReadOnlyList<ChoiceItem<PromoterPaymentBatchLineDecision>> PromoterBatchLineDecisionOptions { get; } =
    [
        new ChoiceItem<PromoterPaymentBatchLineDecision>(PromoterPaymentBatchLineDecision.Included, "إدراج"),
        new ChoiceItem<PromoterPaymentBatchLineDecision>(PromoterPaymentBatchLineDecision.Excluded, "استبعاد"),
        new ChoiceItem<PromoterPaymentBatchLineDecision>(PromoterPaymentBatchLineDecision.Deferred, "تأجيل")
    ];

    public ICommand CreateFileCommand { get; }
    public ICommand RegisterMovementCommand { get; }
    public ICommand AddPartyCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand CloseSelectedFileCommand { get; }
    public ICommand ArchiveSelectedFileCommand { get; }
    public ICommand ConfirmSettlementCommand { get; }
    public ICommand RejectSettlementCommand { get; }
    public ICommand RegisterOpnEntryCommand { get; }
    public ICommand PostSelectedOpnEntryCommand { get; }
    public ICommand RegisterSdcEntryCommand { get; }
    public ICommand PostSelectedSdcEntryCommand { get; }
    public ICommand CreateTreasuryStatementCommand { get; }
    public ICommand RefreshTreasuryReconciliationCommand { get; }
    public ICommand AddTreasuryStatementLineCommand { get; }
    public ICommand MatchTreasuryStatementLineCommand { get; }
    public ICommand CreateClientCommand { get; }
    public ICommand RefreshClientSubledgerCommand { get; }
    public ICommand AllocateClientReceiptCommand { get; }
    public ICommand RecordClientPaymentCommand { get; }
    public ICommand CorrectClientLedgerEntryCommand { get; }
    public ICommand AddPartyFileRoleCommand { get; }
    public ICommand RefreshPartyFileRolesCommand { get; }
    public ICommand HoldSelectedSdcReceiptCommand { get; }
    public ICommand ReleaseSelectedSdcHoldCommand { get; }
    public ICommand RegisterIncomingLoanChequeCommand { get; }
    public ICommand RefreshIncomingLoanChequesCommand { get; }
    public ICommand DepositIncomingLoanChequeCommand { get; }
    public ICommand PendingIncomingLoanChequeCommand { get; }
    public ICommand CollectIncomingLoanChequeCommand { get; }
    public ICommand ReturnIncomingLoanChequeCommand { get; }
    public ICommand RejectIncomingLoanChequeCommand { get; }
    public ICommand CancelIncomingLoanChequeCommand { get; }
    public ICommand RegisterOfficeDepositCommand { get; }
    public ICommand RefreshOfficeDepositsCommand { get; }
    public ICommand RegisterTaxVerificationCommand { get; }
    public ICommand RefreshTaxVerificationsCommand { get; }
    public ICommand PrepareDepositSettlementCommand { get; }
    public ICommand RefreshDepositSettlementsCommand { get; }
    public ICommand RecordSettlementChequeEventCommand { get; }
    public ICommand ExtractPromoterEligibilityCommand { get; }
    public ICommand CreatePromoterPaymentBatchDraftCommand { get; }
    public ICommand ReviewSelectedPromoterPaymentBatchLineCommand { get; }
    public ICommand ApproveSelectedPromoterPaymentBatchCommand { get; }
    public ICommand RefreshPromoterPaymentBatchesCommand { get; }
    public ICommand IssuePromoterPaymentChequeCommand { get; }
    public ICommand RefreshPromoterPaymentReportCommand { get; }
    public ICommand PrintPromoterPaymentReportCommand { get; }
    public ICommand RecordPromoterPaymentChequeEventCommand { get; }
    public ICommand RefreshPromoterPaymentChequeLifecycleCommand { get; }

    public string NewFileReference
    {
        get => _newFileReference;
        set => SetProperty(ref _newFileReference, value);
    }

    public string NewFileTitle
    {
        get => _newFileTitle;
        set => SetProperty(ref _newFileTitle, value);
    }

    public DateTime? NewFileDate
    {
        get => _newFileDate;
        set => SetProperty(ref _newFileDate, value);
    }

    public Guid? SelectedMovementFileId
    {
        get => _selectedMovementFileId;
        set
        {
            if (SetProperty(ref _selectedMovementFileId, value))
            {
                (CloseSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (ArchiveSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public string FileSearchText
    {
        get => _fileSearchText;
        set
        {
            if (SetProperty(ref _fileSearchText, value))
            {
                _filesView.Refresh();
            }
        }
    }

    public Guid? SelectedMovementId
    {
        get => _selectedMovementId;
        set
        {
            if (SetProperty(ref _selectedMovementId, value))
            {
                (ConfirmSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (RejectSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public string SettlementNoteText
    {
        get => _settlementNoteText;
        set => SetProperty(ref _settlementNoteText, value);
    }

    public string OpnAmountText
    {
        get => _opnAmountText;
        set => SetProperty(ref _opnAmountText, value);
    }

    public string OpnReference
    {
        get => _opnReference;
        set => SetProperty(ref _opnReference, value);
    }

    public string OpnNotes
    {
        get => _opnNotes;
        set => SetProperty(ref _opnNotes, value);
    }

    public DateTime? OpnDate
    {
        get => _opnDate;
        set => SetProperty(ref _opnDate, value);
    }

    public LedgerDirection SelectedOpnDirection
    {
        get => _selectedOpnDirection;
        set => SetProperty(ref _selectedOpnDirection, value);
    }

    public Guid? SelectedOpnEntryId
    {
        get => _selectedOpnEntryId;
        set
        {
            if (SetProperty(ref _selectedOpnEntryId, value))
                (PostSelectedOpnEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string OpnEvidenceReference
    {
        get => _opnEvidenceReference;
        set => SetProperty(ref _opnEvidenceReference, value);
    }

    public string OpnBalanceText
    {
        get => _opnBalanceText;
        private set => SetProperty(ref _opnBalanceText, value);
    }

    public string SdcAmountText
    {
        get => _sdcAmountText;
        set => SetProperty(ref _sdcAmountText, value);
    }

    public string SdcReference
    {
        get => _sdcReference;
        set => SetProperty(ref _sdcReference, value);
    }

    public string SdcNotes
    {
        get => _sdcNotes;
        set => SetProperty(ref _sdcNotes, value);
    }

    public DateTime? SdcDate
    {
        get => _sdcDate;
        set => SetProperty(ref _sdcDate, value);
    }

    public LedgerDirection SelectedSdcDirection
    {
        get => _selectedSdcDirection;
        set => SetProperty(ref _selectedSdcDirection, value);
    }

    public Guid? SelectedSdcEntryId
    {
        get => _selectedSdcEntryId;
        set
        {
            if (SetProperty(ref _selectedSdcEntryId, value))
                (PostSelectedSdcEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string SdcEvidenceReference
    {
        get => _sdcEvidenceReference;
        set => SetProperty(ref _sdcEvidenceReference, value);
    }

    public string SdcBalanceText
    {
        get => _sdcBalanceText;
        private set => SetProperty(ref _sdcBalanceText, value);
    }

    public IReadOnlyList<ChoiceItem<TreasuryAccountCode>> TreasuryAccountOptions { get; } =
    [
        new(TreasuryAccountCode.OPN, "حساب المكتب OPN"),
        new(TreasuryAccountCode.SDC, "حساب الزبائن SDC")
    ];

    public TreasuryAccountCode SelectedReconciliationAccount
    {
        get => _selectedReconciliationAccount;
        set => SetProperty(ref _selectedReconciliationAccount, value);
    }

    public string StatementReference { get => _statementReference; set => SetProperty(ref _statementReference, value); }
    public DateTime? StatementPeriodStart { get => _statementPeriodStart; set => SetProperty(ref _statementPeriodStart, value); }
    public DateTime? StatementPeriodEnd { get => _statementPeriodEnd; set => SetProperty(ref _statementPeriodEnd, value); }
    public string StatementOpeningBalanceText { get => _statementOpeningBalanceText; set => SetProperty(ref _statementOpeningBalanceText, value); }
    public string StatementClosingBalanceText { get => _statementClosingBalanceText; set => SetProperty(ref _statementClosingBalanceText, value); }

    public Guid? SelectedStatementId
    {
        get => _selectedStatementId;
        set => SetProperty(ref _selectedStatementId, value);
    }

    public string StatementLineAmountText { get => _statementLineAmountText; set => SetProperty(ref _statementLineAmountText, value); }
    public DateTime? StatementLineDate { get => _statementLineDate; set => SetProperty(ref _statementLineDate, value); }
    public LedgerDirection SelectedStatementLineDirection { get => _selectedStatementLineDirection; set => SetProperty(ref _selectedStatementLineDirection, value); }
    public string StatementLineReference { get => _statementLineReference; set => SetProperty(ref _statementLineReference, value); }
    public string StatementLineDescription { get => _statementLineDescription; set => SetProperty(ref _statementLineDescription, value); }

    public Guid? SelectedStatementLineId
    {
        get => _selectedStatementLineId;
        set
        {
            if (SetProperty(ref _selectedStatementLineId, value))
                (MatchTreasuryStatementLineCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public Guid? SelectedReconciliationLedgerEntryId
    {
        get => _selectedReconciliationLedgerEntryId;
        set
        {
            if (SetProperty(ref _selectedReconciliationLedgerEntryId, value))
                (MatchTreasuryStatementLineCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string ReconciliationSummaryText
    {
        get => _reconciliationSummaryText;
        private set => SetProperty(ref _reconciliationSummaryText, value);
    }

    public MovementKind SelectedMovementKind
    {
        get => _selectedMovementKind;
        set => SetProperty(ref _selectedMovementKind, value);
    }

    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public FundPool SelectedFundPool
    {
        get => _selectedFundPool;
        set => SetProperty(ref _selectedFundPool, value);
    }

    public OfficePartyRole SelectedPartyRole
    {
        get => _selectedPartyRole;
        set => SetProperty(ref _selectedPartyRole, value);
    }

    public string MovementAmountText
    {
        get => _movementAmountText;
        set => SetProperty(ref _movementAmountText, value);
    }

    public string MovementReference
    {
        get => _movementReference;
        set => SetProperty(ref _movementReference, value);
    }

    public string MovementNotes
    {
        get => _movementNotes;
        set => SetProperty(ref _movementNotes, value);
    }

    public DateTime? MovementDate
    {
        get => _movementDate;
        set => SetProperty(ref _movementDate, value);
    }

    public string PartyFullName
    {
        get => _partyFullName;
        set => SetProperty(ref _partyFullName, value);
    }

    public string NewClientName { get => _newClientName; set => SetProperty(ref _newClientName, value); }
    public PartyType SelectedClientType { get => _selectedClientType; set => SetProperty(ref _selectedClientType, value); }

    public Guid? SelectedClientId
    {
        get => _selectedClientId;
        set => SetProperty(ref _selectedClientId, value);
    }

    public Guid? SelectedClientSourceLedgerEntryId
    {
        get => _selectedClientSourceLedgerEntryId;
        set => SetProperty(ref _selectedClientSourceLedgerEntryId, value);
    }

    public Guid? SelectedClientLedgerEntryId
    {
        get => _selectedClientLedgerEntryId;
        set
        {
            if (SetProperty(ref _selectedClientLedgerEntryId, value))
                (CorrectClientLedgerEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string ClientAmountText { get => _clientAmountText; set => SetProperty(ref _clientAmountText, value); }
    public DateTime? ClientEventDate { get => _clientEventDate; set => SetProperty(ref _clientEventDate, value); }
    public string ClientReference { get => _clientReference; set => SetProperty(ref _clientReference, value); }
    public string ClientNotes { get => _clientNotes; set => SetProperty(ref _clientNotes, value); }
    public string ClientCorrectionAmountText { get => _clientCorrectionAmountText; set => SetProperty(ref _clientCorrectionAmountText, value); }
    public DateTime? ClientCorrectionDate { get => _clientCorrectionDate; set => SetProperty(ref _clientCorrectionDate, value); }
    public string ClientCorrectionReason { get => _clientCorrectionReason; set => SetProperty(ref _clientCorrectionReason, value); }

    public string HoldAmountText { get => _holdAmountText; set => SetProperty(ref _holdAmountText, value); }
    public string HoldReason { get => _holdReason; set => SetProperty(ref _holdReason, value); }
    public Guid? SelectedHoldId { get => _selectedHoldId; set => SetProperty(ref _selectedHoldId, value); }
    public string ReleaseAmountText { get => _releaseAmountText; set => SetProperty(ref _releaseAmountText, value); }
    public string ReleaseReason { get => _releaseReason; set => SetProperty(ref _releaseReason, value); }

    public TreasuryAccountCode? SelectedDepositAccountCode
    {
        get => _selectedDepositAccountCode;
        set
        {
            if (SetProperty(ref _selectedDepositAccountCode, value)
                && value != TreasuryAccountCode.SDC)
                SelectedDepositSourceLedgerEntryId = null;
        }
    }
    public Guid? SelectedDepositOfficeFileId { get => _selectedDepositOfficeFileId; set => SetProperty(ref _selectedDepositOfficeFileId, value); }
    public Guid? SelectedDepositorPartyId { get => _selectedDepositorPartyId; set => SetProperty(ref _selectedDepositorPartyId, value); }
    public Guid? SelectedBeneficiaryPartyId { get => _selectedBeneficiaryPartyId; set => SetProperty(ref _selectedBeneficiaryPartyId, value); }
    public string DepositAmountText { get => _depositAmountText; set => SetProperty(ref _depositAmountText, value); }
    public DateTime? DepositDate { get => _depositDate; set => SetProperty(ref _depositDate, value); }
    public string DepositReference { get => _depositReference; set => SetProperty(ref _depositReference, value); }
    public string DepositNotes { get => _depositNotes; set => SetProperty(ref _depositNotes, value); }
    public Guid? SelectedDepositSourceLedgerEntryId { get => _selectedDepositSourceLedgerEntryId; set => SetProperty(ref _selectedDepositSourceLedgerEntryId, value); }
    public IReadOnlyList<ChoiceItem<Guid>> DepositSourceReceiptOptions { get => _depositSourceReceiptOptions; private set => SetProperty(ref _depositSourceReceiptOptions, value); }
    public Guid? SelectedTaxVerificationDepositId { get => _selectedTaxVerificationDepositId; set => SetProperty(ref _selectedTaxVerificationDepositId, value); }
    public Guid? SelectedTaxOfficePartyId { get => _selectedTaxOfficePartyId; set => SetProperty(ref _selectedTaxOfficePartyId, value); }
    public string TaxDocumentReference { get => _taxDocumentReference; set => SetProperty(ref _taxDocumentReference, value); }
    public DateTime? TaxDocumentDate { get => _taxDocumentDate; set => SetProperty(ref _taxDocumentDate, value); }
    public string DocumentedTaxDebtAmountText { get => _documentedTaxDebtAmountText; set => SetProperty(ref _documentedTaxDebtAmountText, value); }
    public string TaxVerificationNotes { get => _taxVerificationNotes; set => SetProperty(ref _taxVerificationNotes, value); }

    public Guid? SelectedSettlementDepositId { get => _selectedSettlementDepositId; set => SetProperty(ref _selectedSettlementDepositId, value); }
    public Guid? SelectedEligibilityPromoterId { get => _selectedEligibilityPromoterId; set => SetProperty(ref _selectedEligibilityPromoterId, value); }
    public DateTime? PromoterEligibilityPeriodStart { get => _promoterEligibilityPeriodStart; set => SetProperty(ref _promoterEligibilityPeriodStart, value); }
    public DateTime? PromoterEligibilityPeriodEnd { get => _promoterEligibilityPeriodEnd; set => SetProperty(ref _promoterEligibilityPeriodEnd, value); }
    public string PromoterEligibilitySummaryText { get => _promoterEligibilitySummaryText; private set => SetProperty(ref _promoterEligibilitySummaryText, value); }
    public Guid? SelectedPromoterPaymentBatchId
    {
        get => _selectedPromoterPaymentBatchId;
        set
        {
            if (SetProperty(ref _selectedPromoterPaymentBatchId, value))
                RefreshSelectedPromoterPaymentBatchLines();
        }
    }
    public Guid? SelectedPromoterPaymentBatchLineId
    {
        get => _selectedPromoterPaymentBatchLineId;
        set
        {
            if (SetProperty(ref _selectedPromoterPaymentBatchLineId, value))
            {
                var line = PromoterPaymentBatchLineRows.FirstOrDefault(item => item.Id == value);
                if (line is not null)
                {
                    SelectedBatchLineDecision = line.Decision;
                    BatchLineAmountText = line.ProposedAmountText;
                    BatchLineReviewReason = line.ReviewReason;
                }
            }
        }
    }
    public PromoterPaymentBatchLineDecision SelectedBatchLineDecision
    {
        get => _selectedBatchLineDecision;
        set => SetProperty(ref _selectedBatchLineDecision, value);
    }
    public string BatchLineAmountText { get => _batchLineAmountText; set => SetProperty(ref _batchLineAmountText, value); }
    public string BatchLineReviewReason { get => _batchLineReviewReason; set => SetProperty(ref _batchLineReviewReason, value); }
    public string PromoterBatchSummaryText { get => _promoterBatchSummaryText; private set => SetProperty(ref _promoterBatchSummaryText, value); }
    public string PromoterOutgoingChequeNumber { get => _promoterOutgoingChequeNumber; set => SetProperty(ref _promoterOutgoingChequeNumber, value); }
    public DateTime? PromoterOutgoingChequeDate { get => _promoterOutgoingChequeDate; set => SetProperty(ref _promoterOutgoingChequeDate, value); }
    public string PromoterChequeSummaryText { get => _promoterChequeSummaryText; private set => SetProperty(ref _promoterChequeSummaryText, value); }
    public PromoterPaymentChequeEventType SelectedPromoterChequeEventType { get => _selectedPromoterChequeEventType; set => SetProperty(ref _selectedPromoterChequeEventType, value); }
    public string PromoterChequeEventEvidenceReference { get => _promoterChequeEventEvidenceReference; set => SetProperty(ref _promoterChequeEventEvidenceReference, value); }
    public string PromoterChequeEventNotes { get => _promoterChequeEventNotes; set => SetProperty(ref _promoterChequeEventNotes, value); }
    public Guid? SelectedPromoterChequeClearingEntryId { get => _selectedPromoterChequeClearingEntryId; set => SetProperty(ref _selectedPromoterChequeClearingEntryId, value); }
    public string PromoterChequeLifecycleSummaryText { get => _promoterChequeLifecycleSummaryText; private set => SetProperty(ref _promoterChequeLifecycleSummaryText, value); }
    public Guid? SelectedDepositSettlementId
    {
        get => _selectedDepositSettlementId;
        set
        {
            if (SetProperty(ref _selectedDepositSettlementId, value))
                RefreshDepositSettlementChequeRows(_loadedDepositSettlements, _loadedSettlementParties);
        }
    }
    public Guid? SelectedSettlementChequeId
    {
        get => _selectedSettlementChequeId;
        set
        {
            if (SetProperty(ref _selectedSettlementChequeId, value))
                RefreshSettlementClearingEntryOptions();
        }
    }
    public DepositSettlementChequeEventType SelectedSettlementChequeEventType { get => _selectedSettlementChequeEventType; set => SetProperty(ref _selectedSettlementChequeEventType, value); }
    public DateTime? SettlementChequeDate { get => _settlementChequeDate; set => SetProperty(ref _settlementChequeDate, value); }
    public DateTime? SettlementChequeEventDate { get => _settlementChequeEventDate; set => SetProperty(ref _settlementChequeEventDate, value); }
    public string SettlementChequeNumber { get => _settlementChequeNumber; set => SetProperty(ref _settlementChequeNumber, value); }
    public string SettlementChequeEvidenceReference { get => _settlementChequeEvidenceReference; set => SetProperty(ref _settlementChequeEvidenceReference, value); }
    public string SettlementChequeNotes { get => _settlementChequeNotes; set => SetProperty(ref _settlementChequeNotes, value); }
    public Guid? SelectedSettlementClearingEntryId { get => _selectedSettlementClearingEntryId; set => SetProperty(ref _selectedSettlementClearingEntryId, value); }
    public string DepositSettlementSummaryText { get => _depositSettlementSummaryText; private set => SetProperty(ref _depositSettlementSummaryText, value); }

    public Guid? SelectedIncomingChequeId { get => _selectedIncomingChequeId; set => SetProperty(ref _selectedIncomingChequeId, value); }
    public Guid? SelectedChequeBankPartyId { get => _selectedChequeBankPartyId; set => SetProperty(ref _selectedChequeBankPartyId, value); }
    public Guid? SelectedChequeBorrowerPartyId { get => _selectedChequeBorrowerPartyId; set => SetProperty(ref _selectedChequeBorrowerPartyId, value); }
    public Guid? SelectedChequePromoterPartyId { get => _selectedChequePromoterPartyId; set => SetProperty(ref _selectedChequePromoterPartyId, value); }
    public Guid? SelectedChequeOfficeFileId { get => _selectedChequeOfficeFileId; set => SetProperty(ref _selectedChequeOfficeFileId, value); }
    public Guid? SelectedChequeSdcEntryId { get => _selectedChequeSdcEntryId; set => SetProperty(ref _selectedChequeSdcEntryId, value); }
    public string IncomingChequeNumber { get => _incomingChequeNumber; set => SetProperty(ref _incomingChequeNumber, value); }
    public DateTime? IncomingChequeDate { get => _incomingChequeDate; set => SetProperty(ref _incomingChequeDate, value); }
    public string ApprovedLoanAmountText { get => _approvedLoanAmountText; set => SetProperty(ref _approvedLoanAmountText, value); }
    public string ReleasedLoanAmountText { get => _releasedLoanAmountText; set => SetProperty(ref _releasedLoanAmountText, value); }
    public string IncomingChequeAmountText { get => _incomingChequeAmountText; set => SetProperty(ref _incomingChequeAmountText, value); }
    public string IncomingLoanReference { get => _incomingLoanReference; set => SetProperty(ref _incomingLoanReference, value); }
    public string IncomingChequeProjectReference { get => _incomingChequeProjectReference; set => SetProperty(ref _incomingChequeProjectReference, value); }
    public string IncomingChequePropertyReference { get => _incomingChequePropertyReference; set => SetProperty(ref _incomingChequePropertyReference, value); }
    public string IncomingChequeReceiptReference { get => _incomingChequeReceiptReference; set => SetProperty(ref _incomingChequeReceiptReference, value); }
    public string ChequeEventReference { get => _chequeEventReference; set => SetProperty(ref _chequeEventReference, value); }
    public string ChequeEventReason { get => _chequeEventReason; set => SetProperty(ref _chequeEventReason, value); }

    public string ClientLedgerSummaryText
    {
        get => _clientLedgerSummaryText;
        private set => SetProperty(ref _clientLedgerSummaryText, value);
    }

    public Guid? SelectedClientOfficeFileId { get => _selectedClientOfficeFileId; set => SetProperty(ref _selectedClientOfficeFileId, value); }
    public Guid? SelectedPromoterPartyId { get => _selectedPromoterPartyId; set => SetProperty(ref _selectedPromoterPartyId, value); }
    public Guid? SelectedRightsHolderPartyId { get => _selectedRightsHolderPartyId; set => SetProperty(ref _selectedRightsHolderPartyId, value); }
    public string ClientProjectReference { get => _clientProjectReference; set => SetProperty(ref _clientProjectReference, value); }
    public string ClientPropertyUnitReference { get => _clientPropertyUnitReference; set => SetProperty(ref _clientPropertyUnitReference, value); }
    public Guid? SelectedRolePartyId { get => _selectedRolePartyId; set => SetProperty(ref _selectedRolePartyId, value); }
    public Guid? SelectedRoleOfficeFileId { get => _selectedRoleOfficeFileId; set => SetProperty(ref _selectedRoleOfficeFileId, value); }
    public PartyFileRoleType SelectedPartyFileRole { get => _selectedPartyFileRole; set => SetProperty(ref _selectedPartyFileRole, value); }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public int TotalFiles
    {
        get => _totalFiles;
        private set => SetProperty(ref _totalFiles, value);
    }

    public int OpenFiles
    {
        get => _openFiles;
        private set => SetProperty(ref _openFiles, value);
    }

    public void ReportBackupStatus(string message)
    {
        StatusMessage = message;
    }

    public int TotalMovements
    {
        get => _totalMovements;
        private set => SetProperty(ref _totalMovements, value);
    }

    public async Task InitializeAsync()
    {
        await RefreshAsync();
        StatusMessage = "تم فتح قاعدة البيانات المحلية المشفّرة. تُحفظ التغييرات على هذا الجهاز.";
    }

    private async Task RegisterOpnEntryAsync()
    {
        try
        {
            if (OpnDate is null)
            {
                StatusMessage = "حدد تاريخ حركة حساب OPN.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(OpnAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً صحيحاً بمنزلتين عشريتين كحد أقصى.";
                return;
            }

            var occurredOn = DateOnly.FromDateTime(OpnDate.Value);
            var money = Money.FromDinars(amount);
            var candidates = await _opnLedger.ListByDirectionAmountAndDateAsync(
                SelectedOpnDirection, money, occurredOn);
            TreasuryEntryGuard.EnsureNoDuplicateOperation(
                candidates, TreasuryAccountCode.OPN, SelectedOpnDirection,
                money, occurredOn, OpnReference);

            var entry = await _opnLedger.RegisterPendingAsync(
                SelectedOpnDirection,
                money,
                occurredOn,
                OpnReference,
                OpnNotes);

            OpnAmountText = string.Empty;
            OpnReference = string.Empty;
            OpnNotes = string.Empty;
            await RefreshAsync();
            SelectedOpnEntryId = entry.Id;
            StatusMessage = "سُجلت حركة OPN بانتظار مرجع الإثبات؛ لم تدخل في الرصيد بعد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حركة OPN: {exception.Message}";
        }
    }

    private bool CanPostSelectedOpnEntry() =>
        SelectedOpnEntryId is Guid id
        && OpnEntries.Any(entry => entry.Id == id && entry.StatusLabel == "قيد الإثبات");

    private async Task PostSelectedOpnEntryAsync()
    {
        if (SelectedOpnEntryId is not Guid id)
        {
            StatusMessage = "اختر حركة OPN من الجدول أولاً.";
            return;
        }

        try
        {
            var pendingEntry = await _opnLedger.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("حركة OPN المحددة لم تعد موجودة.");
            if (pendingEntry.Direction == LedgerDirection.Disbursement)
            {
                var postedBalance = await _opnLedger.GetPostedBalanceAsync();
                TreasuryEntryGuard.EnsureDisbursementCovered(
                    TreasuryAccountCode.OPN, postedBalance, pendingEntry.Amount);
            }

            await _opnLedger.PostAsync(id, OpnEvidenceReference);
            OpnEvidenceReference = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم ترحيل حركة OPN بعد تسجيل مرجع الإثبات وإعادة احتساب الرصيد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر ترحيل حركة OPN: {exception.Message}";
        }
    }

    private async Task RegisterSdcEntryAsync()
    {
        try
        {
            if (SdcDate is null)
            {
                StatusMessage = "حدد تاريخ حركة حساب SDC.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(SdcAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً صحيحاً بمنزلتين عشريتين كحد أقصى.";
                return;
            }

            var occurredOn = DateOnly.FromDateTime(SdcDate.Value);
            var money = Money.FromDinars(amount);
            var candidates = await _sdcLedger.ListByDirectionAmountAndDateAsync(
                SelectedSdcDirection, money, occurredOn);
            TreasuryEntryGuard.EnsureNoDuplicateOperation(
                candidates, TreasuryAccountCode.SDC, SelectedSdcDirection,
                money, occurredOn, SdcReference);

            var entry = await _sdcLedger.RegisterPendingAsync(
                SelectedSdcDirection,
                money,
                occurredOn,
                SdcReference,
                SdcNotes);

            SdcAmountText = string.Empty;
            SdcReference = string.Empty;
            SdcNotes = string.Empty;
            await RefreshAsync();
            SelectedSdcEntryId = entry.Id;
            StatusMessage = "سُجلت حركة SDC قيد الإثبات؛ لا تدخل في الرصيد حتى يثبت القيد الفعلي في كشف الحساب.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حركة SDC: {exception.Message}";
        }
    }

    private bool CanPostSelectedSdcEntry() =>
        SelectedSdcEntryId is Guid id
        && SdcEntries.Any(entry => entry.Id == id && entry.StatusLabel == "قيد الإثبات");

    private async Task PostSelectedSdcEntryAsync()
    {
        if (SelectedSdcEntryId is not Guid id)
        {
            StatusMessage = "اختر حركة SDC من الجدول أولاً.";
            return;
        }

        try
        {
            var pendingEntry = await _sdcLedger.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("حركة SDC المحددة لم تعد موجودة.");
            if (pendingEntry.Direction == LedgerDirection.Disbursement)
            {
                var postedBalance = await _sdcLedger.GetPostedBalanceAsync();
                TreasuryEntryGuard.EnsureDisbursementCovered(
                    TreasuryAccountCode.SDC, postedBalance, pendingEntry.Amount);
            }

            await _sdcLedger.PostAsync(id, SdcEvidenceReference);
            SdcEvidenceReference = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم ترحيل حركة SDC بعد إدخال مرجع إثبات القيد الفعلي في كشف الحساب.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر ترحيل حركة SDC: {exception.Message}";
        }
    }

    private async Task CreateFileAsync()
    {
        try
        {
            if (NewFileDate is null)
            {
                StatusMessage = "يرجى تحديد تاريخ فتح الملف.";
                return;
            }

            var file = await _workspace.CreateFileAsync(
                new CreateOfficeFileRequest(
                    NewFileReference,
                    NewFileTitle,
                    DateOnly.FromDateTime(NewFileDate.Value)));

            NewFileReference = string.Empty;
            NewFileTitle = string.Empty;
            await RefreshAsync();
            SelectedMovementFileId = file.Id;
            StatusMessage = $"تمت إضافة الملف {file.Reference} وحفظه محلياً.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إضافة الملف: {exception.Message}";
        }
    }

    private bool FilterFile(object item)
    {
        if (item is not OfficeFileRow file)
            return false;

        var query = FileSearchText.Trim();
        if (query.Length == 0)
            return true;

        return file.Reference.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || file.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool CanCloseSelectedFile() =>
        SelectedMovementFileId is Guid id
        && Files.Any(file => file.Id == id && file.StatusLabel == "مفتوح");

    private bool CanArchiveSelectedFile() =>
        SelectedMovementFileId is Guid id
        && Files.Any(file => file.Id == id && file.StatusLabel == "مغلق");

    private async Task CloseSelectedFileAsync()
    {
        if (SelectedMovementFileId is not Guid id)
        {
            StatusMessage = "اختر ملفاً أولاً.";
            return;
        }

        try
        {
            var file = await _workspace.CloseFileAsync(id);
            await RefreshAsync();
            StatusMessage = $"تم غلق الملف {file.Reference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر غلق الملف: {exception.Message}";
        }
    }

    private async Task ArchiveSelectedFileAsync()
    {
        if (SelectedMovementFileId is not Guid id)
        {
            StatusMessage = "اختر ملفاً أولاً.";
            return;
        }

        try
        {
            var file = await _workspace.ArchiveFileAsync(id);
            await RefreshAsync();
            StatusMessage = $"تمت أرشفة الملف {file.Reference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذرت أرشفة الملف: {exception.Message}";
        }
    }

    private async Task RegisterMovementAsync()
    {
        try
        {
            if (SelectedMovementFileId is null)
            {
                StatusMessage = "اختر الملف المرتبط بالحركة.";
                return;
            }

            if (MovementDate is null)
            {
                StatusMessage = "حدد تاريخ الحركة.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(MovementAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً بمنزلتين عشريتين كحد أقصى، دون فواصل آلاف. مثال: 1250,50 أو 1250.50.";
                return;
            }

            var movement = await _workspace.RegisterMovementAsync(
                new RegisterCashMovementRequest(
                    SelectedMovementFileId.Value,
                    SelectedMovementKind,
                    SelectedPaymentMethod,
                    SelectedFundPool,
                    amount,
                    DateOnly.FromDateTime(MovementDate.Value),
                    MovementReference,
                    MovementNotes));

            MovementAmountText = string.Empty;
            MovementReference = string.Empty;
            MovementNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم تسجيل الحركة {movement.Id.ToString("N")[..8]} كإدخال غير مؤكد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل الحركة: {exception.Message}";
        }
    }

    private bool CanSettleSelectedMovement() =>
        SelectedMovementId is Guid id
        && Movements.Any(movement => movement.Id == id && movement.SettlementStatusLabel == "مسجل وغير مؤكد");

    private async Task ConfirmSettlementAsync()
    {
        if (SelectedMovementId is not Guid id)
        {
            StatusMessage = "اختر حركة من الجدول أولاً.";
            return;
        }

        try
        {
            var movement = await _workspace.ConfirmSettlementAsync(id, SettlementNoteText);
            SettlementNoteText = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم تأكيد الحركة يدوياً. مرجع الإثبات: {movement.SettlementNote}";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تأكيد الحركة: {exception.Message}";
        }
    }

    private async Task RejectSettlementAsync()
    {
        if (SelectedMovementId is not Guid id)
        {
            StatusMessage = "اختر حركة من الجدول أولاً.";
            return;
        }

        try
        {
            var movement = await _workspace.RejectSettlementAsync(id, SettlementNoteText);
            SettlementNoteText = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم رفض تسوية الحركة. السبب: {movement.SettlementNote}";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر رفض التسوية: {exception.Message}";
        }
    }

    private async Task AddPartyAsync()
    {
        try
        {
            if (SelectedMovementFileId is null)
            {
                StatusMessage = "اختر الملف الذي تريد ربط الطرف به.";
                return;
            }

            var party = await _partyService.AddPartyAsync(
                new AddOfficePartyRequest(
                    SelectedMovementFileId.Value,
                    PartyFullName,
                    SelectedPartyRole));

            PartyFullName = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تمت إضافة الطرف {party.FullName} إلى الملف {party.OfficeFileReference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إضافة الطرف: {exception.Message}";
        }
    }

    private async Task CreateClientAsync()
    {
        try
        {
            var client = await _clientSubledger.CreateClientAsync(
                NewClientName, SelectedClientType, null);
            NewClientName = string.Empty;
            await RefreshAsync();
            SelectedClientId = client.Id;
            await RefreshClientSubledgerAsync();
            StatusMessage = $"تم إنشاء الطرف: {client.DisplayName}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إنشاء سجل الزبون: {exception.Message}";
        }
    }

    private async Task AllocateClientReceiptAsync()
    {
        try
        {
            if (SelectedClientId is not Guid clientId
                || SelectedClientSourceLedgerEntryId is not Guid sourceId
                || ClientEventDate is null
                || !MoneyInputParser.TryParsePositiveDinars(ClientAmountText, out var amount))
            {
                StatusMessage = "اختر الزبون وحركة SDC المرحلة، وحدد التاريخ وأدخل مبلغاً موجباً.";
                return;
            }

            await _clientSubledger.AllocateReceiptAsync(
                clientId, sourceId, Money.FromDinars(amount),
                DateOnly.FromDateTime(ClientEventDate.Value), ClientReference, ClientNotes,
                CancellationToken.None, SelectedClientOfficeFileId, SelectedPromoterPartyId,
                SelectedRightsHolderPartyId, ClientProjectReference, ClientPropertyUnitReference);
            ClientAmountText = string.Empty;
            ClientReference = string.Empty;
            ClientNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم تخصيص جزء من مقبوض SDC للزبون. بقي غير المخصص ظاهراً في الملخص.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تخصيص المقبوض للزبون: {exception.Message}";
        }
    }

    private async Task RecordClientPaymentAsync()
    {
        try
        {
            if (SelectedClientId is not Guid clientId
                || SelectedClientSourceLedgerEntryId is not Guid sourceId
                || ClientEventDate is null
                || !MoneyInputParser.TryParsePositiveDinars(ClientAmountText, out var amount))
            {
                StatusMessage = "اختر الزبون وحركة دفع SDC المرحلة، وحدد التاريخ وأدخل مبلغاً موجباً.";
                return;
            }

            await _clientSubledger.RecordPaymentAsync(
                clientId, sourceId, Money.FromDinars(amount),
                DateOnly.FromDateTime(ClientEventDate.Value), ClientReference, ClientNotes);
            ClientAmountText = string.Empty;
            ClientReference = string.Empty;
            ClientNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم تسجيل المدفوع للزبون وربطه بحركة SDC المرحلة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل المدفوع للزبون: {exception.Message}";
        }
    }

    private bool CanCorrectClientLedgerEntry() =>
        SelectedClientLedgerEntryId is Guid id
        && SdcClientLedgerRows.Any(row => row.Id == id && row.EntryTypeLabel != "تصحيح");

    private async Task CorrectClientLedgerEntryAsync()
    {
        try
        {
            if (SelectedClientLedgerEntryId is not Guid originalId
                || ClientCorrectionDate is null
                || !MoneyInputParser.TryParsePositiveDinars(ClientCorrectionAmountText, out var amount)
                || string.IsNullOrWhiteSpace(ClientCorrectionReason))
            {
                StatusMessage = "اختر حركة أصلية، وأدخل مبلغ التصحيح وسببه وتاريخه.";
                return;
            }

            await _clientSubledger.CorrectEntryAsync(
                originalId, Money.FromDinars(amount),
                DateOnly.FromDateTime(ClientCorrectionDate.Value), ClientCorrectionReason);
            ClientCorrectionAmountText = string.Empty;
            ClientCorrectionReason = string.Empty;
            await RefreshAsync();
            StatusMessage = "سُجل التصحيح كحدث عكسي مرتبط بالأصل؛ لم يُحذف أو يُعدل السجل السابق.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل التصحيح: {exception.Message}";
        }
    }

    private async Task RefreshClientSubledgerAsync()
    {
        var totals = await _clientSubledger.GetDistributionTotalsAsync();
        ClientLedgerSummaryText =
            $"مقبوض SDC المرحّل: {BidiFormat.MoneyCurrency(totals.PostedReceipts)} | موزع: {BidiFormat.MoneyCurrency(totals.DistributedReceipts)} | غير موزع: {BidiFormat.MoneyCurrency(totals.UnallocatedReceipts)}\n" +
            $"من غير الموزع: محجوز {BidiFormat.MoneyCurrency(totals.HeldReceipts)} | متاح للتخصيص {BidiFormat.MoneyCurrency(totals.AvailableUnallocatedReceipts)}\n" +
            $"مدفوع SDC المرحّل: {BidiFormat.MoneyCurrency(totals.PostedDisbursements)} | موزع: {BidiFormat.MoneyCurrency(totals.DistributedDisbursements)} | غير موزع: {BidiFormat.MoneyCurrency(totals.UnallocatedDisbursements)}\n" +
            $"مجموع أرصدة دفاتر الزبائن: {BidiFormat.MoneyCurrency(totals.TotalClientBalances)}";

        SdcClientLedgerRows.Clear();
        if (SelectedClientId is not Guid clientId)
        {
            ClientLedgerSummaryText += "\nاختر زبوناً لعرض دفتره الزمني.";
            SelectedClientLedgerEntryId = null;
            return;
        }

        var lines = await _clientSubledger.GetClientLedgerAsync(clientId);
        var sourceRowsById = SdcClientSourceEntries.ToDictionary(item => item.Id);
        var filesById = Files.ToDictionary(file => file.Id);
        var partiesById = SdcClients.ToDictionary(party => party.Id);
        foreach (var line in lines)
        {
            var originatingChequeNumber = sourceRowsById.TryGetValue(line.Entry.SourceLedgerEntryId, out var sourceRow)
                ? sourceRow.IncomingChequeNumber
                : "—";
            var officeFileReference = line.Entry.OfficeFileId is Guid fileId
                && filesById.TryGetValue(fileId, out var officeFile)
                    ? officeFile.Reference
                    : "—";
            var promoterName = line.Entry.PromoterPartyId is Guid promoterId
                && partiesById.TryGetValue(promoterId, out var promoter)
                    ? promoter.DisplayName
                    : "—";
            var rightsHolderName = line.Entry.RightsHolderPartyId is Guid rightsHolderId
                && partiesById.TryGetValue(rightsHolderId, out var rightsHolder)
                    ? rightsHolder.DisplayName
                    : "—";
            SdcClientLedgerRows.Add(new SdcClientLedgerRow(
                line.Entry.Id,
                line.Entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                line.Entry.EntryType switch
                {
                    SdcClientLedgerEntryType.Allocation => "تخصيص قبض",
                    SdcClientLedgerEntryType.Payment => "دفع",
                    SdcClientLedgerEntryType.Correction => "تصحيح",
                    _ => "غير معروف"
                },
                line.Entry.Direction == LedgerDirection.Receipt ? "دائن" : "مدين",
                BidiFormat.Dinars(line.Entry.Amount.ToDinars()),
                BidiFormat.Dinars(line.RunningBalance.ToDinars()),
                line.Entry.Reference ?? "—",
                line.Entry.Notes ?? "—",
                line.Entry.SourceLedgerEntryId.ToString("D"),
                originatingChequeNumber,
                officeFileReference,
                line.Entry.ProjectReference ?? "—",
                line.Entry.PropertyUnitReference ?? "—",
                promoterName,
                rightsHolderName));
        }

        if (SelectedClientLedgerEntryId is null
            || SdcClientLedgerRows.All(row => row.Id != SelectedClientLedgerEntryId))
            SelectedClientLedgerEntryId = SdcClientLedgerRows.FirstOrDefault(row => row.EntryTypeLabel != "تصحيح")?.Id;
    }

    private async Task RefreshAsync()
    {
        var files = await _workspace.GetFilesAsync();
        var movements = await _workspace.GetRecentMovementsAsync(30);
        var parties = await _partyService.GetPartiesAsync();
        var dashboard = await _workspace.GetDashboardAsync();
        var opnEntries = await _opnLedger.ListRecentAsync(30);
        var opnBalance = await _opnLedger.GetPostedBalanceAsync();
        var sdcEntries = await _sdcLedger.ListRecentAsync(30);
        var sdcBalance = await _sdcLedger.GetPostedBalanceAsync();
        var clientParties = await _clientSubledger.ListClientsAsync();
        var sourceAvailability = await _clientSubledger.ListSdcSourceAvailabilityAsync();
        var allocationHolds = await _clientSubledger.ListAllocationHoldsAsync();
        var partyFileRoles = await _partyFileRoleService.ListAllAsync();
        var incomingCheques = await _incomingLoanChequeService.ListAsync();
        var deposits = await _officeDepositService.ListAsync();
        var taxVerifications = await _taxVerificationService.ListAsync();
        var depositSettlements = await _depositSettlementService.ListAsync();
        _loadedDepositSettlements = depositSettlements;
        _loadedSettlementParties = clientParties;
        var settlementOpnEntries = await _opnLedger.ListRecentAsync(500);
        var settlementSdcEntries = await _sdcLedger.ListRecentAsync(500);

        Files.Clear();
        foreach (var file in files)
        {
            Files.Add(new OfficeFileRow(
                file.Id,
                file.Reference,
                file.Title,
                file.OpenedOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                file.Status switch
                {
                    OfficeFileStatus.Open => "مفتوح",
                    OfficeFileStatus.Closed => "مغلق",
                    OfficeFileStatus.Archived => "مؤرشف",
                    _ => "غير معروف"
                }));
        }

        Movements.Clear();
        foreach (var movement in movements)
        {
            Movements.Add(new MovementRow(
                movement.Id,
                movement.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                movement.OfficeFileReference,
                movement.Kind == MovementKind.Receipt ? "مقبوض" : "مصروف",
                GetPaymentMethodLabel(movement.PaymentMethod),
                GetFundPoolLabel(movement.FundPool),
                BidiFormat.Dinars(movement.Amount.ToDinars()),
                movement.Reference ?? "—",
                movement.Notes ?? "—",
                GetSettlementStatusLabel(movement.SettlementStatus),
                movement.SettlementNote ?? "—"));
        }

        if (SelectedMovementId is null || Movements.All(movement => movement.Id != SelectedMovementId))
        {
            SelectedMovementId = Movements.FirstOrDefault()?.Id;
        }
        (ConfirmSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (RejectSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        OpnEntries.Clear();
        foreach (var entry in opnEntries)
        {
            OpnEntries.Add(new OpnLedgerRow(
                entry.Id,
                entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                BidiFormat.Dinars(entry.Amount.ToDinars()),
                entry.Reference ?? "—",
                entry.EvidenceReference ?? "—",
                entry.Status == LedgerEntryStatus.Posted ? "مرحّل" : "قيد الإثبات"));
        }

        if (SelectedOpnEntryId is null || OpnEntries.All(entry => entry.Id != SelectedOpnEntryId))
            SelectedOpnEntryId = OpnEntries.FirstOrDefault()?.Id;
        OpnBalanceText = BidiFormat.Dinars(opnBalance.ToDinars());
        (PostSelectedOpnEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        SdcEntries.Clear();
        foreach (var entry in sdcEntries)
        {
            SdcEntries.Add(new SdcLedgerRow(
                entry.Id,
                entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                BidiFormat.Dinars(entry.Amount.ToDinars()),
                entry.Reference ?? "—",
                entry.EvidenceReference ?? "—",
                entry.Status == LedgerEntryStatus.Posted ? "مرحّل" : "قيد الإثبات"));
        }

        if (SelectedSdcEntryId is null || SdcEntries.All(entry => entry.Id != SelectedSdcEntryId))
            SelectedSdcEntryId = SdcEntries.FirstOrDefault()?.Id;
        SdcBalanceText = BidiFormat.Dinars(sdcBalance.ToDinars());
        (PostSelectedSdcEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        SdcClients.Clear();
        foreach (var client in clientParties)
        {
            SdcClients.Add(new SdcClientRow(
                client.Id,
                client.DisplayName,
                client.PartyType == PartyType.Individual ? "شخص طبيعي" : "شخص معنوي"));
        }
        if (SelectedClientId is null || SdcClients.All(client => client.Id != SelectedClientId))
            SelectedClientId = SdcClients.FirstOrDefault()?.Id;

        var chequeNumberBySdcEntryId = incomingCheques
            .SelectMany(snapshot => snapshot.Events
                .Where(item => item.SdcLedgerEntryId is not null)
                .Select(item => new
                {
                    LedgerEntryId = item.SdcLedgerEntryId!.Value,
                    snapshot.Cheque.ChequeNumber
                }))
            .ToDictionary(item => item.LedgerEntryId, item => item.ChequeNumber);

        SdcClientSourceEntries.Clear();
        foreach (var availability in sourceAvailability)
        {
            var source = availability.Source;
            chequeNumberBySdcEntryId.TryGetValue(source.Id, out var originatingChequeNumber);
            SdcClientSourceEntries.Add(new SdcClientSourceRow(
                source.Id,
                source.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                source.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                BidiFormat.Dinars(source.Amount.ToDinars()),
                BidiFormat.Dinars(availability.DistributedAmount.ToDinars()),
                BidiFormat.Dinars(availability.HeldAmount.ToDinars()),
                BidiFormat.Dinars(availability.AvailableAmount.ToDinars()),
                originatingChequeNumber ?? "—",
                source.Reference ?? "—",
                "مرحّل"));
        }

        SdcAllocationHoldRows.Clear();
        foreach (var hold in allocationHolds)
        {
            var sourceReference = sourceAvailability.FirstOrDefault(item => item.Source.Id == hold.Hold.SourceLedgerEntryId)?.Source.Reference ?? "مصدر غير موجود";
            SdcAllocationHoldRows.Add(new SdcAllocationHoldRow(
                hold.Hold.Id,
                sourceReference,
                BidiFormat.Dinars(hold.Hold.Amount.ToDinars()),
                BidiFormat.Dinars(hold.ReleasedAmount.ToDinars()),
                BidiFormat.Dinars(hold.RemainingAmount.ToDinars()),
                hold.Hold.Reason,
                hold.Hold.CreatedAtUtc.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                hold.RemainingAmount > Money.Zero ? "معلق" : "مفرج عنه"));
        }
        if (SelectedHoldId is null || SdcAllocationHoldRows.All(item => item.Id != SelectedHoldId || item.StatusLabel != "معلق"))
            SelectedHoldId = SdcAllocationHoldRows.FirstOrDefault(item => item.StatusLabel == "معلق")?.Id;
        if (SelectedClientSourceLedgerEntryId is null
            || SdcClientSourceEntries.All(entry => entry.Id != SelectedClientSourceLedgerEntryId))
            SelectedClientSourceLedgerEntryId = SdcClientSourceEntries.FirstOrDefault()?.Id;

        IncomingChequeSdcReceipts.Clear();
        foreach (var availability in sourceAvailability.Where(item => item.Source.Direction == LedgerDirection.Receipt))
        {
            IncomingChequeSdcReceipts.Add(new IncomingChequeSdcReceiptRow(
                availability.Source.Id,
                availability.Source.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                BidiFormat.Dinars(availability.Source.Amount.ToDinars()),
                chequeNumberBySdcEntryId.TryGetValue(availability.Source.Id, out var chequeNumber) ? chequeNumber : "—",
                availability.Source.Reference ?? "—"));
        }
        if (SelectedChequeSdcEntryId is null
            || IncomingChequeSdcReceipts.All(item => item.Id != SelectedChequeSdcEntryId))
            SelectedChequeSdcEntryId = IncomingChequeSdcReceipts.FirstOrDefault()?.Id;

        IncomingLoanChequeRows.Clear();
        foreach (var snapshot in incomingCheques)
        {
            var cheque = snapshot.Cheque;
            var bankName = clientParties.FirstOrDefault(party => party.Id == cheque.BankPartyId)?.DisplayName ?? "بنك غير معروف";
            var borrowerName = clientParties.FirstOrDefault(party => party.Id == cheque.BorrowerPartyId)?.DisplayName ?? "مقترض غير معروف";
            var promoterName = cheque.PromoterPartyId is Guid promoterId
                ? clientParties.FirstOrDefault(party => party.Id == promoterId)?.DisplayName ?? "—"
                : "—";
            var fileReference = files.FirstOrDefault(file => file.Id == cheque.OfficeFileId)?.Reference ?? "ملف غير موجود";
            IncomingLoanChequeRows.Add(new IncomingLoanChequeRow(
                cheque.Id,
                cheque.ChequeNumber,
                bankName,
                cheque.ChequeDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                BidiFormat.Dinars(cheque.ApprovedLoanAmount.ToDinars()),
                BidiFormat.Dinars(cheque.ReleasedLoanAmount.ToDinars()),
                BidiFormat.Dinars(cheque.ChequeAmount.ToDinars()),
                borrowerName,
                fileReference,
                promoterName,
                cheque.LoanReference,
                cheque.ProjectReference ?? "—",
                cheque.PropertyUnitReference ?? "—",
                GetIncomingChequeStatusLabel(snapshot.Status)));
        }
        if (SelectedIncomingChequeId is null
            || IncomingLoanChequeRows.All(item => item.Id != SelectedIncomingChequeId))
            SelectedIncomingChequeId = IncomingLoanChequeRows.FirstOrDefault()?.Id;

        if (SelectedClientOfficeFileId is null || Files.All(file => file.Id != SelectedClientOfficeFileId))
            SelectedClientOfficeFileId = Files.FirstOrDefault()?.Id;
        if (SelectedDepositOfficeFileId is null || Files.All(file => file.Id != SelectedDepositOfficeFileId))
            SelectedDepositOfficeFileId = Files.FirstOrDefault()?.Id;

        OfficeDepositRows.Clear();
        foreach (var deposit in deposits)
        {
            var accountLabel = deposit.AccountCode == TreasuryAccountCode.OPN
                ? "OPN — حساب المكتب"
                : "SDC — حساب الزبائن";
            var depositorName = clientParties.FirstOrDefault(party => party.Id == deposit.DepositorPartyId)?.DisplayName ?? "طرف غير موجود";
            var rightsHolderName = clientParties.FirstOrDefault(party => party.Id == deposit.RightsHolderPartyId)?.DisplayName ?? "طرف غير موجود";
            var beneficiaryName = deposit.BeneficiaryPartyId is Guid beneficiaryId
                ? clientParties.FirstOrDefault(party => party.Id == beneficiaryId)?.DisplayName ?? "طرف غير موجود"
                : "—";
            var fileReference = files.FirstOrDefault(file => file.Id == deposit.OfficeFileId)?.Reference ?? "ملف غير موجود";
            var taxVerification = taxVerifications.FirstOrDefault(item => item.DepositId == deposit.Id);
            var taxOfficeName = taxVerification is null
                ? "—"
                : clientParties.FirstOrDefault(party => party.Id == taxVerification.TaxOfficePartyId)?.DisplayName ?? "قباضة غير موجودة";
            var sourceReceiptReference = deposit.SourceLedgerEntryId is Guid sourceReceiptId
                ? settlementSdcEntries.FirstOrDefault(item => item.Id == sourceReceiptId)?.Reference
                    ?? settlementSdcEntries.FirstOrDefault(item => item.Id == sourceReceiptId)?.EvidenceReference
                    ?? sourceReceiptId.ToString("D")
                : "غير مربوط";
            OfficeDepositRows.Add(new OfficeDepositRow(
                deposit.Id,
                deposit.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                deposit.Reference,
                accountLabel,
                BidiFormat.Dinars(deposit.OriginalAmount.ToDinars()),
                sourceReceiptReference,
                fileReference,
                depositorName,
                rightsHolderName,
                beneficiaryName,
                taxVerification?.DocumentReference ?? "—",
                BidiFormat.Dinars(taxVerification?.DocumentedDebtAmount.ToDinars()) ?? "—",
                taxOfficeName,
                GetDepositStatusLabel(deposit.Status)));
        }

        TaxVerificationRows.Clear();
        foreach (var verification in taxVerifications)
        {
            var depositReference = deposits.FirstOrDefault(item => item.Id == verification.DepositId)?.Reference ?? "وديعة غير موجودة";
            var taxOfficeName = clientParties.FirstOrDefault(party => party.Id == verification.TaxOfficePartyId)?.DisplayName ?? "قباضة غير موجودة";
            TaxVerificationRows.Add(new TaxVerificationRow(
                depositReference,
                verification.DocumentReference,
                verification.DocumentDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                taxOfficeName,
                BidiFormat.Dinars(verification.DocumentedDebtAmount.ToDinars()),
                verification.Notes ?? "—"));
        }

        SettlementDepositOptions = OfficeDepositRows
            .Where(item => item.StatusLabel == "تم التحقق الجبائي")
            .ToArray();
        if (SelectedSettlementDepositId is null
            || SettlementDepositOptions.All(item => item.Id != SelectedSettlementDepositId))
            SelectedSettlementDepositId = SettlementDepositOptions.FirstOrDefault()?.Id;

        DepositSourceReceiptOptions = settlementSdcEntries
            .Where(item => item.Status == LedgerEntryStatus.Posted
                && item.Direction == LedgerDirection.Receipt)
            .OrderByDescending(item => item.OccurredOn)
            .ThenByDescending(item => item.RecordedAtUtc)
            .Select(item => new ChoiceItem<Guid>(
                item.Id,
                $"{item.OccurredOn:dd/MM/yyyy} | {item.Amount.ToDinars():N2} دج | {item.Reference ?? item.EvidenceReference ?? item.Id.ToString("D")}"))
            .ToArray();
        if (SelectedDepositSourceLedgerEntryId is Guid selectedSourceId
            && DepositSourceReceiptOptions.All(item => item.Value != selectedSourceId))
            SelectedDepositSourceLedgerEntryId = null;

        _availableSettlementClearingEntries = settlementOpnEntries.Concat(settlementSdcEntries)
            .Where(item => item.Status == LedgerEntryStatus.Posted
                && item.Direction == LedgerDirection.Disbursement)
            .OrderByDescending(item => item.OccurredOn)
            .ToArray();

        DepositSettlementRows.Clear();
        foreach (var snapshot in depositSettlements)
        {
            var depositReference = deposits.FirstOrDefault(item => item.Id == snapshot.Settlement.DepositId)?.Reference ?? "وديعة غير موجودة";
            var states = string.Join(" / ", snapshot.Cheques.Select(item => GetSettlementChequeStatusLabel(item.Status)));
            DepositSettlementRows.Add(new DepositSettlementRow(
                snapshot.Settlement.Id,
                snapshot.Settlement.DepositId,
                depositReference,
                BidiFormat.Dinars(snapshot.Settlement.OriginalAmount.ToDinars()),
                BidiFormat.Dinars(snapshot.Settlement.TaxAmount.ToDinars()),
                BidiFormat.Dinars(snapshot.Settlement.NetAmount.ToDinars()),
                states));
        }
        if (SelectedDepositSettlementId is null
            || DepositSettlementRows.All(item => item.Id != SelectedDepositSettlementId))
            SelectedDepositSettlementId = DepositSettlementRows.FirstOrDefault()?.Id;

        RefreshDepositSettlementChequeRows(depositSettlements, clientParties);
        var pendingDepositIds = OfficeDepositRows
            .Where(item => item.StatusLabel == "بانتظار التحقق الجبائي")
            .Select(item => item.Id)
            .ToHashSet();
        if (SelectedTaxVerificationDepositId is null || !pendingDepositIds.Contains(SelectedTaxVerificationDepositId.Value))
            SelectedTaxVerificationDepositId = pendingDepositIds.FirstOrDefault() is var pendingId && pendingId != Guid.Empty
                ? pendingId
                : null;
        if (SelectedChequeOfficeFileId is null || Files.All(file => file.Id != SelectedChequeOfficeFileId))
            SelectedChequeOfficeFileId = Files.FirstOrDefault()?.Id;
        if (SelectedRolePartyId is null || SdcClients.All(party => party.Id != SelectedRolePartyId))
            SelectedRolePartyId = SdcClients.FirstOrDefault()?.Id;
        if (SelectedRoleOfficeFileId is null || Files.All(file => file.Id != SelectedRoleOfficeFileId))
            SelectedRoleOfficeFileId = Files.FirstOrDefault()?.Id;

        var promoterIds = partyFileRoles
            .Where(relation => relation.Role == PartyFileRoleType.Promoter)
            .Select(relation => relation.PartyId)
            .Distinct()
            .ToHashSet();
        PromoterEligibilityOptions = clientParties
            .Where(party => promoterIds.Contains(party.Id))
            .OrderBy(party => party.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(party => new ChoiceItem<Guid>(party.Id, party.DisplayName))
            .ToArray();
        if (SelectedEligibilityPromoterId is null
            || PromoterEligibilityOptions.All(item => item.Value != SelectedEligibilityPromoterId))
            SelectedEligibilityPromoterId = PromoterEligibilityOptions.FirstOrDefault()?.Value;

        await RefreshPromoterPaymentBatchesAsync();

        PartyFileRoleRows.Clear();
        foreach (var relation in partyFileRoles)
        {
            var partyName = clientParties.FirstOrDefault(party => party.Id == relation.PartyId)?.DisplayName ?? "طرف غير موجود";
            var fileReference = files.FirstOrDefault(file => file.Id == relation.OfficeFileId)?.Reference ?? "ملف غير موجود";
            PartyFileRoleRows.Add(new PartyFileRoleRow(
                relation.Id,
                partyName,
                fileReference,
                GetPartyFileRoleLabel(relation.Role),
                relation.CreatedAtUtc.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));
        }

        Parties.Clear();
        foreach (var party in parties)
        {
            Parties.Add(new PartyRow(
                party.OfficeFileReference,
                party.FullName,
                GetPartyRoleLabel(party.Role)));
        }

        TotalFiles = dashboard.TotalFiles;
        OpenFiles = dashboard.OpenFiles;
        TotalMovements = dashboard.TotalMovements;

        if (SelectedMovementFileId is null || Files.All(file => file.Id != SelectedMovementFileId))
        {
            SelectedMovementFileId = Files.FirstOrDefault()?.Id;
        }

        (CloseSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (ArchiveSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        _filesView.Refresh();
        await RefreshTreasuryReconciliationAsync();
        await RefreshClientSubledgerAsync();
        await RefreshSelectedIncomingChequeAsync();
    }

    private async Task CreateTreasuryStatementAsync()
    {
        try
        {
            if (StatementPeriodStart is null || StatementPeriodEnd is null
                || StatementPeriodEnd.Value.Date < StatementPeriodStart.Value.Date)
            {
                StatusMessage = "حدد فترة صحيحة لكشف الخزينة.";
                return;
            }

            if (!TryParseStatementBalance(StatementOpeningBalanceText, out var opening)
                || !TryParseStatementBalance(StatementClosingBalanceText, out var closing))
            {
                StatusMessage = "أدخل رصيدَي البداية والنهاية بصيغة رقمية صحيحة (يمكن أن يكونا صفراً).";
                return;
            }

            var statement = await _reconciliation.CreateStatementAsync(
                SelectedReconciliationAccount,
                StatementReference,
                DateOnly.FromDateTime(StatementPeriodStart.Value),
                DateOnly.FromDateTime(StatementPeriodEnd.Value),
                opening,
                closing);

            StatementReference = string.Empty;
            SelectedStatementId = statement.Id;
            await RefreshTreasuryReconciliationAsync();
            StatusMessage = "تم تسجيل كشف الخزينة دون تعديل دفتر الحركات أو الأرصدة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل كشف الخزينة: {exception.Message}";
        }
    }

    private async Task AddTreasuryStatementLineAsync()
    {
        try
        {
            if (SelectedStatementId is not Guid statementId)
            {
                StatusMessage = "اختر كشف الخزينة أولاً.";
                return;
            }

            if (StatementLineDate is null
                || !MoneyInputParser.TryParsePositiveDinars(StatementLineAmountText, out var amount))
            {
                StatusMessage = "حدد تاريخ السطر وأدخل مبلغاً موجباً.";
                return;
            }

            await _reconciliation.AddStatementLineAsync(
                statementId,
                SelectedStatementLineDirection,
                Money.FromDinars(amount),
                DateOnly.FromDateTime(StatementLineDate.Value),
                StatementLineReference,
                StatementLineDescription);

            StatementLineAmountText = string.Empty;
            StatementLineReference = string.Empty;
            StatementLineDescription = string.Empty;
            await RefreshTreasuryReconciliationAsync();
            StatusMessage = "أُضيف سطر كشف الخزينة. لم تُنشأ أي حركة دفترية تلقائياً.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إضافة سطر الكشف: {exception.Message}";
        }
    }

    private bool CanMatchTreasuryStatementLine() =>
        SelectedStatementLineId is Guid lineId
        && TreasuryStatementLines.Any(line =>
            line.Id == lineId && line.MatchStatusLabel == "غير مطابق")
        && SelectedReconciliationLedgerEntryId is not null;

    private async Task MatchTreasuryStatementLineAsync()
    {
        if (SelectedStatementLineId is not Guid lineId
            || SelectedReconciliationLedgerEntryId is not Guid entryId)
        {
            StatusMessage = "اختر سطر كشف وحركة مرحلة غير مطابقة.";
            return;
        }

        try
        {
            await _reconciliation.MatchStatementLineAsync(lineId, entryId);
            await RefreshTreasuryReconciliationAsync();
            StatusMessage = "تمت المطابقة المعلوماتية فقط؛ لم يتغير أي رصيد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذرت المطابقة: {exception.Message}";
        }
    }

    private async Task RefreshTreasuryReconciliationAsync()
    {
        var statements = await _reconciliation.ListStatementsAsync(SelectedReconciliationAccount);
        TreasuryStatements.Clear();
        foreach (var statement in statements)
        {
            TreasuryStatements.Add(new TreasuryStatementRow(
                statement.Id,
                statement.Reference,
                $"{statement.PeriodStart:dd/MM/yyyy} – {statement.PeriodEnd:dd/MM/yyyy}",
                BidiFormat.Dinars(statement.OpeningBalance.ToDinars()),
                BidiFormat.Dinars(statement.ClosingBalance.ToDinars())));
        }

        if (SelectedStatementId is null || statements.All(item => item.Id != SelectedStatementId))
            SelectedStatementId = statements.FirstOrDefault()?.Id;

        TreasuryStatementLines.Clear();
        TreasuryMatchCandidates.Clear();
        if (SelectedStatementId is not Guid selectedId)
        {
            ReconciliationSummaryText = "لا توجد كشوف لهذا الحساب. أنشئ كشفاً جديداً للبدء.";
            SelectedStatementLineId = null;
            SelectedReconciliationLedgerEntryId = null;
            return;
        }

        var summary = await _reconciliation.GetSummaryAsync(selectedId);
        var allLines = summary.MatchedStatementLines.Concat(summary.UnmatchedStatementLines)
            .OrderBy(line => line.OccurredOn)
            .ToArray();
        foreach (var line in allLines)
        {
            TreasuryStatementLines.Add(new TreasuryStatementLineRow(
                line.Id,
                line.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                line.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                BidiFormat.Dinars(line.Amount.ToDinars()),
                line.Reference ?? "—",
                line.MatchedLedgerEntryId is null ? "غير مطابق" : "مطابق"));
        }

        foreach (var entry in summary.UnmatchedPostedLedgerEntries)
        {
            TreasuryMatchCandidates.Add(new TreasuryMatchCandidateRow(
                entry.Id,
                entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                BidiFormat.Dinars(entry.Amount.ToDinars()),
                entry.Reference ?? "—"));
        }

        if (SelectedStatementLineId is null
            || TreasuryStatementLines.All(line =>
                line.Id != SelectedStatementLineId || line.MatchStatusLabel != "غير مطابق"))
            SelectedStatementLineId = summary.UnmatchedStatementLines.FirstOrDefault()?.Id;
        if (SelectedReconciliationLedgerEntryId is null
            || TreasuryMatchCandidates.All(entry => entry.Id != SelectedReconciliationLedgerEntryId))
            SelectedReconciliationLedgerEntryId = TreasuryMatchCandidates.FirstOrDefault()?.Id;

        ReconciliationSummaryText =
            $"رصيد الكشف المحسوب: {BidiFormat.MoneyCurrency(summary.CalculatedStatementClosingBalance)} | " +
            $"رصيد الدفتر المتوقع: {BidiFormat.MoneyCurrency(summary.CalculatedLedgerClosingBalance)} | " +
            $"الفارق: {BidiFormat.MoneyCurrency(summary.Difference)} | " +
            $"فرق جمع سطور الكشف: {BidiFormat.MoneyCurrency(summary.StatementArithmeticDifference)}\n" +
            $"سطور غير مطابقة: {summary.UnmatchedStatementLines.Count} | " +
            $"حركات دفتر مرحلة غير مطابقة: {summary.UnmatchedPostedLedgerEntries.Count} | " +
            $"حركات معلقة لا تدخل في الرصيد: {summary.PendingLedgerEntries.Count}";
        (MatchTreasuryStatementLineCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
    }

    private static bool TryParseStatementBalance(string? input, out Money amount)
    {
        amount = Money.Zero;
        if (string.IsNullOrWhiteSpace(input))
            return false;
        var value = input.Trim();
        if (value is "0" or "0.0" or "0.00" or "0,0" or "0,00")
            return true;
        if (!MoneyInputParser.TryParsePositiveDinars(value, out var parsed))
            return false;
        amount = Money.FromDinars(parsed);
        return true;
    }

    private static string GetSettlementStatusLabel(MovementSettlementStatus status) =>
        status switch
        {
            MovementSettlementStatus.Pending => "مسجل وغير مؤكد",
            MovementSettlementStatus.Confirmed => "مؤكد يدوياً",
            MovementSettlementStatus.Rejected => "مرفوض",
            _ => "غير معروف"
        };

    private static string GetFundPoolLabel(FundPool fundPool) =>
        fundPool switch
        {
            FundPool.Office => "أموال المكتب",
            FundPool.ThirdParty => "أموال الغير",
            _ => "غير محدد"
        };

    private static string GetPartyRoleLabel(OfficePartyRole role) =>
        role switch
        {
            OfficePartyRole.Buyer => "مشتري",
            OfficePartyRole.Seller => "بائع",
            OfficePartyRole.Applicant => "طالب",
            OfficePartyRole.Representative => "ممثل",
            OfficePartyRole.Other => "طرف آخر",
            _ => "غير محدد"
        };

    private async Task HoldSelectedSdcReceiptAsync()
    {
        try
        {
            if (SelectedClientSourceLedgerEntryId is not Guid sourceId
                || !MoneyInputParser.TryParsePositiveDinars(HoldAmountText, out var amount)
                || string.IsNullOrWhiteSpace(HoldReason))
            {
                StatusMessage = "اختر حركة قبض SDC مرحلة، وأدخل مبلغ الحجز وسببه.";
                return;
            }

            await _clientSubledger.HoldReceiptAsync(
                sourceId, Money.FromDinars(amount), HoldReason);
            HoldAmountText = string.Empty;
            HoldReason = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم حجز المبلغ بسبب موثق؛ لن يكون متاحاً للتخصيص حتى الإفراج عنه.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر حجز المبلغ: {exception.Message}";
        }
    }

    private async Task ReleaseSelectedSdcHoldAsync()
    {
        try
        {
            if (SelectedHoldId is not Guid holdId
                || !MoneyInputParser.TryParsePositiveDinars(ReleaseAmountText, out var amount)
                || string.IsNullOrWhiteSpace(ReleaseReason))
            {
                StatusMessage = "اختر الحجز، وأدخل مبلغ الإفراج وسببه.";
                return;
            }

            await _clientSubledger.ReleaseHoldAsync(
                holdId, Money.FromDinars(amount), ReleaseReason);
            ReleaseAmountText = string.Empty;
            ReleaseReason = string.Empty;
            await RefreshAsync();
            StatusMessage = "سُجل الإفراج كحدث مستقل؛ أصبح الجزء المفرج عنه متاحاً للتخصيص.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر الإفراج عن المبلغ: {exception.Message}";
        }
    }

    private async Task RegisterTaxVerificationAsync()
    {
        try
        {
            if (SelectedTaxVerificationDepositId is not Guid depositId
                || SelectedTaxOfficePartyId is not Guid taxOfficePartyId
                || TaxDocumentDate is null
                || !MoneyInputParser.TryParseNonNegativeDinars(DocumentedTaxDebtAmountText, out var documentedDebt))
            {
                StatusMessage = "اختر الوديعة والقباضة، وأدخل مرجع الوثيقة وتاريخها ومبلغ الدين (يسمح بالصفر).";
                return;
            }

            await _taxVerificationService.RegisterAsync(
                depositId,
                TaxDocumentReference,
                DateOnly.FromDateTime(TaxDocumentDate.Value),
                taxOfficePartyId,
                Money.FromDinars(documentedDebt),
                TaxVerificationNotes);
            TaxDocumentReference = string.Empty;
            DocumentedTaxDebtAmountText = string.Empty;
            TaxVerificationNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = documentedDebt == 0m
                ? "سُجلت وثيقة التحقق بمبلغ دين صفر كما ورد فيها؛ لا يُنشأ شيك ضريبي صفري."
                : "سُجل مبلغ الدين كما ورد في الوثيقة، دون أي حساب ضريبي آلي.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل وثيقة التحقق الجبائي: {exception.Message}";
        }
    }

    private void RefreshDepositSettlementChequeRows(
        IReadOnlyList<DepositSettlementSnapshot> snapshots,
        IReadOnlyList<Party> parties)
    {
        DepositSettlementChequeRows.Clear();
        var selected = SelectedDepositSettlementId is Guid settlementId
            ? snapshots.FirstOrDefault(item => item.Settlement.Id == settlementId)
            : null;

        if (selected is null)
        {
            DepositSettlementSummaryText = "لا توجد تسوية محددة. حضّر تسوية من وديعة تم التحقق منها.";
            SelectedSettlementChequeId = null;
            return;
        }

        foreach (var item in selected.Cheques)
        {
            var cheque = item.Cheque;
            var payee = parties.FirstOrDefault(party => party.Id == cheque.PayeePartyId)?.DisplayName ?? "مستفيد غير موجود";
            DepositSettlementChequeRows.Add(new DepositSettlementChequeRow(
                cheque.Id,
                cheque.TreasuryAccountId,
                cheque.Amount.Centimes,
                cheque.ChequeType == DepositSettlementChequeType.Tax ? "ضريبة" : "صافي الوديعة",
                payee,
                BidiFormat.Dinars(cheque.Amount.ToDinars()),
                GetSettlementChequeStatusLabel(item.Status),
                item.CurrentChequeNumber ?? "لم يصدر بعد",
                item.LastEvidenceReference ?? "—",
                item.LastNotes ?? "—"));
        }

        DepositSettlementSummaryText =
            $"أصل الوديعة: {BidiFormat.MoneyCurrency(selected.Settlement.OriginalAmount)} | " +
            $"شيك الضريبة: {BidiFormat.MoneyCurrency(selected.Settlement.TaxAmount)} | " +
            $"الشيك الصافي: {BidiFormat.MoneyCurrency(selected.Settlement.NetAmount)}\n" +
            "تُسجل كل حالة شيك كحدث مستقل. ولا تُعد التسوية مكتملة حتى يثبت خصم جميع الشيكات من حساب الخزينة.";

        if (SelectedSettlementChequeId is null
            || DepositSettlementChequeRows.All(item => item.Id != SelectedSettlementChequeId))
            SelectedSettlementChequeId = DepositSettlementChequeRows.FirstOrDefault()?.Id;
    }

    private void RefreshSettlementClearingEntryOptions()
    {
        var selectedCheque = SelectedSettlementChequeId is Guid chequeId
            ? DepositSettlementChequeRows.FirstOrDefault(item => item.Id == chequeId)
            : null;

        var matchingEntries = selectedCheque is null
            ? Array.Empty<LedgerEntry>()
            : _availableSettlementClearingEntries
                .Where(item => item.TreasuryAccountId == selectedCheque.TreasuryAccountId
                    && item.Amount.Centimes == selectedCheque.AmountCentimes)
                .ToArray();

        SettlementClearingEntryOptions = matchingEntries
            .Select(item => new ChoiceItem<Guid>(
                item.Id,
                $"{item.OccurredOn:dd/MM/yyyy} | {item.Amount.ToDinars():N2} دج | {item.Reference ?? "بلا مرجع"}"))
            .ToArray();

        if (SelectedSettlementClearingEntryId is Guid selectedId
            && SettlementClearingEntryOptions.All(item => item.Value != selectedId))
            SelectedSettlementClearingEntryId = null;
        if (SelectedSettlementClearingEntryId is null)
            SelectedSettlementClearingEntryId = SettlementClearingEntryOptions.FirstOrDefault()?.Value;
    }

    private static string GetSettlementChequeStatusLabel(DepositSettlementChequeStatus status) =>
        status switch
        {
            DepositSettlementChequeStatus.Draft => "مسودة",
            DepositSettlementChequeStatus.Issued => "صادر",
            DepositSettlementChequeStatus.Delivered => "مسلّم",
            DepositSettlementChequeStatus.Cleared => "مصروف/مخصوم",
            DepositSettlementChequeStatus.Returned => "مرتجع",
            DepositSettlementChequeStatus.Rejected => "مرفوض",
            DepositSettlementChequeStatus.Cancelled => "ملغى",
            _ => "غير معروف"
        };

    private async Task CreatePromoterPaymentBatchDraftAsync()
    {
        try
        {
            if (SelectedEligibilityPromoterId is not Guid promoterId
                || PromoterEligibilityPeriodStart is null
                || PromoterEligibilityPeriodEnd is null
                || PromoterEligibilityPeriodEnd.Value.Date < PromoterEligibilityPeriodStart.Value.Date)
            {
                StatusMessage = "اختر المرقي وحدد فترة صحيحة قبل إنشاء مسودة الدفعة.";
                return;
            }

            var batch = await _promoterPaymentBatchService.CreateDraftAsync(
                promoterId,
                DateOnly.FromDateTime(PromoterEligibilityPeriodStart.Value),
                DateOnly.FromDateTime(PromoterEligibilityPeriodEnd.Value));
            SelectedPromoterPaymentBatchId = batch.Id;
            await RefreshPromoterPaymentBatchesAsync();
            SelectedPromoterPaymentBatchId = batch.Id;
            StatusMessage = $"أُنشئت مسودة مراجعة للمرقي {batch.PromoterName}؛ لم تُحجز أي مبالغ بعد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إنشاء مسودة دفعة المرقي: {exception.Message}";
        }
    }

    private async Task RefreshPromoterPaymentBatchesAsync()
    {
        try
        {
            _loadedPromoterBatches = await _promoterPaymentBatchService.ListAsync();
            PromoterPaymentBatchRows.Clear();
            foreach (var batch in _loadedPromoterBatches)
            {
                var status = batch.Status switch
                {
                    PromoterPaymentBatchStatus.Draft => "مسودة",
                    PromoterPaymentBatchStatus.Approved => "معتمدة ومحجوزة",
                    PromoterPaymentBatchStatus.Cancelled => "ملغاة",
                    _ => "غير معروف"
                };
                PromoterPaymentBatchRows.Add(new PromoterPaymentBatchRow(
                    batch.Id,
                    batch.PromoterName,
                    $"{batch.PeriodStart:dd/MM/yyyy} – {batch.PeriodEnd:dd/MM/yyyy}",
                    BidiFormat.Dinars(batch.TotalAmountCentimes / 100m),
                    status,
                    batch.Lines.Count,
                    batch.Lines.Count(item => item.Decision == PromoterPaymentBatchLineDecision.Included)));
            }

            if (SelectedPromoterPaymentBatchId is null
                || _loadedPromoterBatches.All(item => item.Id != SelectedPromoterPaymentBatchId))
                SelectedPromoterPaymentBatchId = _loadedPromoterBatches.FirstOrDefault()?.Id;
            else
                RefreshSelectedPromoterPaymentBatchLines();

            PromoterBatchSummaryText = _loadedPromoterBatches.Count == 0
                ? "لا توجد مسودات أو دفعات مرقٍ محفوظة."
                : $"عدد الدفعات: {_loadedPromoterBatches.Count} | اعتمد فقط بعد مراجعة العناصر وأسباب الاستبعاد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تحديث دفعات المرقين: {exception.Message}";
        }
    }

    private void RefreshSelectedPromoterPaymentBatchLines()
    {
        PromoterPaymentBatchLineRows.Clear();
        var batch = _loadedPromoterBatches.FirstOrDefault(item => item.Id == SelectedPromoterPaymentBatchId);
        if (batch is null)
        {
            SelectedPromoterPaymentBatchLineId = null;
            return;
        }

        foreach (var line in batch.Lines)
        {
            PromoterPaymentBatchLineRows.Add(new PromoterPaymentBatchLineRow(
                line.Id,
                line.ClientName ?? "وديعة",
                line.OfficeFileReference,
                line.ProjectReference ?? string.Empty,
                line.PropertyUnitReference ?? string.Empty,
                line.SourceType switch
                {
                    PromoterPaymentCandidateSourceType.BankLoanAllocation => "قرض بنكي محصّل",
                    PromoterPaymentCandidateSourceType.DepositNet => "صافي وديعة",
                    _ => "مقبوض زبون"
                },
                line.FundingPartyName ?? string.Empty,
                line.FundingReference ?? string.Empty,
                line.SourceDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")),
                line.AllocationDate?.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")) ?? "—",
                line.SourceReference,
                BidiFormat.Dinars(line.OriginalAllocatedAmountCentimes / 100m),
                BidiFormat.Dinars(line.CorrectedAmountCentimes / 100m),
                BidiFormat.Dinars(line.ReservedBeforeDraftCentimes / 100m),
                BidiFormat.Dinars(line.AvailableAtDraftCentimes / 100m),
                BidiFormat.Dinars(line.ProposedAmountCentimes / 100m),
                line.Decision switch
                {
                    PromoterPaymentBatchLineDecision.Included => "مدرج",
                    PromoterPaymentBatchLineDecision.Excluded => "مستبعد",
                    PromoterPaymentBatchLineDecision.Deferred => "مؤجل",
                    _ => "غير معروف"
                },
                line.Decision,
                line.ReviewReason ?? string.Empty));
        }

        if (SelectedPromoterPaymentBatchLineId is null
            || PromoterPaymentBatchLineRows.All(item => item.Id != SelectedPromoterPaymentBatchLineId))
            SelectedPromoterPaymentBatchLineId = PromoterPaymentBatchLineRows.FirstOrDefault()?.Id;
        else
        {
            var selected = PromoterPaymentBatchLineRows.First(item => item.Id == SelectedPromoterPaymentBatchLineId);
            BatchLineAmountText = selected.ProposedAmountText;
            BatchLineReviewReason = selected.ReviewReason;
            SelectedBatchLineDecision = selected.Decision;
        }
    }

    private async Task ReviewSelectedPromoterPaymentBatchLineAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId
                || SelectedPromoterPaymentBatchLineId is not Guid lineId)
            {
                StatusMessage = "اختر دفعة ومسألة مراجعة أولاً.";
                return;
            }
            if (!MoneyInputParser.TryParsePositiveDinars(BatchLineAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً وصحيحاً بمنزلتين عشريتين كحد أقصى.";
                return;
            }

            var updated = await _promoterPaymentBatchService.ReviewLineAsync(
                batchId, lineId, SelectedBatchLineDecision, Money.FromDinars(amount).Centimes, BatchLineReviewReason);
            _loadedPromoterBatches = _loadedPromoterBatches
                .Select(item => item.Id == updated.Id ? updated : item).ToArray();
            RefreshPromoterPaymentBatchRowsOnly();
            RefreshSelectedPromoterPaymentBatchLines();
            StatusMessage = "حُفظ قرار مراجعة العنصر مع السبب وسجل الحدث.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر حفظ مراجعة العنصر: {exception.Message}";
        }
    }

    private void RefreshPromoterPaymentBatchRowsOnly()
    {
        PromoterPaymentBatchRows.Clear();
        foreach (var batch in _loadedPromoterBatches)
        {
            var status = batch.Status switch
            {
                PromoterPaymentBatchStatus.Draft => "مسودة",
                PromoterPaymentBatchStatus.Approved => "معتمدة ومحجوزة",
                PromoterPaymentBatchStatus.Cancelled => "ملغاة",
                _ => "غير معروف"
            };
            PromoterPaymentBatchRows.Add(new PromoterPaymentBatchRow(
                batch.Id,
                batch.PromoterName,
                $"{batch.PeriodStart:dd/MM/yyyy} – {batch.PeriodEnd:dd/MM/yyyy}",
                BidiFormat.Dinars(batch.TotalAmountCentimes / 100m),
                status,
                batch.Lines.Count,
                batch.Lines.Count(item => item.Decision == PromoterPaymentBatchLineDecision.Included)));
        }
    }

    private async Task ApproveSelectedPromoterPaymentBatchAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId)
            {
                StatusMessage = "اختر مسودة دفعة لاعتمادها.";
                return;
            }

            var approved = await _promoterPaymentBatchService.ApproveAsync(batchId);
            _loadedPromoterBatches = _loadedPromoterBatches
                .Select(item => item.Id == approved.Id ? approved : item).ToArray();
            RefreshPromoterPaymentBatchRowsOnly();
            RefreshSelectedPromoterPaymentBatchLines();
            StatusMessage = $"اعتُمدت الدفعة بمبلغ {BidiFormat.Dinars(approved.TotalAmountCentimes / 100m)} دج. حُجزت التخصيصات المدرجة ولا يمكن استعمالها في دفعة أخرى.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر اعتماد الدفعة: {exception.Message}";
        }
    }

    private async Task IssuePromoterPaymentChequeAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId)
            {
                StatusMessage = "اختر دفعة مرقي أولاً.";
                return;
            }
            if (string.IsNullOrWhiteSpace(PromoterOutgoingChequeNumber)
                || PromoterOutgoingChequeDate is null)
            {
                StatusMessage = "أدخل رقم الشيك وتاريخه قبل التسجيل.";
                return;
            }

            var cheque = await _promoterPaymentChequeService.IssueAsync(
                batchId,
                PromoterOutgoingChequeNumber,
                DateOnly.FromDateTime(PromoterOutgoingChequeDate.Value));
            var report = await _promoterPaymentChequeService.GetReportAsync(batchId);
            LoadPromoterPaymentReport(report);
            await RefreshPromoterPaymentChequeLifecycleAsync();
            PromoterChequeSummaryText =
                $"سُجل الشيك رقم {cheque.ChequeNumber} بتاريخ {cheque.ChequeDate:dd/MM/yyyy} " +
                $"لصالح {cheque.PayeeName} بمبلغ {BidiFormat.Dinars(cheque.AmountCentimes / 100m)} دج على حساب {cheque.TreasuryAccountCode}.";
            StatusMessage = "تم تسجيل شيك المرقي وتوليد التقرير من تفاصيل الدفعة المعتمدة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل شيك المرقي: {exception.Message}";
        }
    }

    private async Task RefreshPromoterPaymentReportAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId)
            {
                _loadedPromoterPaymentReport = null;
                PromoterPaymentReportLineRows.Clear();
                PromoterChequeSummaryText = "اختر دفعة مرقي لعرض تقريرها.";
                return;
            }

            var report = await _promoterPaymentChequeService.GetReportAsync(batchId);
            LoadPromoterPaymentReport(report);
            await RefreshPromoterPaymentChequeLifecycleAsync();
            PromoterChequeSummaryText =
                $"الشيك {report.Cheque.ChequeNumber} | {report.Cheque.ChequeDate:dd/MM/yyyy} | " +
                $"{report.Cheque.PayeeName} | {report.TreasuryAccountCode} | " +
                $"{BidiFormat.Dinars(report.TotalAmountCentimes / 100m)} دج";
        }
        catch (InvalidOperationException exception)
        {
            _loadedPromoterPaymentReport = null;
            PromoterPaymentReportLineRows.Clear();
            PromoterChequeSummaryText = exception.Message;
            StatusMessage = exception.Message;
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تحديث تقرير دفعة المرقي: {exception.Message}";
        }
    }

    private void LoadPromoterPaymentReport(PromoterPaymentReportSnapshot report)
    {
        _loadedPromoterPaymentReport = report;
        PromoterPaymentReportLineRows.Clear();
        foreach (var line in report.Lines)
        {
            var funding = string.Join(" — ", new[]
            {
                line.FundingPartyName,
                line.FundingReference
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            PromoterPaymentReportLineRows.Add(new PromoterPaymentReportLineRow(
                line.ClientName ?? "وديعة",
                line.OfficeFileReference,
                line.ProjectReference ?? "—",
                line.PropertyUnitReference ?? "—",
                line.SourceType switch
                {
                    PromoterPaymentCandidateSourceType.BankLoanAllocation => "قرض بنكي محصّل",
                    PromoterPaymentCandidateSourceType.DepositNet => "صافي وديعة",
                    _ => "مقبوض زبون"
                },
                string.IsNullOrWhiteSpace(funding) ? "—" : funding,
                line.SourceReference,
                BidiFormat.Dinars(line.ProposedAmountCentimes / 100m)));
        }
    }

    private async Task RefreshPromoterPaymentChequeLifecycleAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId)
            {
                PromoterPaymentChequeEventRows.Clear();
                PromoterChequeClearingEntryOptions = [];
                SelectedPromoterChequeClearingEntryId = null;
                PromoterChequeLifecycleSummaryText = "اختر دفعة مرقٍ لعرض سجل الشيك.";
                return;
            }

            var lifecycle = await _promoterPaymentChequeService.GetLifecycleAsync(batchId);
            if (lifecycle is null)
            {
                PromoterPaymentChequeEventRows.Clear();
                PromoterChequeClearingEntryOptions = [];
                SelectedPromoterChequeClearingEntryId = null;
                PromoterChequeLifecycleSummaryText = "لم يصدر شيك لهذه الدفعة بعد.";
                return;
            }

            PromoterPaymentChequeEventRows.Clear();
            foreach (var item in lifecycle.Events.OrderBy(item => item.Sequence))
            {
                PromoterPaymentChequeEventRows.Add(new PromoterPaymentChequeEventRow(
                    item.Sequence,
                    GetPromoterChequeEventLabel(item.EventType),
                    item.OccurredAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")),
                    item.EvidenceReference ?? "—",
                    item.Notes ?? "—",
                    item.TreasuryLedgerEntryId?.ToString() ?? "—"));
            }

            PromoterChequeLifecycleSummaryText =
                $"حالة الشيك: {GetPromoterChequeStatusLabel(lifecycle.Status)} | " +
                $"رقم {lifecycle.Cheque.ChequeNumber} | " +
                $"{BidiFormat.Dinars(lifecycle.Cheque.AmountCentimes / 100m)} دج | SDC";

            _availablePromoterChequeClearingEntries = await _sdcLedger.ListRecentAsync(500);
            var matchingEntries = _availablePromoterChequeClearingEntries
                .Where(item => item.TreasuryAccountId == lifecycle.Cheque.TreasuryAccountId
                    && item.Status == LedgerEntryStatus.Posted
                    && item.Direction == LedgerDirection.Disbursement
                    && item.Amount.Centimes == lifecycle.Cheque.AmountCentimes)
                .ToArray();
            PromoterChequeClearingEntryOptions = matchingEntries
                .Select(item => new ChoiceItem<Guid>(
                    item.Id,
                    $"{item.OccurredOn:dd/MM/yyyy} | {item.Amount.ToDinars():N2} دج | {item.Reference ?? "بلا مرجع"}"))
                .ToArray();

            if (SelectedPromoterChequeClearingEntryId is Guid selectedId
                && PromoterChequeClearingEntryOptions.All(item => item.Value != selectedId))
                SelectedPromoterChequeClearingEntryId = null;
            if (SelectedPromoterChequeClearingEntryId is null)
                SelectedPromoterChequeClearingEntryId = PromoterChequeClearingEntryOptions.FirstOrDefault()?.Value;
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تحديث سجل شيك المرقي: {exception.Message}";
        }
    }

    private async Task RecordPromoterPaymentChequeEventAsync()
    {
        try
        {
            if (SelectedPromoterPaymentBatchId is not Guid batchId)
            {
                StatusMessage = "اختر دفعة مرقٍ أولاً.";
                return;
            }

            Guid? ledgerEntryId = null;
            var evidence = PromoterChequeEventEvidenceReference;
            var notes = PromoterChequeEventNotes;
            switch (SelectedPromoterChequeEventType)
            {
                case PromoterPaymentChequeEventType.Delivered:
                case PromoterPaymentChequeEventType.Cleared:
                    if (string.IsNullOrWhiteSpace(evidence))
                    {
                        StatusMessage = "أدخل مرجع وصل التسليم أو مستند صرف الشيك.";
                        return;
                    }
                    if (SelectedPromoterChequeEventType == PromoterPaymentChequeEventType.Cleared)
                    {
                        if (SelectedPromoterChequeClearingEntryId is not Guid selectedEntryId)
                        {
                            StatusMessage = "اختر قيد دفع SDC مرحّلاً ومطابقاً لقيمة الشيك.";
                            return;
                        }
                        ledgerEntryId = selectedEntryId;
                    }
                    break;

                case PromoterPaymentChequeEventType.Returned:
                case PromoterPaymentChequeEventType.Rejected:
                case PromoterPaymentChequeEventType.Cancelled:
                    if (string.IsNullOrWhiteSpace(notes))
                    {
                        StatusMessage = "تسجيل الإرجاع أو الرفض أو الإلغاء يتطلب سبباً.";
                        return;
                    }
                    break;

                default:
                    StatusMessage = "نوع حدث الشيك غير صالح.";
                    return;
            }

            await _promoterPaymentChequeService.RecordLifecycleEventAsync(
                batchId,
                SelectedPromoterChequeEventType,
                evidence,
                notes,
                ledgerEntryId);
            PromoterChequeEventEvidenceReference = string.Empty;
            PromoterChequeEventNotes = string.Empty;
            await RefreshPromoterPaymentChequeLifecycleAsync();
            StatusMessage = SelectedPromoterChequeEventType == PromoterPaymentChequeEventType.Cleared
                ? "ثُبت صرف الشيك بربطه بقيد دفع SDC مرحّل ومطابق؛ لم ينشأ أي قيد جديد."
                : "حُفظ حدث الشيك في سجل المراجعة دون تعديل القيود المالية.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حدث شيك المرقي: {exception.Message}";
        }
    }

    private static string GetPromoterChequeEventLabel(PromoterPaymentChequeEventType eventType) =>
        eventType switch
        {
            PromoterPaymentChequeEventType.Issued => "إصدار",
            PromoterPaymentChequeEventType.Delivered => "تسليم",
            PromoterPaymentChequeEventType.Cleared => "صرف/خصم",
            PromoterPaymentChequeEventType.Returned => "مرتجع",
            PromoterPaymentChequeEventType.Rejected => "مرفوض",
            PromoterPaymentChequeEventType.Cancelled => "ملغى",
            _ => "غير معروف"
        };

    private static string GetPromoterChequeStatusLabel(PromoterPaymentChequeStatus status) =>
        status switch
        {
            PromoterPaymentChequeStatus.Issued => "صادر",
            PromoterPaymentChequeStatus.Delivered => "مسلّم",
            PromoterPaymentChequeStatus.Cleared => "مصروف/مخصوم",
            PromoterPaymentChequeStatus.Returned => "مرتجع",
            PromoterPaymentChequeStatus.Rejected => "مرفوض",
            PromoterPaymentChequeStatus.Cancelled => "ملغى",
            _ => "غير معروف"
        };

    private Task PrintPromoterPaymentReportAsync()
    {
        try
        {
            if (_loadedPromoterPaymentReport is null)
            {
                StatusMessage = "سجل الشيك أو حدّث التقرير قبل الطباعة.";
                return Task.CompletedTask;
            }

            var printed = PromoterPaymentReportPrinter.Print(_loadedPromoterPaymentReport);
            StatusMessage = printed
                ? "أُرسل التقرير الثابت إلى الطابعة."
                : "أُلغيت الطباعة؛ بقي التقرير محفوظاً ويمكن إعادة طباعته.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذرت طباعة تقرير المرقي: {exception.Message}";
        }

        return Task.CompletedTask;
    }

    private async Task ExtractPromoterEligibilityAsync()
    {
        try
        {
            if (SelectedEligibilityPromoterId is not Guid promoterId)
            {
                StatusMessage = "لا يوجد مرقٍ مرتبط بملفات التوثيق؛ أضف دور مرقٍ للطرف أولاً.";
                return;
            }

            if (PromoterEligibilityPeriodStart is null
                || PromoterEligibilityPeriodEnd is null
                || PromoterEligibilityPeriodEnd.Value.Date < PromoterEligibilityPeriodStart.Value.Date)
            {
                StatusMessage = "حدد بداية ونهاية صحيحتين لفترة استخراج المبالغ.";
                return;
            }

            var result = await _promoterPaymentEligibilityService.GetCandidatesAsync(
                promoterId,
                DateOnly.FromDateTime(PromoterEligibilityPeriodStart.Value),
                DateOnly.FromDateTime(PromoterEligibilityPeriodEnd.Value));

            PromoterPaymentCandidateRows.Clear();
            foreach (var item in result.EligibleCandidates)
            {
                PromoterPaymentCandidateRows.Add(new PromoterPaymentCandidateRow(
                    item.Id,
                    item.SourceType switch
                    {
                        PromoterPaymentCandidateSourceType.BankLoanAllocation => "تمويل قرض بنكي محصّل",
                        PromoterPaymentCandidateSourceType.ClientReceiptAllocation => "مقبوض زبون مخصص",
                        PromoterPaymentCandidateSourceType.DepositNet => "صافي وديعة",
                        _ => "مصدر غير معروف"
                    },
                    item.ClientName ?? "—",
                    item.OfficeFileReference,
                    item.ProjectReference ?? "—",
                    item.PropertyUnitReference ?? "—",
                    item.SourceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    item.AllocationDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                    item.SourceReference,
                    item.FundingReference ?? "—",
                    item.FundingPartyName ?? "—",
                    BidiFormat.Dinars(item.SourceAmount.ToDinars()),
                    BidiFormat.Dinars(item.OriginalAllocatedAmount.ToDinars()),
                    BidiFormat.Dinars(item.CorrectedAmount.ToDinars()),
                    BidiFormat.Dinars(item.ReservedAmount.ToDinars()),
                    BidiFormat.Dinars(item.EligibleAmount.ToDinars())));
            }

            PromoterPaymentBlockedRows.Clear();
            foreach (var item in result.BlockedItems)
            {
                PromoterPaymentBlockedRows.Add(new PromoterPaymentBlockedRow(
                    item.SourceType switch
                    {
                        PromoterPaymentCandidateSourceType.BankLoanAllocation => "تمويل قرض بنكي",
                        PromoterPaymentCandidateSourceType.ClientReceiptAllocation => "مقبوض زبون",
                        PromoterPaymentCandidateSourceType.DepositNet => "صافي وديعة",
                        _ => "مصدر غير معروف"
                    },
                    item.OfficeFileReference ?? "—",
                    item.SourceReference,
                    item.SourceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    BidiFormat.Dinars(item.Amount.ToDinars()),
                    item.Reason));
            }

            var bankTotal = result.EligibleCandidates
                .Where(item => item.SourceType == PromoterPaymentCandidateSourceType.BankLoanAllocation)
                .Aggregate(Money.Zero, (total, item) => total + item.EligibleAmount);
            var clientTotal = result.EligibleCandidates
                .Where(item => item.SourceType == PromoterPaymentCandidateSourceType.ClientReceiptAllocation)
                .Aggregate(Money.Zero, (total, item) => total + item.EligibleAmount);

            PromoterEligibilitySummaryText =
                $"المرقي: {result.PromoterName} | الفترة: {BidiFormat.Date(result.PeriodStart)} – {BidiFormat.Date(result.PeriodEnd)}\n" +
                $"تمويلات بنكية محصلة ومخصصة: {BidiFormat.MoneyCurrency(bankTotal)} | " +
                $"مقبوضات زبائن مخصصة: {BidiFormat.MoneyCurrency(clientTotal)}\n" +
                $"إجمالي المرشح قبل المراجعة: {BidiFormat.MoneyCurrency(result.TotalEligibleAmount)} | " +
                $"عدد العناصر المؤهلة: {result.EligibleCandidates.Count} | " +
                $"العناصر المستبعدة/المعلقة: {result.BlockedItems.Count}\n" +
                "هذه قائمة ترشيح فقط؛ لم تُنشأ دفعة ولم تُحجز تخصيصات ولم يصدر أي شيك.";

            StatusMessage = "تم استخراج المبالغ المرشحة للمرقي. راجع العناصر المستبعدة قبل الانتقال إلى مرحلة المراجعة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر استخراج المبالغ المرشحة للمرقي: {exception.Message}";
        }
    }

    private async Task PrepareDepositSettlementAsync()
    {
        try
        {
            if (SelectedSettlementDepositId is not Guid depositId)
            {
                StatusMessage = "اختر وديعة تم التحقق منها أولاً.";
                return;
            }

            var settlement = await _depositSettlementService.PrepareAsync(depositId);
            SelectedDepositSettlementId = settlement.Id;
            await RefreshAsync();
            StatusMessage = settlement.TaxAmount == Money.Zero
                ? "حُضرت التسوية بشيك صافي واحد فقط؛ لم يُنشأ شيك ضريبي صفري."
                : "حُضرت التسوية بشيكي الضريبة والصافي، ومجموعهما يساوي أصل الوديعة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تحضير تسوية الوديعة: {exception.Message}";
        }
    }

    private async Task RecordSettlementChequeEventAsync()
    {
        try
        {
            if (SelectedSettlementChequeId is not Guid chequeId || SettlementChequeEventDate is null)
            {
                StatusMessage = "اختر شيكاً وحدد تاريخ الحدث.";
                return;
            }

            string? chequeNumber = null;
            DateOnly? chequeDate = null;
            string? evidenceReference = null;
            string? notes = SettlementChequeNotes;
            Guid? clearingEntryId = null;

            switch (SelectedSettlementChequeEventType)
            {
                case DepositSettlementChequeEventType.Issued:
                    if (string.IsNullOrWhiteSpace(SettlementChequeNumber) || SettlementChequeDate is null)
                    {
                        StatusMessage = "إصدار الشيك يتطلب رقمه وتاريخه.";
                        return;
                    }
                    chequeNumber = SettlementChequeNumber;
                    chequeDate = DateOnly.FromDateTime(SettlementChequeDate.Value);
                    break;

                case DepositSettlementChequeEventType.Delivered:
                    if (string.IsNullOrWhiteSpace(SettlementChequeEvidenceReference))
                    {
                        StatusMessage = "أدخل مرجع أو وصل تسليم الشيك.";
                        return;
                    }
                    evidenceReference = SettlementChequeEvidenceReference;
                    break;

                case DepositSettlementChequeEventType.Cleared:
                    if (string.IsNullOrWhiteSpace(SettlementChequeEvidenceReference)
                        || SelectedSettlementClearingEntryId is not Guid ledgerEntryId)
                    {
                        StatusMessage = "إثبات صرف الشيك يتطلب مرجع كشف الخزينة وحركة دفع مرحلة مطابقة للمبلغ والحساب.";
                        return;
                    }
                    evidenceReference = SettlementChequeEvidenceReference;
                    clearingEntryId = ledgerEntryId;
                    break;

                case DepositSettlementChequeEventType.Returned:
                case DepositSettlementChequeEventType.Rejected:
                case DepositSettlementChequeEventType.Cancelled:
                    if (string.IsNullOrWhiteSpace(SettlementChequeNotes))
                    {
                        StatusMessage = "تسجيل الإرجاع أو الرفض أو الإلغاء يتطلب سبباً.";
                        return;
                    }
                    break;

                default:
                    StatusMessage = "نوع حدث الشيك غير معروف.";
                    return;
            }

            var occurredAt = new DateTimeOffset(
                DateTime.SpecifyKind(SettlementChequeEventDate.Value.Date, DateTimeKind.Local)).ToUniversalTime();

            await _depositSettlementService.RecordChequeEventAsync(
                chequeId,
                SelectedSettlementChequeEventType,
                occurredAt,
                chequeNumber,
                chequeDate,
                evidenceReference,
                notes,
                clearingEntryId);

            SettlementChequeNumber = string.Empty;
            SettlementChequeEvidenceReference = string.Empty;
            SettlementChequeNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = SelectedSettlementChequeEventType == DepositSettlementChequeEventType.Cleared
                ? "سُجل خصم الشيك بعد ربطه بقيد دفع مرحّل من الحساب نفسه وبالمبلغ نفسه."
                : "تم حفظ حدث الشيك مع الاحتفاظ بتاريخ حالاته السابق.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حدث الشيك: {exception.Message}";
        }
    }

    private async Task RegisterOfficeDepositAsync()
    {
        try
        {
            if (SelectedDepositAccountCode is not TreasuryAccountCode accountCode
                || SelectedDepositOfficeFileId is not Guid officeFileId
                || SelectedDepositorPartyId is not Guid depositorId
                || SelectedRightsHolderPartyId is not Guid rightsHolderId
                || DepositDate is null
                || !MoneyInputParser.TryParsePositiveDinars(DepositAmountText, out var amount))
            {
                StatusMessage = "اختر الحساب والملف والمودع وصاحب الحق، وأدخل المبلغ والتاريخ بصورة صحيحة.";
                return;
            }

            Guid? sourceLedgerEntryId = null;
            if (accountCode == TreasuryAccountCode.SDC)
            {
                if (SelectedDepositSourceLedgerEntryId is not Guid selectedSourceId)
                {
                    StatusMessage = "اختر قيد قبض SDC مرحّلاً يطابق المبلغ الأصلي للوديعة.";
                    return;
                }

                var sourceEntry = (await _sdcLedger.ListRecentAsync(500))
                    .SingleOrDefault(item => item.Id == selectedSourceId);
                if (sourceEntry is null
                    || sourceEntry.Status != LedgerEntryStatus.Posted
                    || sourceEntry.Direction != LedgerDirection.Receipt
                    || sourceEntry.Amount.Centimes != Money.FromDinars(amount).Centimes)
                {
                    StatusMessage = "قيد مصدر الوديعة يجب أن يكون قبض SDC مرحّلاً وبالمبلغ الأصلي نفسه تماماً.";
                    return;
                }

                sourceLedgerEntryId = selectedSourceId;
            }
            else if (SelectedDepositSourceLedgerEntryId is not null)
            {
                StatusMessage = "لا يمكن ربط قيد SDC بوديعة مسجلة على حساب OPN.";
                return;
            }

            await _officeDepositService.RegisterDepositAsync(
                accountCode, officeFileId, depositorId, rightsHolderId,
                SelectedBeneficiaryPartyId, Money.FromDinars(amount),
                DateOnly.FromDateTime(DepositDate.Value),
                DepositReference, DepositNotes, CancellationToken.None, sourceLedgerEntryId);
            DepositAmountText = string.Empty;
            DepositReference = string.Empty;
            DepositNotes = string.Empty;
            SelectedDepositSourceLedgerEntryId = null;
            await RefreshAsync();
            StatusMessage = sourceLedgerEntryId is null
                ? "تم تسجيل الوديعة بانتظار التحقق الجبائي. لم يُنشأ قيد قبض ولم يتغير رصيد الحساب."
                : "تم تسجيل الوديعة وربطها بقيد قبض SDC مرحّل مطابق؛ لم تُنشأ حركة مالية جديدة.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل الوديعة: {exception.Message}";
        }
    }

    private async Task RegisterIncomingLoanChequeAsync()
    {
        try
        {
            if (SelectedChequeBankPartyId is not Guid bankId
                || SelectedChequeBorrowerPartyId is not Guid borrowerId
                || SelectedChequeOfficeFileId is not Guid officeFileId
                || IncomingChequeDate is null
                || !MoneyInputParser.TryParsePositiveDinars(ApprovedLoanAmountText, out var approvedAmount)
                || !MoneyInputParser.TryParsePositiveDinars(ReleasedLoanAmountText, out var releasedAmount)
                || !MoneyInputParser.TryParsePositiveDinars(IncomingChequeAmountText, out var chequeAmount))
            {
                StatusMessage = "أدخل البنك ورقم الشيك والمقترض والملف والتاريخ والمبالغ الثلاثة بصورة صحيحة.";
                return;
            }

            await _incomingLoanChequeService.RegisterAsync(
                bankId, IncomingChequeNumber, DateOnly.FromDateTime(IncomingChequeDate.Value),
                Money.FromDinars(approvedAmount), Money.FromDinars(releasedAmount), Money.FromDinars(chequeAmount),
                borrowerId, officeFileId, SelectedChequePromoterPartyId,
                IncomingLoanReference, IncomingChequeProjectReference, IncomingChequePropertyReference,
                IncomingChequeReceiptReference);
            IncomingChequeNumber = string.Empty;
            ApprovedLoanAmountText = string.Empty;
            ReleasedLoanAmountText = string.Empty;
            IncomingChequeAmountText = string.Empty;
            IncomingLoanReference = string.Empty;
            IncomingChequeReceiptReference = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم تسجيل الشيك الوارد بحالة «مستلم»؛ لم يُضف أي مبلغ إلى رصيد SDC.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل الشيك الوارد: {exception.Message}";
        }
    }

    private async Task RecordIncomingChequeEventAsync(IncomingLoanChequeEventType eventType)
    {
        try
        {
            if (SelectedIncomingChequeId is not Guid chequeId)
            {
                StatusMessage = "اختر شيك قرض وارداً أولاً.";
                return;
            }
            if (eventType == IncomingLoanChequeEventType.Collected && SelectedChequeSdcEntryId is null)
            {
                StatusMessage = "لا يمكن تأكيد التحصيل دون اختيار حركة قبض SDC مرحلة.";
                return;
            }

            await _incomingLoanChequeService.RecordEventAsync(
                chequeId,
                eventType,
                ChequeEventReference,
                ChequeEventReason,
                eventType == IncomingLoanChequeEventType.Collected ? SelectedChequeSdcEntryId : null);
            ChequeEventReference = string.Empty;
            ChequeEventReason = string.Empty;
            await RefreshAsync();
            StatusMessage = eventType == IncomingLoanChequeEventType.Collected
                ? "تم تأكيد التحصيل وربط الشيك بقبض SDC مرحّل مطابق القيمة."
                : $"تم تسجيل حدث الشيك: {GetIncomingChequeEventLabel(eventType)}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تحديث حالة الشيك: {exception.Message}";
        }
    }

    private async Task RefreshSelectedIncomingChequeAsync()
    {
        IncomingChequeEventRows.Clear();
        if (SelectedIncomingChequeId is not Guid chequeId)
            return;

        var snapshot = await _incomingLoanChequeService.GetAsync(chequeId);
        if (snapshot is null)
            return;

        foreach (var chequeEvent in snapshot.Events.OrderBy(item => item.Sequence))
        {
            IncomingChequeEventRows.Add(new IncomingLoanChequeEventRow(
                chequeEvent.Sequence,
                GetIncomingChequeEventLabel(chequeEvent.EventType),
                chequeEvent.OccurredAtUtc.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
                chequeEvent.Reference ?? "—",
                chequeEvent.Notes ?? "—",
                chequeEvent.SdcLedgerEntryId?.ToString("D") ?? "—"));
        }
    }

    private static string GetDepositStatusLabel(OfficeDepositStatus status) =>
        status switch
        {
            OfficeDepositStatus.PendingTaxVerification => "بانتظار التحقق الجبائي",
            OfficeDepositStatus.TaxVerified => "تم التحقق الجبائي",
            OfficeDepositStatus.SettlementPrepared => "التسوية محضّرة — بانتظار خصم الشيكات",
            OfficeDepositStatus.Settled => "تمت التسوية",
            OfficeDepositStatus.Cancelled => "ملغى",
            _ => "غير معروف"
        };

    private static string GetIncomingChequeStatusLabel(IncomingLoanChequeStatus status) =>
        status switch
        {
            IncomingLoanChequeStatus.Received => "مستلم",
            IncomingLoanChequeStatus.Deposited => "مودع",
            IncomingLoanChequeStatus.PendingCollection => "قيد التحصيل",
            IncomingLoanChequeStatus.Collected => "محصل",
            IncomingLoanChequeStatus.Returned => "مرتجع",
            IncomingLoanChequeStatus.Rejected => "مرفوض",
            IncomingLoanChequeStatus.Cancelled => "ملغى",
            _ => "غير معروف"
        };

    private static string GetIncomingChequeEventLabel(IncomingLoanChequeEventType eventType) =>
        eventType switch
        {
            IncomingLoanChequeEventType.Received => "استلام",
            IncomingLoanChequeEventType.Deposited => "إيداع",
            IncomingLoanChequeEventType.PendingCollection => "قيد التحصيل",
            IncomingLoanChequeEventType.Collected => "تحصيل",
            IncomingLoanChequeEventType.Returned => "إرجاع",
            IncomingLoanChequeEventType.Rejected => "رفض",
            IncomingLoanChequeEventType.Cancelled => "إلغاء",
            _ => "غير معروف"
        };

    private async Task AddPartyFileRoleAsync()
    {
        try
        {
            if (SelectedRolePartyId is not Guid partyId || SelectedRoleOfficeFileId is not Guid fileId)
            {
                StatusMessage = "اختر الطرف وملف التوثيق لإضافة العلاقة.";
                return;
            }

            await _partyFileRoleService.AddRoleAsync(partyId, fileId, SelectedPartyFileRole);
            await RefreshAsync();
            StatusMessage = "تم ربط الطرف بملف التوثيق بالدور المحدد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر ربط الطرف بالملف: {exception.Message}";
        }
    }

    private static string GetPartyFileRoleLabel(PartyFileRoleType role) =>
        role switch
        {
            PartyFileRoleType.Client => "زبون",
            PartyFileRoleType.Depositor => "مودع",
            PartyFileRoleType.RightsHolder => "صاحب حق",
            PartyFileRoleType.Beneficiary => "مستفيد",
            PartyFileRoleType.Promoter => "مرقٍ عقاري",
            PartyFileRoleType.Bank => "بنك",
            PartyFileRoleType.TaxCollector => "قباضة الضرائب",
            PartyFileRoleType.Other => "آخر",
            _ => "غير محدد"
        };

    private static string GetPaymentMethodLabel(PaymentMethod paymentMethod) =>
        paymentMethod switch
        {
            PaymentMethod.Cash => "نقداً",
            PaymentMethod.BankTransfer => "تحويل",
            PaymentMethod.Cheque => "شيك",
            PaymentMethod.CertifiedCheque => "شيك مصادق عليه",
            PaymentMethod.Card => "بطاقة",
            PaymentMethod.Other => "أخرى",
            _ => "غير محدد"
        };
}

public sealed record ChoiceItem<T>(T Value, string Label);
public sealed record OfficeFileRow(Guid Id, string Reference, string Title, string OpenedOnText, string StatusLabel);
public sealed record MovementRow(Guid Id, string OccurredOnText, string OfficeFileReference, string KindLabel, string PaymentMethodLabel, string FundPoolLabel, string AmountText, string DocumentReference, string Notes, string SettlementStatusLabel, string SettlementNote);
public sealed record PartyRow(string OfficeFileReference, string FullName, string RoleLabel);
public sealed record OpnLedgerRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference, string EvidenceReference, string StatusLabel);
public sealed record SdcLedgerRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference, string EvidenceReference, string StatusLabel);
public sealed record TreasuryStatementRow(Guid Id, string Reference, string PeriodText, string OpeningBalanceText, string ClosingBalanceText);
public sealed record TreasuryStatementLineRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference, string MatchStatusLabel);
public sealed record TreasuryMatchCandidateRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference);
public sealed record SdcClientRow(Guid Id, string DisplayName, string PartyTypeLabel);
public sealed record SdcClientSourceRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string DistributedAmountText, string HeldAmountText, string AvailableAmountText, string IncomingChequeNumber, string Reference, string StatusLabel);
public sealed record SdcAllocationHoldRow(Guid Id, string SourceReference, string AmountText, string ReleasedAmountText, string RemainingAmountText, string Reason, string CreatedOnText, string StatusLabel);
public sealed record IncomingLoanChequeRow(Guid Id, string ChequeNumber, string BankName, string ChequeDateText, string ApprovedAmountText, string ReleasedAmountText, string ChequeAmountText, string BorrowerName, string OfficeFileReference, string PromoterName, string LoanReference, string ProjectReference, string PropertyUnitReference, string StatusLabel);
public sealed record IncomingLoanChequeEventRow(int Sequence, string EventTypeLabel, string OccurredAtText, string Reference, string Notes, string SdcLedgerEntryIdText);
public sealed record OfficeDepositRow(Guid Id, string OccurredOnText, string Reference, string AccountLabel, string AmountText, string SourceReceiptReference, string OfficeFileReference, string DepositorName, string RightsHolderName, string BeneficiaryName, string TaxDocumentReference, string DocumentedDebtAmountText, string TaxOfficeName, string StatusLabel)
{
    public string DisplayText => $"{Reference} | {AmountText} | {StatusLabel}";
}
public sealed record TaxVerificationRow(string DepositReference, string DocumentReference, string DocumentDateText, string TaxOfficeName, string DocumentedDebtAmountText, string Notes);
public sealed record DepositSettlementRow(Guid Id, Guid DepositId, string DepositReference, string OriginalAmountText, string TaxAmountText, string NetAmountText, string ChequeStatusSummary);
public sealed record DepositSettlementChequeRow(Guid Id, Guid TreasuryAccountId, long AmountCentimes, string ChequeTypeLabel, string PayeeName, string AmountText, string StatusLabel, string ChequeNumber, string EvidenceReference, string Notes);
public sealed record PromoterPaymentCandidateRow(Guid Id, string SourceTypeLabel, string ClientName, string OfficeFileReference, string ProjectReference, string PropertyUnitReference, string SourceDateText, string AllocationDateText, string SourceReference, string FundingReference, string FundingPartyName, string SourceAmountText, string OriginalAllocatedAmountText, string CorrectedAmountText, string ReservedAmountText, string EligibleAmountText);
public sealed record PromoterPaymentBatchRow(Guid Id, string PromoterName, string PeriodText, string TotalAmountText, string StatusLabel, int ItemCount, int IncludedCount);
public sealed record PromoterPaymentChequeEventRow(
    int Sequence,
    string EventTypeLabel,
    string OccurredAtText,
    string EvidenceReference,
    string Notes,
    string TreasuryLedgerEntryIdText);
public sealed record PromoterPaymentReportLineRow(
    string ClientName,
    string OfficeFileReference,
    string ProjectReference,
    string PropertyUnitReference,
    string SourceTypeLabel,
    string FundingReference,
    string SourceReference,
    string ProposedAmountText);
public sealed record PromoterPaymentBatchLineRow(
    Guid Id,
    string ClientName,
    string OfficeFileReference,
    string ProjectReference,
    string PropertyUnitReference,
    string SourceTypeLabel,
    string FundingPartyName,
    string FundingReference,
    string SourceDateText,
    string AllocationDateText,
    string SourceReference,
    string OriginalAllocatedAmountText,
    string CorrectedAmountText,
    string ReservedBeforeDraftAmountText,
    string AvailableAmountText,
    string ProposedAmountText,
    string DecisionLabel,
    PromoterPaymentBatchLineDecision Decision,
    string ReviewReason);
public sealed record PromoterPaymentBlockedRow(string SourceTypeLabel, string OfficeFileReference, string SourceReference, string SourceDateText, string AmountText, string Reason);
public sealed record IncomingChequeSdcReceiptRow(Guid Id, string OccurredOnText, string AmountText, string IncomingChequeNumber, string Reference)
{
    public string DisplayText => $"{OccurredOnText} | {AmountText} | {IncomingChequeNumber} | {Reference}";
}
public sealed record SdcClientLedgerRow(Guid Id, string OccurredOnText, string EntryTypeLabel, string DirectionLabel, string AmountText, string RunningBalanceText, string Reference, string Notes, string SourceLedgerEntryIdText, string IncomingChequeNumber, string OfficeFileReference, string ProjectReference, string PropertyUnitReference, string PromoterName, string RightsHolderName);
public sealed record PartyFileRoleRow(Guid Id, string PartyName, string OfficeFileReference, string RoleLabel, string CreatedOnText);
